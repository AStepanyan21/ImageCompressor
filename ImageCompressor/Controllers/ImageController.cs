using ImageCompressor.Core.Services;
using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Filters;
using ImageCompressor.Helpers;
using ImageCompressor.Mapping;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Models.Response;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImageCompressor.Controllers;

[ApiController]
[Authorize]
[Route("api/image")]
public class ImageController(
    IStorageService storageService,
    IImageCompressionService compressor,
    IProcessedImageRepository processedImageRepository,
    ISendEndpointProvider sendEndpointProvider,
    ILogger<ImageController> logger) : ControllerBase
{
    private const int MaxFileNameLength = 255;

    /// <summary>File limit plus headroom for multipart boundaries and the other form fields.</summary>
    private const long MaxUploadRequestSize = ImageLimits.MaxFileSize + 1024 * 1024;

    private const string FileTooLargeMessage = "File is too large: maximum size is 4 GB";

    private static readonly TimeSpan QueueSendTimeout = TimeSpan.FromSeconds(10);

    /// <summary>History of the current user, newest first.</summary>
    /// <param name="operation">"compress" or "convert"; all operations when omitted.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ProcessedImageResponseData>>> GetProcessedImages(
        [FromQuery] string? operation = null,
        CancellationToken ct = default)
    {
        ImageOperation? filter = null;
        if (!string.IsNullOrWhiteSpace(operation))
        {
            if (!Enum.TryParse<ImageOperation>(operation, ignoreCase: true, out var parsed)
                || !Enum.IsDefined(parsed))
                throw new BaseExceptions("Unsupported operation. Supported: compress, convert", 400);
            filter = parsed;
        }

        var images = await processedImageRepository.GetProcessedImagesByUserId(User.GetCurrentUserId(), filter, ct);
        return Ok(images.Select(image => image.ToResponse()));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ProcessedImageResponseData>> GetProcessedImage(uint id, CancellationToken ct)
    {
        var image = await processedImageRepository.GetProcessedImage(id, User.GetCurrentUserId(), ct);
        return Ok(image.ToResponse());
    }

    /// <summary>
    /// Stores the original and queues it for compression in its own format (HEIC/HEIF becomes JPEG).
    /// Returns 202 with the image in "Pending" state; progress is pushed through the SignalR hub and
    /// visible in <c>GET /api/image/{id}</c>.
    /// </summary>
    [HttpPost("compress")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedImageResponseData>> Compress(
        IFormFile? file,
        [FromForm] int quality = CompressionQuality.Default,
        CancellationToken ct = default)
    {
        ValidateFile(file);
        ValidateQuality(quality);

        return await StoreAndQueue(file!, ImageOperation.Compress, quality, targetFormat: null, ct);
    }

    /// <summary>
    /// Stores the original and queues its conversion to <paramref name="format"/>. <paramref name="quality"/>
    /// applies to lossy formats (JPEG, WebP, AVIF, default 90); other formats are converted losslessly.
    /// Returns 202 like <see cref="Compress"/>.
    /// </summary>
    [HttpPost("convert")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedImageResponseData>> Convert(
        IFormFile? file,
        [FromForm] string? format = null,
        [FromForm] int? quality = null,
        CancellationToken ct = default)
    {
        ValidateFile(file);

        if (string.IsNullOrWhiteSpace(format))
            throw new BaseExceptions("Output format is required", 400);
        if (!OutputFormats.TryParse(format, out var targetFormat))
            throw new BaseExceptions(
                $"Unsupported output format. Supported: {string.Join(", ", OutputFormats.All.Select(f => f.ToName()))}", 400);

        int? effectiveQuality = null;
        if (targetFormat.IsLossy())
        {
            effectiveQuality = quality ?? CompressionQuality.ConversionDefault;
            ValidateQuality(effectiveQuality.Value);
        }

        return await StoreAndQueue(file!, ImageOperation.Convert, effectiveQuality, targetFormat, ct);
    }

    [HttpGet("{id}/content")]
    public async Task<IActionResult> GetProcessedImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var image = await processedImageRepository.GetProcessedImage(id, User.GetCurrentUserId(), ct);
        if (image.Status != ImageProcessingStatus.Completed || image.ResultStorageKey is null)
            throw new BaseExceptions("Image is not ready yet", 409);

        return await StreamFromStorage(
            image.ResultStorageKey, image.ResultContentType, BuildDownloadFileName(image), download, ct);
    }

    [HttpGet("{id}/original")]
    public async Task<IActionResult> GetOriginalImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var image = await processedImageRepository.GetProcessedImage(id, User.GetCurrentUserId(), ct);
        if (image.OriginalStorageKey is null)
            throw new BaseExceptions("Original file is not available", 404);

        return await StreamFromStorage(
            image.OriginalStorageKey, image.OriginalContentType, image.OriginalFileName, download, ct);
    }

    /// <summary>Deletes the history entry with its original and result files.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProcessedImage(uint id, CancellationToken ct)
    {
        var image = await processedImageRepository.DeleteProcessedImage(id, User.GetCurrentUserId(), ct);

        // The DB row is the source of truth and is already gone; files are removed best effort.
        // If the worker is processing this image right now, it notices the missing row and drops its result.
        await DeleteFromStorage(image.ResultStorageKey);
        await DeleteFromStorage(image.OriginalStorageKey);

        return NoContent();
    }

    private static void ValidateFile(IFormFile? file)
    {
        if (file == null || file.Length == 0)
            throw new BaseExceptions("File is empty", 400);
        if (file.Length > ImageLimits.MaxFileSize)
            throw new BaseExceptions(FileTooLargeMessage, StatusCodes.Status413PayloadTooLarge);
    }

    private static void ValidateQuality(int quality)
    {
        if (quality is < CompressionQuality.Min or > CompressionQuality.Max)
            throw new BaseExceptions(
                $"Quality must be between {CompressionQuality.Min} and {CompressionQuality.Max}", 400);
    }

    private async Task<ActionResult<ProcessedImageResponseData>> StoreAndQueue(
        IFormFile file,
        ImageOperation operation,
        int? quality,
        OutputFormat? targetFormat,
        CancellationToken ct)
    {
        var userId = User.GetCurrentUserId();

        // ASP.NET Core buffers large multipart files to disk, so this stream is seekable and not held in memory.
        await using var inputStream = file.OpenReadStream();
        // Reject non-images and oversized images right away instead of failing later in the worker.
        var info = await compressor.IdentifyAsync(inputStream, ct);

        if (targetFormat is { } target && target.MimeType() == info.ContentType)
            throw new BaseExceptions($"Image is already in {target.ToName().ToUpperInvariant()} format", 400);

        // Never use the client-provided file name as an object key.
        var originalKey = $"originals/{userId}/{Guid.NewGuid():N}{info.FileExtension}";
        await storageService.UploadAsync(originalKey, inputStream, info.ContentType, ct);

        ProcessedImage image;
        try
        {
            image = await processedImageRepository.CreateProcessedImage(new ProcessedImageData
            {
                Operation = operation,
                OriginalStorageKey = originalKey,
                OriginalFileName = SanitizeFileName(file.FileName, info.FileExtension),
                OriginalContentType = info.ContentType,
                OriginalSize = file.Length,
                Quality = quality,
                TargetFormat = targetFormat?.ToName(),
                UserId = userId
            }, ct);
        }
        catch
        {
            await DeleteFromStorage(originalKey);
            throw;
        }

        await QueueProcessing(image);

        return AcceptedAtAction(nameof(GetProcessedImage), new { id = image.ProcessedImageId }, image.ToResponse());
    }

    private async Task QueueProcessing(ProcessedImage image)
    {
        try
        {
            using var timeout = new CancellationTokenSource(QueueSendTimeout);
            var endpoint = await sendEndpointProvider.GetSendEndpoint(QueueNames.ProcessImageAddress);
            await endpoint.Send(new ProcessImage(image.ProcessedImageId), timeout.Token);
        }
        catch (Exception ex)
        {
            // Not tied to the request token: the record must not stay "Pending" forever.
            logger.LogError(ex, "Failed to queue image {ImageId} for processing", image.ProcessedImageId);
            await processedImageRepository.MarkFailed(
                image.ProcessedImageId, "Image processing service is unavailable", CancellationToken.None);
            throw new BaseExceptions("Image processing service is unavailable, try again later", 503);
        }
    }

    private async Task<IActionResult> StreamFromStorage(
        string key,
        string? contentType,
        string downloadName,
        bool download,
        CancellationToken ct)
    {
        var stored = await storageService.DownloadAsync(key, ct)
                     ?? throw new BaseExceptions("Image file not found", 404);

        var type = string.IsNullOrEmpty(contentType) ? stored.ContentType : contentType;

        // Stored objects are immutable (unique key per upload), so the browser may cache them.
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";

        return download
            ? File(stored.Content, type, downloadName)
            : File(stored.Content, type);
    }

    private async Task DeleteFromStorage(string? key)
    {
        if (key is null)
            return;

        try
        {
            await storageService.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete object {StorageKey}", key);
        }
    }

    private static string SanitizeFileName(string? fileName, string fallbackExtension)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
            name = "image" + fallbackExtension;

        return name.Length > MaxFileNameLength ? name[..MaxFileNameLength] : name;
    }

    private static string BuildDownloadFileName(ProcessedImage image)
    {
        var baseName = Path.GetFileNameWithoutExtension(image.OriginalFileName);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = $"image-{image.ProcessedImageId}";

        // A conversion changes the extension, which already tells the files apart.
        var suffix = image.Operation == ImageOperation.Convert ? string.Empty : "-compressed";
        return $"{baseName}{suffix}{Path.GetExtension(image.ResultStorageKey)}";
    }
}
