using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// First step: marks the image "Processing", tells the owner and queues the heavy work, all in one transaction
/// (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class StartImageProcessingConsumer(
    IProcessedImageRepository repository,
    ILogger<StartImageProcessingConsumer> logger) : IConsumer<ProcessImage>
{
    public async Task Consume(ConsumeContext<ProcessImage> context)
    {
        var ct = context.CancellationToken;
        var imageId = context.Message.ImageId;

        var image = await repository.FindProcessedImage(imageId, ct);
        if (image is null)
        {
            logger.LogInformation("Image {ImageId} was deleted before processing", imageId);
            return;
        }

        if (!await repository.TryStartProcessing(imageId, ct))
        {
            logger.LogInformation("Image {ImageId} is already {Status}, skipping", imageId, image.Status);
            return;
        }

        await context.Publish(
            new ImageStatusChanged(imageId, image.UserId, nameof(ImageProcessingStatus.Processing)), ct);
        var endpoint = await context.GetSendEndpoint(QueueNames.RunImageProcessingAddress);
        await endpoint.Send(new RunImageProcessing(imageId), ct);
    }
}

internal class StartImageProcessingConsumerDefinition : OutboxConsumerDefinition<StartImageProcessingConsumer>
{
    public StartImageProcessingConsumerDefinition()
    {
        EndpointName = QueueNames.ProcessImage;
    }
}
