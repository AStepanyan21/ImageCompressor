using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Last step: marks the image "Completed" or "Failed" and tells the owner, in one transaction
/// (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class FinishImageProcessingConsumer(
    IProcessedImageRepository repository,
    IStorageService storage,
    ILogger<FinishImageProcessingConsumer> logger) : IConsumer<ImageProcessed>, IConsumer<ImageProcessingFailed>
{
    public async Task Consume(ConsumeContext<ImageProcessed> context)
    {
        var ct = context.CancellationToken;
        var message = context.Message;

        var completed = await repository.MarkCompleted(message.ImageId, new CompletedImageData
        {
            ResultStorageKey = message.ResultStorageKey,
            ResultContentType = message.ResultContentType,
            ResultSize = message.ResultSize
        }, ct);

        if (!completed)
        {
            // Deleted while it was processed, or finished by another delivery of the heavy step: this result
            // is not referenced by anything. Deleting a missing object is a no-op, so a retry is harmless.
            logger.LogInformation("Image {ImageId} changed during processing, discarding the result", message.ImageId);
            await storage.DeleteAsync(message.ResultStorageKey, CancellationToken.None);
            return;
        }

        await context.Publish(new ImageStatusChanged(message.ImageId), ct);
    }

    public async Task Consume(ConsumeContext<ImageProcessingFailed> context)
    {
        var message = context.Message;
        if (await repository.MarkFailed(message.ImageId, message.ErrorMessage, context.CancellationToken))
            await context.Publish(new ImageStatusChanged(message.ImageId), context.CancellationToken);
    }
}

internal class FinishImageProcessingConsumerDefinition : OutboxConsumerDefinition<FinishImageProcessingConsumer>
{
    public FinishImageProcessingConsumerDefinition()
    {
        EndpointName = QueueNames.FinishImageProcessing;
    }
}
