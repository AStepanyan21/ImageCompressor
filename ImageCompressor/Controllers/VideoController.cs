using ImageCompressor.Core.Video;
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
[Route("api/video")]
public class VideoController(IVideoService videoService) : ControllerBase
{
    /// <summary>File limit plus headroom for multipart boundaries and the other form fields.</summary>
    private const long MaxUploadRequestSize = VideoLimits.MaxFileSize + 1024 * 1024;

    /// <summary>History of the current user, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ProcessedVideoResponseData>>> GetProcessedVideos(CancellationToken ct)
    {
        var videos = await videoService.GetHistoryAsync(User.GetCurrentUserId(), ct);
        return Ok(videos.Select(video => video.ToResponse()));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ProcessedVideoResponseData>> GetProcessedVideo(uint id, CancellationToken ct)
    {
        var video = await videoService.GetAsync(id, User.GetCurrentUserId(), ct);
        return Ok(video.ToResponse());
    }

    /// <summary>
    /// Stores the original (MP4, MOV, MKV, WebM) and queues its compression to MP4 (H.264). Returns 202 with the
    /// video in "Pending" state. Only the file signature is checked here: a damaged, too long or too large (over 4K)
    /// video becomes "Failed" during processing.
    /// </summary>
    /// <param name="file">The video.</param>
    /// <param name="preset">"high", "balanced" (default) or "small".</param>
    /// <param name="maxResolution">720 or 1080: limit of the shorter side; the resolution is kept when omitted.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("compress")]
    [UploadSizeLimit(MaxUploadRequestSize, FileTransferHelper.FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedVideoResponseData>> Compress(
        IFormFile? file,
        [FromForm] string? preset = null,
        [FromForm] int? maxResolution = null,
        CancellationToken ct = default)
    {
        var upload = file.OpenUpload(VideoLimits.MaxFileSize);
        await using var content = upload.Content;

        var video = await videoService.CompressAsync(upload, preset, maxResolution, User.GetCurrentUserId(), ct);
        return AcceptedAtAction(nameof(GetProcessedVideo), new { id = video.ProcessedVideoId }, video.ToResponse());
    }

    /// <summary>The result; supports range requests, so players can seek.</summary>
    [HttpGet("{id}/content")]
    public async Task<IActionResult> GetContent(uint id, [FromQuery] bool download = false, CancellationToken ct = default) =>
        this.StoredFile(await videoService.OpenResultAsync(id, User.GetCurrentUserId(), ct), download,
            enableRangeProcessing: true);

    [HttpGet("{id}/original")]
    public async Task<IActionResult> GetOriginal(uint id, [FromQuery] bool download = false, CancellationToken ct = default) =>
        this.StoredFile(await videoService.OpenOriginalAsync(id, User.GetCurrentUserId(), ct), download,
            enableRangeProcessing: true);

    /// <summary>Deletes the history entry with both files. Processing that is still running stops within seconds.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProcessedVideo(uint id, CancellationToken ct)
    {
        await videoService.DeleteAsync(id, User.GetCurrentUserId(), ct);
        return NoContent();
    }
}
