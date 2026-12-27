using ImageCompressor.Core.Images;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Options;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// The heavy step: downloads the original to a temp file, compresses or converts it to another temp file and
/// uploads the result. Temp files (not memory) are used because uploads can be up to 4 GB.
/// </summary>
/// <remarks>
/// Runs without a database transaction (processing can take minutes) and does not change the status itself:
/// it sends <see cref="ImageProcessed"/> or <see cref="ImageProcessingFailed"/> to
/// <see cref="FinishImageProcessingConsumer"/>, which does it together with the event. If the message cannot be
/// sent, the consumer fails and the message is retried.
/// </remarks>
internal class ProcessImageConsumer(
    IProcessedImageRepository repository,
    IStorageService storage,
    IImageCompressionService compressor,
    IOptions<WorkerOptions> options,
    ILogger<ProcessImageConsumer> logger) : IConsumer<RunImageProcessing>
{
    public async Task Consume(ConsumeContext<RunImageProcessing> context)
    {
        var ct = context.CancellationToken;
        var imageId = context.Message.ImageId;

        var image = await repository.FindProcessedImage(imageId, ct);
        if (image is null)
        {
            logger.LogInformation("Image {ImageId} was deleted before processing", imageId);
            return;
        }

        if (image.Status != ProcessingStatus.Processing)
        {
            // A redelivery after the image was already finished.
            logger.LogInformation("Image {ImageId} is already {Status}, skipping", imageId, image.Status);
            return;
        }

        if (image.OriginalStorageKey is null)
        {
            await Fail(context, image, "Original file is missing");
            return;
        }

        var tempDirectory = string.IsNullOrWhiteSpace(options.Value.TempDirectory)
            ? Path.GetTempPath()
            : options.Value.TempDirectory;
        await using var input = CreateTempFile(tempDirectory);
        await using var output = CreateTempFile(tempDirectory);

        var stored = await storage.DownloadAsync(image.OriginalStorageKey, ct);
        if (stored is null)
        {
            await Fail(context, image, "Original file is missing");
            return;
        }

        await using (stored.Content)
        {
            await stored.Content.CopyToAsync(input, ct);
        }

        CompressionResult result;
        try
        {
            // No quality means a lossless conversion: encode at max quality (no palette reduction, lossless WebP).
            var options = new CompressionOptions(image.Quality ?? CompressionQuality.Max, ParseTarget(image));
            result = await compressor.CompressAsync(input, output, options, ct);
        }
        catch (ApiException ex)
        {
            // Bad input (not an image, too many pixels, ...): retrying will not help.
            await Fail(context, image, ex.Message);
            return;
        }

        var storageKey = image.Operation == ImageOperation.Convert
            ? StorageKeys.ConvertedImage(image.UserId, result.FileExtension)
            : StorageKeys.CompressedImage(image.UserId, result.FileExtension);
        output.Position = 0;
        await storage.UploadAsync(storageKey, output, result.ContentType, ct);

        try
        {
            await SendToFinish(context,
                new ImageProcessed(imageId, storageKey, result.ContentType, result.CompressedSize));
        }
        catch
        {
            // The retry uploads a new result under a new key: do not leave this one behind.
            await storage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }

        logger.LogInformation(
            "Image {ImageId} processed ({Operation}): {OriginalSize} -> {ResultSize} bytes ({ContentType})",
            imageId, image.Operation, result.OriginalSize, result.CompressedSize, result.ContentType);
    }

    private static OutputFormat? ParseTarget(ProcessedImage image) =>
        OutputFormats.TryParse(image.TargetFormat, out var format) ? format : null;

    private async Task Fail(ConsumeContext context, ProcessedImage image, string message)
    {
        logger.LogWarning("Image {ImageId} failed: {Error}", image.ProcessedImageId, message);
        await SendToFinish(context, new ImageProcessingFailed(image.ProcessedImageId, message));
    }

    private static async Task SendToFinish<T>(ConsumeContext context, T message) where T : class
    {
        var endpoint = await context.GetSendEndpoint(QueueNames.FinishImageProcessingAddress);
        await endpoint.Send(message, context.CancellationToken);
    }

    private static FileStream CreateTempFile(string directory) => new(
        Path.Combine(directory, $"imgc-{Guid.NewGuid():N}.tmp"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 81920,
        FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}
