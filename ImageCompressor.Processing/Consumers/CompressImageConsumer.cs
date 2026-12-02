using ImageCompressor.Core.Services;
using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Storage.Interfaces;
using ImageCompressor.Processing.Options;
using MassTransit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Downloads the original to a temp file, compresses/converts it to another temp file and uploads the result.
/// Temp files (not memory) are used because uploads can be up to 4 GB.
/// </summary>
internal class CompressImageConsumer(
    ICompressedImageRepository repository,
    IStorageService storage,
    IImageCompressionService compressor,
    IOptions<WorkerOptions> options,
    ILogger<CompressImageConsumer> logger) : IConsumer<CompressImage>
{
    public async Task Consume(ConsumeContext<CompressImage> context)
    {
        var ct = context.CancellationToken;
        var imageId = context.Message.ImageId;

        var image = await repository.FindCompressedImage(imageId, ct);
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

        await PublishStatus(context, image, ImageProcessingStatus.Processing);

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
            result = await compressor.CompressAsync(input, output, new CompressionOptions(image.Quality, ParseTarget(image)), ct);
        }
        catch (BaseExceptions ex)
        {
            // Bad input (not an image, too many pixels, ...): retrying will not help.
            await Fail(context, image, ex.Message);
            return;
        }

        var storageKey = $"compressed/{image.UserId}/{Guid.NewGuid():N}{result.FileExtension}";
        output.Position = 0;
        await storage.UploadAsync(storageKey, output, result.ContentType, ct);

        var completed = await repository.MarkCompleted(imageId, new CompletedImageData
        {
            StorageKey = storageKey,
            ContentType = result.ContentType,
            CompressedSize = result.CompressedSize
        }, ct);

        if (!completed)
        {
            // Deleted (or finished by another delivery) while we were compressing: drop our result.
            logger.LogInformation("Image {ImageId} changed during processing, discarding the result", imageId);
            await storage.DeleteAsync(storageKey, CancellationToken.None);
            return;
        }

        logger.LogInformation(
            "Image {ImageId} compressed: {OriginalSize} -> {CompressedSize} bytes ({ContentType})",
            imageId, result.OriginalSize, result.CompressedSize, result.ContentType);
        await PublishStatus(context, image, ImageProcessingStatus.Completed);
    }

    private static OutputFormat? ParseTarget(CompressedImage image) =>
        OutputFormats.TryParse(image.TargetFormat, out var format) ? format : null;

    private async Task Fail(ConsumeContext context, CompressedImage image, string message)
    {
        logger.LogWarning("Image {ImageId} failed: {Error}", image.CompressedImageId, message);
        if (await repository.MarkFailed(image.CompressedImageId, message, context.CancellationToken))
            await PublishStatus(context, image, ImageProcessingStatus.Failed);
    }

    private static Task PublishStatus(ConsumeContext context, CompressedImage image, ImageProcessingStatus status) =>
        context.Publish(new ImageStatusChanged(image.CompressedImageId, image.UserId, status.ToString()));

    private static FileStream CreateTempFile(string directory) => new(
        Path.Combine(directory, $"imgc-{Guid.NewGuid():N}.tmp"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 81920,
        FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}
