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
    ICompressedImageRepository compressedImageRepository,
    ISendEndpointProvider sendEndpointProvider,
    ILogger<ImageController> logger) : ControllerBase
{
    private const int MaxFileNameLength = 255;

    /// <summary>File limit plus headroom for multipart boundaries and the other form fields.</summary>
    private const long MaxUploadRequestSize = ImageLimits.MaxFileSize + 1024 * 1024;

    private const string FileTooLargeMessage = "File is too large: maximum size is 4 GB";

    private static readonly TimeSpan QueueSendTimeout = TimeSpan.FromSeconds(10);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<CompressedImageResponseData>>> GetCompressedImages(CancellationToken ct)
    {
        var userId = User.GetCurrentUserId();
        var images = await compressedImageRepository.GetCompressedImagesByUserId(userId, ct);

        return Ok(images.Select(image => image.ToResponse()));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<CompressedImageResponseData>> GetCompressedImage(uint id, CancellationToken ct)
    {
        var image = await compressedImageRepository.GetCompressedImage(id, User.GetCurrentUserId(), ct);
        return Ok(image.ToResponse());
    }

    /// <summary>
    /// Stores the original and queues it for compression. Returns 202 with the image in "Pending" state;
    /// progress is pushed through the SignalR hub and visible in <c>GET /api/image/{id}</c>.
    /// </summary>
    [HttpPost("upload")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<CompressedImageResponseData>> UploadAndCompress(
        IFormFile? file,
        [FromForm] int quality = CompressionQuality.Default,
        [FromForm] string? format = null,
        CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
            throw new BaseExceptions("File is empty", 400);
        if (file.Length > ImageLimits.MaxFileSize)
            throw new BaseExceptions(FileTooLargeMessage, StatusCodes.Status413PayloadTooLarge);
        if (quality is < CompressionQuality.Min or > CompressionQuality.Max)
            throw new BaseExceptions(
                $"Quality must be between {CompressionQuality.Min} and {CompressionQuality.Max}", 400);

        OutputFormat? targetFormat = null;
        if (!string.IsNullOrWhiteSpace(format))
        {
            if (!OutputFormats.TryParse(format, out var parsed))
                throw new BaseExceptions(
                    $"Unsupported output format. Supported: {string.Join(", ", OutputFormats.All.Select(f => f.ToName()))}", 400);
            targetFormat = parsed;
        }

        var userId = User.GetCurrentUserId();

        // ASP.NET Core buffers large multipart files to disk, so this stream is seekable and not held in memory.
        await using var inputStream = file.OpenReadStream();
        // Reject non-images and oversized images right away instead of failing later in the worker.
        var info = await compressor.IdentifyAsync(inputStream, ct);

        // Never use the client-provided file name as an object key.
        var originalKey = $"originals/{userId}/{Guid.NewGuid():N}{info.FileExtension}";
        await storageService.UploadAsync(originalKey, inputStream, info.ContentType, ct);

        CompressedImage image;
        try
        {
            image = await compressedImageRepository.CreateCompressedImage(new CompressedImageData
            {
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

        await QueueCompression(image);

        return AcceptedAtAction(nameof(GetCompressedImage), new { id = image.CompressedImageId }, image.ToResponse());
    }

    [HttpGet("{id}/content")]
    public async Task<IActionResult> GetCompressedImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var image = await compressedImageRepository.GetCompressedImage(id, User.GetCurrentUserId(), ct);
        if (image.Status != ImageProcessingStatus.Completed || image.StorageKey is null)
            throw new BaseExceptions("Image is not ready yet", 409);

        return await StreamFromStorage(image.StorageKey, image.ContentType, BuildDownloadFileName(image), download, ct);
    }

    [HttpGet("{id}/original")]
    public async Task<IActionResult> GetOriginalImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var image = await compressedImageRepository.GetCompressedImage(id, User.GetCurrentUserId(), ct);
        if (image.OriginalStorageKey is null)
            throw new BaseExceptions("Original file is not available", 404);

        return await StreamFromStorage(
            image.OriginalStorageKey, image.OriginalContentType, image.OriginalFileName, download, ct);
    }

    /// <summary>Deletes the history entry with its original and compressed files.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteCompressedImage(uint id, CancellationToken ct)
    {
        var image = await compressedImageRepository.DeleteCompressedImage(id, User.GetCurrentUserId(), ct);

        // The DB row is the source of truth and is already gone; files are removed best effort.
        // If the worker is processing this image right now, it notices the missing row and drops its result.
        await DeleteFromStorage(image.StorageKey);
        await DeleteFromStorage(image.OriginalStorageKey);

        return NoContent();
    }

    private async Task QueueCompression(CompressedImage image)
    {
        try
        {
            using var timeout = new CancellationTokenSource(QueueSendTimeout);
            var endpoint = await sendEndpointProvider.GetSendEndpoint(QueueNames.CompressImageAddress);
            await endpoint.Send(new CompressImage(image.CompressedImageId), timeout.Token);
        }
        catch (Exception ex)
        {
            // Not tied to the request token: the record must not stay "Pending" forever.
            logger.LogError(ex, "Failed to queue image {ImageId} for compression", image.CompressedImageId);
            await compressedImageRepository.MarkFailed(
                image.CompressedImageId, "Compression service is unavailable", CancellationToken.None);
            throw new BaseExceptions("Compression service is unavailable, try again later", 503);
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

    private static string BuildDownloadFileName(CompressedImage image)
    {
        var baseName = Path.GetFileNameWithoutExtension(image.OriginalFileName);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = $"image-{image.CompressedImageId}";

        return $"{baseName}-compressed{Path.GetExtension(image.StorageKey)}";
    }
}
