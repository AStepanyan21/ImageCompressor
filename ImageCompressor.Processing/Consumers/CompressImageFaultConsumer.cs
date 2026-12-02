using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Processing.Consumers;

/// <summary>Marks an image as failed when <see cref="CompressImageConsumer"/> gave up after all retries.</summary>
internal class CompressImageFaultConsumer(
    ICompressedImageRepository repository,
    ILogger<CompressImageFaultConsumer> logger) : IConsumer<Fault<CompressImage>>
{
    public const string ErrorMessage = "Internal error while compressing the image";

    public async Task Consume(ConsumeContext<Fault<CompressImage>> context)
    {
        var imageId = context.Message.Message.ImageId;
        logger.LogError("Compression of image {ImageId} failed after retries: {Exceptions}", imageId,
            string.Join("; ", context.Message.Exceptions.Select(e => $"{e.ExceptionType}: {e.Message}")));

        var image = await repository.FindCompressedImage(imageId, context.CancellationToken);
        if (image is null)
            return;

        if (await repository.MarkFailed(imageId, ErrorMessage, context.CancellationToken))
        {
            await context.Publish(new ImageStatusChanged(imageId, image.UserId, nameof(ImageProcessingStatus.Failed)));
        }
    }
}
