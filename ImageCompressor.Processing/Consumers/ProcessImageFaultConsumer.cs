using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Marks an image as failed when a step of the pipeline gave up after all retries, and tells the owner in the same
/// transaction (see <see cref="OutboxConsumerDefinition{TConsumer}"/>).
/// </summary>
internal class ProcessImageFaultConsumer(
    IProcessedImageRepository repository,
    ILogger<ProcessImageFaultConsumer> logger) :
    IConsumer<Fault<ProcessImage>>,
    IConsumer<Fault<RunImageProcessing>>,
    IConsumer<Fault<ImageProcessed>>,
    IConsumer<Fault<ImageProcessingFailed>>
{
    public const string ErrorMessage = "Internal error while processing the image";

    public Task Consume(ConsumeContext<Fault<ProcessImage>> context) =>
        MarkFailed(context, context.Message.Message.ImageId);

    public Task Consume(ConsumeContext<Fault<RunImageProcessing>> context) =>
        MarkFailed(context, context.Message.Message.ImageId);

    public Task Consume(ConsumeContext<Fault<ImageProcessed>> context) =>
        MarkFailed(context, context.Message.Message.ImageId);

    public Task Consume(ConsumeContext<Fault<ImageProcessingFailed>> context) =>
        MarkFailed(context, context.Message.Message.ImageId);

    private async Task MarkFailed<T>(ConsumeContext<Fault<T>> context, uint imageId) where T : class
    {
        logger.LogError("{Step} of image {ImageId} failed after retries: {Exceptions}", typeof(T).Name, imageId,
            string.Join("; ", context.Message.Exceptions.Select(e => $"{e.ExceptionType}: {e.Message}")));

        var image = await repository.FindProcessedImage(imageId, context.CancellationToken);
        if (image is null)
            return;

        if (await repository.MarkFailed(imageId, ErrorMessage, context.CancellationToken))
        {
            await context.Publish(
                new ImageStatusChanged(imageId, image.UserId, nameof(ImageProcessingStatus.Failed)),
                context.CancellationToken);
        }
    }
}

internal class ProcessImageFaultConsumerDefinition : OutboxConsumerDefinition<ProcessImageFaultConsumer>;
