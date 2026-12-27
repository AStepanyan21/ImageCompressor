using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Hubs;
using ImageCompressor.Mapping;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.AspNetCore.SignalR;

namespace ImageCompressor.Consumers;

/// <summary>
/// Forwards worker status events to the image owner's SignalR connections. Runs on a temporary,
/// per-instance queue, so every API instance gets every event and notifies its own connections.
/// </summary>
public class ImageStatusChangedConsumer(
    IProcessedImageRepository repository,
    IHubContext<ProcessingHub> hubContext) : IConsumer<ImageStatusChanged>
{
    public async Task Consume(ConsumeContext<ImageStatusChanged> context)
    {
        var message = context.Message;
        var image = await repository.FindProcessedImage(message.ImageId, context.CancellationToken);
        if (image is null)
            return; // Deleted meanwhile.

        await hubContext.Clients
            .User(image.UserId.ToString())
            .SendAsync(ProcessingHub.ImageUpdatedMethod, image.ToResponse(), context.CancellationToken);
    }
}
