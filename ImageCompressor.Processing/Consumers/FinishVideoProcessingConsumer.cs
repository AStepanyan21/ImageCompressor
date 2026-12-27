using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Last step: marks the video "Completed" or "Failed" and tells the owner, in one transaction
/// (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class FinishVideoProcessingConsumer(
    IProcessedVideoRepository repository,
    IStorageService storage,
    ILogger<FinishVideoProcessingConsumer> logger) : IConsumer<VideoProcessed>, IConsumer<VideoProcessingFailed>
{
    public async Task Consume(ConsumeContext<VideoProcessed> context)
    {
        var ct = context.CancellationToken;
        var message = context.Message;

        var completed = await repository.MarkCompleted(message.VideoId, new CompletedVideoData
        {
            ResultStorageKey = message.ResultStorageKey,
            ResultContentType = message.ResultContentType,
            ResultSize = message.ResultSize,
            DurationSeconds = message.DurationSeconds,
            OriginalWidth = message.OriginalWidth,
            OriginalHeight = message.OriginalHeight,
            ResultWidth = message.ResultWidth,
            ResultHeight = message.ResultHeight
        }, ct);

        if (!completed)
        {
            // Deleted meanwhile, or finished by another delivery of the heavy step: nothing references this result.
            logger.LogInformation("Video {VideoId} changed during processing, discarding the result", message.VideoId);
            await storage.DeleteAsync(message.ResultStorageKey, CancellationToken.None);
            return;
        }

        await context.Publish(new VideoStatusChanged(message.VideoId), ct);
    }

    public async Task Consume(ConsumeContext<VideoProcessingFailed> context)
    {
        var message = context.Message;
        if (await repository.MarkFailed(message.VideoId, message.ErrorMessage, context.CancellationToken))
            await context.Publish(new VideoStatusChanged(message.VideoId), context.CancellationToken);
    }
}

internal class FinishVideoProcessingConsumerDefinition : OutboxConsumerDefinition<FinishVideoProcessingConsumer>
{
    public FinishVideoProcessingConsumerDefinition()
    {
        EndpointName = QueueNames.FinishVideoProcessing;
    }
}
