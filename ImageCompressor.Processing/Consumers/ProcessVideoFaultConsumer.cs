using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Marks a video as failed when a step of the pipeline gave up after all retries, and tells the owner in the same
/// transaction (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class ProcessVideoFaultConsumer(
    IProcessedVideoRepository repository,
    ILogger<ProcessVideoFaultConsumer> logger) :
    IConsumer<Fault<ProcessVideo>>,
    IConsumer<Fault<RunVideoProcessing>>,
    IConsumer<Fault<VideoProcessed>>,
    IConsumer<Fault<VideoProcessingFailed>>
{
    public const string ErrorMessage = "Internal error while processing the video";

    public Task Consume(ConsumeContext<Fault<ProcessVideo>> context) =>
        MarkFailed(context, context.Message.Message.VideoId);

    public Task Consume(ConsumeContext<Fault<RunVideoProcessing>> context) =>
        MarkFailed(context, context.Message.Message.VideoId);

    public Task Consume(ConsumeContext<Fault<VideoProcessed>> context) =>
        MarkFailed(context, context.Message.Message.VideoId);

    public Task Consume(ConsumeContext<Fault<VideoProcessingFailed>> context) =>
        MarkFailed(context, context.Message.Message.VideoId);

    private async Task MarkFailed<T>(ConsumeContext<Fault<T>> context, uint videoId) where T : class
    {
        logger.LogError("{Step} of video {VideoId} failed after retries: {Exceptions}", typeof(T).Name, videoId,
            string.Join("; ", context.Message.Exceptions.Select(e => $"{e.ExceptionType}: {e.Message}")));

        if (await repository.MarkFailed(videoId, ErrorMessage, context.CancellationToken))
            await context.Publish(new VideoStatusChanged(videoId), context.CancellationToken);
    }
}

internal class ProcessVideoFaultConsumerDefinition : OutboxConsumerDefinition<ProcessVideoFaultConsumer>;
