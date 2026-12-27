using ImageCompressor.Core.Images;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Exceptions;
using ImageCompressor.Filters;
using ImageCompressor.Helpers;
using ImageCompressor.Mapping;
using ImageCompressor.Models.Response;
using ImageCompressor.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImageCompressor.Controllers;

[ApiController]
[Authorize]
[Route("api/image")]
public class ImageController(IImageService imageService) : ControllerBase
{
    /// <summary>File limit plus headroom for multipart boundaries and the other form fields.</summary>
    private const long MaxUploadRequestSize = ImageLimits.MaxFileSize + 1024 * 1024;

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
                throw new ApiException("Unsupported operation. Supported: compress, convert", 400);
            filter = parsed;
        }

        var images = await imageService.GetHistoryAsync(User.GetCurrentUserId(), filter, ct);
        return Ok(images.Select(image => image.ToResponse()));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ProcessedImageResponseData>> GetProcessedImage(uint id, CancellationToken ct)
    {
        var image = await imageService.GetAsync(id, User.GetCurrentUserId(), ct);
        return Ok(image.ToResponse());
    }

    /// <summary>
    /// Stores the original and queues it for compression in its own format (HEIC/HEIF becomes JPEG).
    /// Returns 202 with the image in "Pending" state; progress is pushed through the SignalR hub and
    /// visible in <c>GET /api/image/{id}</c>.
    /// </summary>
    [HttpPost("compress")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTransferHelper.FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedImageResponseData>> Compress(
        IFormFile? file,
        [FromForm] int quality = CompressionQuality.Default,
        CancellationToken ct = default)
    {
        var upload = file.OpenUpload(ImageLimits.MaxFileSize);
        await using var content = upload.Content;

        return AcceptedImage(await imageService.CompressAsync(upload, quality, User.GetCurrentUserId(), ct));
    }

    /// <summary>
    /// Stores the original and queues its conversion to <paramref name="format"/>. <paramref name="quality"/>
    /// applies to lossy formats (JPEG, WebP, AVIF, default 90); other formats are converted losslessly.
    /// Returns 202 like <see cref="Compress"/>.
    /// </summary>
    [HttpPost("convert")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTransferHelper.FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedImageResponseData>> Convert(
        IFormFile? file,
        [FromForm] string? format = null,
        [FromForm] int? quality = null,
        CancellationToken ct = default)
    {
        var upload = file.OpenUpload(ImageLimits.MaxFileSize);
        await using var content = upload.Content;

        return AcceptedImage(await imageService.ConvertAsync(upload, format, quality, User.GetCurrentUserId(), ct));
    }

    [HttpGet("{id}/content")]
    public async Task<IActionResult> GetProcessedImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default) =>
        this.StoredFile(await imageService.OpenResultAsync(id, User.GetCurrentUserId(), ct), download);

    [HttpGet("{id}/original")]
    public async Task<IActionResult> GetOriginalImageContent(
        uint id,
        [FromQuery] bool download = false,
        CancellationToken ct = default) =>
        this.StoredFile(await imageService.OpenOriginalAsync(id, User.GetCurrentUserId(), ct), download);

    /// <summary>Deletes the history entry with its original and result files.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProcessedImage(uint id, CancellationToken ct)
    {
        await imageService.DeleteAsync(id, User.GetCurrentUserId(), ct);
        return NoContent();
    }

    private AcceptedAtActionResult AcceptedImage(ProcessedImage image) =>
        AcceptedAtAction(nameof(GetProcessedImage), new { id = image.ProcessedImageId }, image.ToResponse());
}
