using System.Net;
using System.Text.Json;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.Tests.Integration;

[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "Integration")]
public class OutboxTests(IntegrationTestFixture fixture)
{
    // Fails fast instead of hanging if something talked to the (missing) broker directly.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Upload_WhileBrokerIsDown_IsAccepted_AndTheCommandWaitsInTheOutbox()
    {
        // A second API instance whose RabbitMQ is unreachable, with its own database: whatever it sends can only
        // end up in its outbox, and the main instance's delivery service does not pick it up.
        await using var api = await fixture.StartApiAsync(new Dictionary<string, string?>
        {
            ["RabbitMq:Port"] = "1",
            // MassTransit keeps reconnecting in the background; its errors are expected here.
            ["Logging:LogLevel:MassTransit"] = "None",
        }, database: "outbox_tests");
        var user = await fixture.CreateUserAsync(api);

        using var timeout = new CancellationTokenSource(Timeout);
        var response = await user.Client.PostAsync("/api/image/compress",
            ApiTestHelpers.ImageForm(ApiTestHelpers.CreateImage()), timeout.Token);

        // Before the outbox this was a 503 and the record was marked failed.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var image = await response.ReadImageAsync();
        Assert.Equal("Pending", image.Status);

        var command = await FindOutboxMessageAsync(api, "ProcessImage", image.Id);
        Assert.NotNull(command);
        Assert.Contains("process-image", command.DestinationAddress!.ToString());
    }

    [Fact]
    public async Task StatusSteps_GoThroughTheConsumerOutbox()
    {
        var user = await fixture.CreateUserAsync();
        var consumedBefore = await CountConsumedInboxMessagesAsync();

        var image = await user.Client.UploadAsync("compress");
        var completed = await user.Client.WaitForProcessingAsync(image.Id);

        Assert.Equal("Completed", completed.Status);
        // The start and the finish steps each record the consumed message in InboxState
        // (other images still processing in the background may add more).
        Assert.True(await CountConsumedInboxMessagesAsync() >= consumedBefore + 2);
    }

    private Task<int> CountConsumedInboxMessagesAsync() =>
        fixture.QueryDbAsync(db => db.Set<InboxState>().CountAsync(state => state.Consumed != null));

    /// <summary>The undelivered outbox message of type <paramref name="messageType"/> about image <paramref name="imageId"/>.</summary>
    private async Task<OutboxMessage?> FindOutboxMessageAsync(
        WebApplicationFactory<Program> api, string messageType, uint imageId)
    {
        var messages = await fixture.QueryDbAsync(db => db.Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains(messageType))
            .ToListAsync(), api);

        return messages.SingleOrDefault(m =>
        {
            using var body = JsonDocument.Parse(m.Body);
            return body.RootElement.GetProperty("message").GetProperty("imageId").GetUInt32() == imageId;
        });
    }
}
