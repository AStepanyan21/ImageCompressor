using System.Net.Http.Json;
using System.Security.Cryptography;
using Amazon;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using ImageCompressor.EntityFramework;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace ImageCompressor.Tests.Integration;

/// <summary>
/// Starts PostgreSQL, Redis, MinIO and RabbitMQ in Docker once for all integration tests, applies the
/// migrations, creates the bucket and runs the real API (which also hosts the processing consumer) on a
/// <see cref="Microsoft.AspNetCore.TestHost.TestServer"/>. Tests isolate themselves by registering their own users.
/// </summary>
public sealed class IntegrationTestFixture : IAsyncLifetime
{
    public const string BucketName = "integration-tests";
    public const string CookieName = "access_token";

    private const string MinioUser = "minio-test";
    private const string MinioPassword = "minio-test-password";
    private const ushort MinioPort = 9000;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7.4")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.1-alpine")
        .WithUsername("image_compressor")
        .WithPassword("image_compressor_password")
        .Build();

    // Same image as docker-compose.yml (the official MinIO images are no longer published).
    private readonly IContainer _minio = new ContainerBuilder("coollabsio/minio:RELEASE.2025-10-15T17-29-55Z")
        .WithEnvironment("MINIO_ROOT_USER", MinioUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", MinioPassword)
        .WithCommand("server", "/data")
        .WithPortBinding(MinioPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(MinioPort).ForPath("/minio/health/ready")))
        .Build();

    private ApiFactory? _factory;
    private AmazonS3Client? _s3;
    private Dictionary<string, string?> _settings = [];

    public WebApplicationFactory<Program> Factory =>
        _factory ?? throw new InvalidOperationException("Fixture is not initialized");

    /// <summary>Direct access to the test bucket, to check what the API stored or deleted.</summary>
    public IAmazonS3 S3 => _s3 ?? throw new InvalidOperationException("Fixture is not initialized");

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _postgres.StartAsync(),
            _redis.StartAsync(),
            _rabbitMq.StartAsync(),
            _minio.StartAsync());

        var minioUrl = $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(MinioPort)}";
        _s3 = new AmazonS3Client(MinioUser, MinioPassword, new AmazonS3Config
        {
            RegionEndpoint = RegionEndpoint.USEast1,
            ServiceURL = minioUrl,
            ForcePathStyle = true
        });
        await _s3.PutBucketAsync(BucketName);

        _settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:ImageCompressorDb"] = _postgres.GetConnectionString(),
            ["Redis:Configuration"] = _redis.GetConnectionString(),
            ["Redis:Password"] = "",
            ["AuthOptions:Lifetime"] = "60",
            ["AuthOptions:SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            ["AuthOptions:CookieKeyName"] = CookieName,
            ["AuthOptions:HttpOnly"] = "true",
            // TestServer speaks plain http, like the Development profile.
            ["AuthOptions:Secure"] = "false",
            ["AwsOptions:AccessKey"] = MinioUser,
            ["AwsOptions:SecretKey"] = MinioPassword,
            ["AwsOptions:Region"] = "us-east-1",
            ["AwsOptions:BucketName"] = BucketName,
            ["AwsOptions:ServiceUrl"] = minioUrl,
            ["RabbitMq:Host"] = _rabbitMq.Hostname,
            ["RabbitMq:Port"] = _rabbitMq.GetMappedPublicPort(5672).ToString(),
            ["RabbitMq:VirtualHost"] = "/",
            ["RabbitMq:Username"] = "image_compressor",
            ["RabbitMq:Password"] = "image_compressor_password",
            ["Worker:Enabled"] = "true",
            ["Logging:LogLevel:Default"] = "Warning",
        };

        _factory = await StartApiAsync(_settings);
    }

    /// <summary>
    /// Starts another instance of the API with some settings replaced, e.g. an unreachable broker.
    /// Pass <paramref name="database"/> to give it its own (migrated) database, so the main instance's
    /// outbox delivery service does not touch its rows. The caller disposes it.
    /// </summary>
    public async Task<WebApplicationFactory<Program>> StartApiAsync(
        IReadOnlyDictionary<string, string?> overrides,
        string? database = null)
    {
        var settings = new Dictionary<string, string?>(_settings);
        foreach (var (key, value) in overrides)
            settings[key] = value;
        if (database is not null)
        {
            settings["ConnectionStrings:ImageCompressorDb"] = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
            {
                Database = database
            }.ConnectionString;
        }

        return await StartApiAsync(settings);
    }

    /// <summary>A separate RabbitMQ virtual host, so that an API instance does not share queues with the main one.</summary>
    public async Task<string> CreateVirtualHostAsync()
    {
        var name = $"test-{Guid.NewGuid():N}";
        foreach (string[] command in new string[][]
                 {
                     ["rabbitmqctl", "add_vhost", name],
                     ["rabbitmqctl", "set_permissions", "-p", name, "image_compressor", ".*", ".*", ".*"]
                 })
        {
            var result = await _rabbitMq.ExecAsync(command);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(result.Stderr);
        }

        return name;
    }

    private static async Task<ApiFactory> StartApiAsync(Dictionary<string, string?> settings)
    {
        var factory = new ApiFactory(settings);
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationContext>().Database.MigrateAsync();
        return factory;
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();
        _s3?.Dispose();

        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask(),
            _rabbitMq.DisposeAsync().AsTask(),
            _minio.DisposeAsync().AsTask());
    }

    /// <summary>A client without a session. Cookies are not stored automatically, so every test controls them.</summary>
    public HttpClient CreateClient(WebApplicationFactory<Program>? api = null) =>
        (api ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });

    /// <summary>Registers a new user and returns a client that sends its session cookie.</summary>
    public async Task<TestUser> CreateUserAsync(WebApplicationFactory<Program>? api = null)
    {
        var username = $"user-{Guid.NewGuid():N}"[..24];
        const string password = "Integration-pass-123";

        var client = CreateClient(api);
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { username, password, confirmPassword = password });
        response.EnsureSuccessStatusCode();

        var cookie = ApiTestHelpers.GetAuthCookie(response)
                     ?? throw new InvalidOperationException("Registration did not set the auth cookie");
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        return new TestUser(client, username, password, cookie);
    }

    /// <summary>Runs a query against the database the API (by default the main instance) uses.</summary>
    public async Task<T> QueryDbAsync<T>(Func<ApplicationContext, Task<T>> query, WebApplicationFactory<Program>? api = null)
    {
        await using var scope = (api ?? Factory).Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationContext>());
    }

    public async Task<bool> ObjectExistsAsync(string key)
    {
        try
        {
            await S3.GetObjectMetadataAsync(BucketName, key);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private sealed class ApiFactory(IReadOnlyDictionary<string, string?> settings) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Not "Development": appsettings.Development.json points at the local docker-compose services.
            builder.UseEnvironment("IntegrationTests");
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        }
    }
}

/// <param name="Client">Sends the user's session cookie with every request.</param>
/// <param name="Cookie">The <c>name=value</c> pair of the auth cookie.</param>
public sealed record TestUser(HttpClient Client, string Username, string Password, string Cookie);

[CollectionDefinition(Name)]
public sealed class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture>
{
    public const string Name = "Integration";
}
