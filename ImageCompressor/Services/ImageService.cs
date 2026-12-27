using ImageCompressor.Core.Images;
using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Interfaces;
using MassTransit;

namespace ImageCompressor.Services;

/// <summary>
/// Images of a user: uploads for background processing, history and files.
/// Expected errors are <see cref="ApiException"/>; images of other users are reported as missing (404).
/// </summary>
public interface IImageService
{
    /// <summary>Stores the original and queues its compression. Returns the "Pending" record.</summary>
    Task<ProcessedImage> CompressAsync(UploadedFile file, int quality, uint userId, CancellationToken ct = default);

    /// <summary>Stores the original and queues its conversion. Returns the "Pending" record.</summary>
    /// <param name="file">The image.</param>
    /// <param name="format">Name of the target format, see <see cref="OutputFormats"/>.</param>
    /// <param name="quality">Only for lossy formats, ignored for others.</param>
    /// <param name="userId">Owner.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ProcessedImage> ConvertAsync(
        UploadedFile file, string? format, int? quality, uint userId, CancellationToken ct = default);

    /// <summary>Newest first; all operations when <paramref name="operation"/> is <c>null</c>.</summary>
    Task<List<ProcessedImage>> GetHistoryAsync(uint userId, ImageOperation? operation, CancellationToken ct = default);

    Task<ProcessedImage> GetAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Opens the result; 409 until processing completes.</summary>
    Task<StoredFile> OpenResultAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Opens the original; 404 for old records without one.</summary>
    Task<StoredFile> OpenOriginalAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Deletes the record with its original and result files.</summary>
    Task DeleteAsync(uint id, uint userId, CancellationToken ct = default);
}

internal class ImageService(
    IStorageService storage,
    IImageCompressionService compressor,
    IProcessedImageRepository repository,
    ISendEndpointProvider sendEndpointProvider,
    ILogger<ImageService> logger) : IImageService
{
    public Task<ProcessedImage> CompressAsync(
        UploadedFile file, int quality, uint userId, CancellationToken ct = default)
    {
        ValidateQuality(quality);
        return StoreAndQueue(file, ImageOperation.Compress, quality, targetFormat: null, userId, ct);
    }

    public Task<ProcessedImage> ConvertAsync(
        UploadedFile file, string? format, int? quality, uint userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(format))
            throw new ApiException("Output format is required", 400);
        if (!OutputFormats.TryParse(format, out var targetFormat))
            throw new ApiException(
                $"Unsupported output format. Supported: {string.Join(", ", OutputFormats.All.Select(f => f.ToName()))}", 400);

        int? effectiveQuality = null;
        if (targetFormat.IsLossy())
        {
            effectiveQuality = quality ?? CompressionQuality.ConversionDefault;
            ValidateQuality(effectiveQuality.Value);
        }

        return StoreAndQueue(file, ImageOperation.Convert, effectiveQuality, targetFormat, userId, ct);
    }

    public Task<List<ProcessedImage>> GetHistoryAsync(
        uint userId, ImageOperation? operation, CancellationToken ct = default) =>
        repository.GetProcessedImagesByUserId(userId, operation, ct);

    public Task<ProcessedImage> GetAsync(uint id, uint userId, CancellationToken ct = default) =>
        repository.GetProcessedImage(id, userId, ct);

    public async Task<StoredFile> OpenResultAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await repository.GetProcessedImage(id, userId, ct);
        if (image.Status != ProcessingStatus.Completed || image.ResultStorageKey is null)
            throw new ApiException("Image is not ready yet", 409);

        return await Open(image.ResultStorageKey, image.ResultContentType, BuildResultFileName(image), ct);
    }

    public async Task<StoredFile> OpenOriginalAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await repository.GetProcessedImage(id, userId, ct);
        if (image.OriginalStorageKey is null)
            throw new ApiException("Original file is not available", 404);

        return await Open(image.OriginalStorageKey, image.OriginalContentType, image.OriginalFileName, ct);
    }

    public async Task DeleteAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await repository.DeleteProcessedImage(id, userId, ct);

        // The DB row is the source of truth and is already gone; files are removed best effort.
        // If the worker is processing this image right now, it notices the missing row and drops its result.
        await storage.TryDeleteAsync(image.ResultStorageKey, logger);
        await storage.TryDeleteAsync(image.OriginalStorageKey, logger);
    }

    private static void ValidateQuality(int quality)
    {
        if (quality is < CompressionQuality.Min or > CompressionQuality.Max)
            throw new ApiException(
                $"Quality must be between {CompressionQuality.Min} and {CompressionQuality.Max}", 400);
    }

    private async Task<ProcessedImage> StoreAndQueue(
        UploadedFile file,
        ImageOperation operation,
        int? quality,
        OutputFormat? targetFormat,
        uint userId,
        CancellationToken ct)
    {
        // Reject non-images and oversized images right away instead of failing later in the worker.
        var info = await compressor.IdentifyAsync(file.Content, ct);

        if (targetFormat is { } target && target.MimeType() == info.ContentType)
            throw new ApiException($"Image is already in {target.ToName().ToUpperInvariant()} format", 400);

        var originalKey = StorageKeys.OriginalImage(userId, info.FileExtension);
        await storage.UploadAsync(originalKey, file.Content, info.ContentType, ct);

        try
        {
            // The record and its ProcessImage command are committed together (transactional outbox):
            // the command reaches RabbitMQ even if the broker is down right now, and never without the record.
            return await repository.CreateProcessedImage(new ProcessedImageData
            {
                Operation = operation,
                OriginalStorageKey = originalKey,
                OriginalFileName = FileNames.Sanitize(file.FileName, "image" + info.FileExtension),
                OriginalContentType = info.ContentType,
                OriginalSize = file.Size,
                Quality = quality,
                TargetFormat = targetFormat?.ToName(),
                UserId = userId
            }, QueueProcessing, ct);
        }
        catch
        {
            await storage.TryDeleteAsync(originalKey, logger);
            throw;
        }
    }

    /// <summary>
    /// The request-scoped <see cref="ISendEndpointProvider"/> is the bus outbox: this only adds an
    /// <c>OutboxMessage</c> row to the request's DbContext, it does not talk to RabbitMQ.
    /// </summary>
    private async Task QueueProcessing(ProcessedImage image, CancellationToken ct)
    {
        var endpoint = await sendEndpointProvider.GetSendEndpoint(QueueNames.ProcessImageAddress);
        await endpoint.Send(new ProcessImage(image.ProcessedImageId), ct);
    }

    private async Task<StoredFile> Open(string key, string? contentType, string fileName, CancellationToken ct)
    {
        var stored = await storage.DownloadAsync(key, ct) ?? throw new ApiException("Image file not found", 404);
        return new StoredFile(
            stored.Content, string.IsNullOrEmpty(contentType) ? stored.ContentType : contentType, fileName);
    }

    private static string BuildResultFileName(ProcessedImage image)
    {
        var baseName = Path.GetFileNameWithoutExtension(image.OriginalFileName);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = $"image-{image.ProcessedImageId}";

        // A conversion changes the extension, which already tells the files apart.
        var suffix = image.Operation == ImageOperation.Convert ? string.Empty : "-compressed";
        return $"{baseName}{suffix}{Path.GetExtension(image.ResultStorageKey)}";
    }
}
