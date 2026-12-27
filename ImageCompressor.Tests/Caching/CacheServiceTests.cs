using ImageCompressor.Authorization.Data;
using ImageCompressor.Authorization.Options;
using ImageCompressor.Authorization.Services;
using ImageCompressor.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Tests.Caching;

public class CacheServiceTests
{
    private readonly MemoryDistributedCache _store = new(Options.Create(new MemoryDistributedCacheOptions()));

    [Fact]
    public async Task Value_CanBeReadUntilRemoved()
    {
        var cache = new CacheService(_store);

        await cache.SetAsync("key", new UserSessionData { UserId = 5, Username = "bob" }, TimeSpan.FromMinutes(1));
        Assert.Equal(new UserSessionData { UserId = 5, Username = "bob" }, await cache.GetAsync<UserSessionData>("key"));

        await cache.RemoveAsync("key");
        Assert.Null(await cache.GetAsync<UserSessionData>("key"));
    }

    [Fact]
    public async Task Sessions_KeepTheirRedisKeyAndFormat()
    {
        // Sessions opened before a deployment must survive it.
        await _store.SetStringAsync("UserSession:abc", """{"UserId":5,"Username":"bob"}""");
        var sessions = new UserSessionService(
            new CacheService(_store), Options.Create(new AuthOptions { Lifetime = 60 }));

        Assert.Equal(new UserSessionData { UserId = 5, Username = "bob" }, await sessions.GetAsync("abc"));

        await sessions.SetAsync("new", new UserSessionData { UserId = 6, Username = "eve" });
        Assert.Equal("""{"UserId":6,"Username":"eve"}""", await _store.GetStringAsync("UserSession:new"));
    }

    [Theory]
    [InlineData("secret", "redis:6379,password=secret")]
    [InlineData("", "redis:6379")]
    public void AddRedisCache_AddsThePasswordWhenSet(string password, string expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Redis:Configuration"] = "redis:6379",
            ["Redis:Password"] = password
        }).Build();
        using var provider = new ServiceCollection().AddRedisCache(configuration).BuildServiceProvider();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<RedisCacheOptions>>().Value.Configuration);
    }
}
