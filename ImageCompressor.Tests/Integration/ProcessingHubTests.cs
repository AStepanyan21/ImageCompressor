using System.Net;
using System.Threading.Channels;
using ImageCompressor.Hubs;
using ImageCompressor.Models.Response;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace ImageCompressor.Tests.Integration;

[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "Integration")]
public class ProcessingHubTests(IntegrationTestFixture fixture)
{
    private static readonly TimeSpan UpdateTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Owner_ReceivesStatusUpdates_UntilCompleted()
    {
        var user = await fixture.CreateUserAsync();
        await using var connection = CreateConnection(user.Cookie);
        var updates = Channel.CreateUnbounded<ProcessedImageResponseData>();
        connection.On<ProcessedImageResponseData>(ProcessingHub.ImageUpdatedMethod, update => updates.Writer.TryWrite(update));
        await connection.StartAsync();

        var image = await user.Client.UploadAsync("compress");

        var statuses = new List<string>();
        using var timeout = new CancellationTokenSource(UpdateTimeout);
        await foreach (var update in updates.Reader.ReadAllAsync(timeout.Token))
        {
            Assert.Equal(image.Id, update.Id);
            statuses.Add(update.Status);
            if (update.Status is "Completed" or "Failed")
            {
                Assert.NotNull(update.Url);
                break;
            }
        }

        // Status events are consumed concurrently, so "Processing" is not guaranteed to arrive before "Completed".
        Assert.Equal("Completed", statuses[^1]);
        Assert.All(statuses, status => Assert.Contains(status, new[] { "Processing", "Completed" }));
    }

    [Fact]
    public async Task OtherUsers_DoNotReceiveUpdates()
    {
        var owner = await fixture.CreateUserAsync();
        var stranger = await fixture.CreateUserAsync();
        await using var ownerConnection = CreateConnection(owner.Cookie);
        await using var strangerConnection = CreateConnection(stranger.Cookie);
        var ownerCompleted = new TaskCompletionSource();
        var strangerUpdates = 0;
        ownerConnection.On<ProcessedImageResponseData>(ProcessingHub.ImageUpdatedMethod, update =>
        {
            if (update.Status == "Completed")
                ownerCompleted.TrySetResult();
        });
        strangerConnection.On<ProcessedImageResponseData>(ProcessingHub.ImageUpdatedMethod,
            _ => Interlocked.Increment(ref strangerUpdates));
        await ownerConnection.StartAsync();
        await strangerConnection.StartAsync();

        await owner.Client.UploadAsync("compress");
        await ownerCompleted.Task.WaitAsync(UpdateTimeout);

        Assert.Equal(0, strangerUpdates);
    }

    [Fact]
    public async Task Connection_WithoutSession_IsRejected()
    {
        await using var connection = CreateConnection(cookie: null);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    private HubConnection CreateConnection(string? cookie)
    {
        var server = fixture.Factory.Server;
        return new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, ProcessingHub.Path.TrimStart('/')), options =>
            {
                // TestServer has no real sockets: long polling goes through its in-memory handler.
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                if (cookie is not null)
                    options.Headers["Cookie"] = cookie;
            })
            .Build();
    }
}
