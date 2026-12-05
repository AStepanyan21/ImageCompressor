using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>Marks an image as failed when <see cref="ProcessImageConsumer"/> gave up after all retries.</summary>
internal class ProcessImageFaultConsumer(
    IProcessedImageRepository repository,
    ILogger<ProcessImageFaultConsumer> logger) : IConsumer<Fault<ProcessImage>>
{
    public const string ErrorMessage = "Internal error while processing the image";

    public async Task Consume(ConsumeContext<Fault<ProcessImage>> context)
    {
        var imageId = context.Message.Message.ImageId;
        logger.LogError("Processing of image {ImageId} failed after retries: {Exceptions}", imageId,
            string.Join("; ", context.Message.Exceptions.Select(e => $"{e.ExceptionType}: {e.Message}")));

        var image = await repository.FindProcessedImage(imageId, context.CancellationToken);
        if (image is null)
            return;

        if (await repository.MarkFailed(imageId, ErrorMessage, context.CancellationToken))
        {
            await context.Publish(new ImageStatusChanged(imageId, image.UserId, nameof(ImageProcessingStatus.Failed)));
        }
    }
}
