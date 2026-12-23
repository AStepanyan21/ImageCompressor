using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// First step: marks the video "Processing", tells the owner and queues the heavy work, all in one transaction
/// (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class StartVideoProcessingConsumer(
    IProcessedVideoRepository repository,
    ILogger<StartVideoProcessingConsumer> logger) : IConsumer<ProcessVideo>
{
    public async Task Consume(ConsumeContext<ProcessVideo> context)
    {
        var ct = context.CancellationToken;
        var videoId = context.Message.VideoId;

        if (!await repository.TryStartProcessing(videoId, ct))
        {
            logger.LogInformation("Video {VideoId} is already finished or deleted, skipping", videoId);
            return;
        }

        await context.Publish(new VideoStatusChanged(videoId), ct);
        var endpoint = await context.GetSendEndpoint(QueueNames.RunVideoProcessingAddress);
        await endpoint.Send(new RunVideoProcessing(videoId), ct);
    }
}

internal class StartVideoProcessingConsumerDefinition : OutboxConsumerDefinition<StartVideoProcessingConsumer>
{
    public StartVideoProcessingConsumerDefinition()
    {
        EndpointName = QueueNames.ProcessVideo;
    }
}
