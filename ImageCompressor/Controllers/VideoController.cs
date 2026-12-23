using ImageCompressor.Core.Video;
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
[Route("api/video")]
public class VideoController(
    IStorageService storageService,
    IVideoCompressionService compressor,
    IProcessedVideoRepository repository,
    ISendEndpointProvider sendEndpointProvider,
    ILogger<VideoController> logger) : ControllerBase
{
    /// <summary>File limit plus headroom for multipart boundaries and the other form fields.</summary>
    private const long MaxUploadRequestSize = VideoLimits.MaxFileSize + 1024 * 1024;

    private const string FileTooLargeMessage = "File is too large: maximum size is 4 GB";

    /// <summary>History of the current user, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ProcessedVideoResponseData>>> GetProcessedVideos(CancellationToken ct)
    {
        var videos = await repository.GetProcessedVideosByUserId(User.GetCurrentUserId(), ct);
        return Ok(videos.Select(video => video.ToResponse()));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ProcessedVideoResponseData>> GetProcessedVideo(uint id, CancellationToken ct)
    {
        var video = await repository.GetProcessedVideo(id, User.GetCurrentUserId(), ct);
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
    [UploadSizeLimit(MaxUploadRequestSize, FileTooLargeMessage)]
    [RequestSizeLimit(MaxUploadRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestSize)]
    public async Task<ActionResult<ProcessedVideoResponseData>> Compress(
        IFormFile? file,
        [FromForm] string? preset = null,
        [FromForm] int? maxResolution = null,
        CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
            throw new BaseExceptions("File is empty", 400);
        if (file.Length > VideoLimits.MaxFileSize)
            throw new BaseExceptions(FileTooLargeMessage, StatusCodes.Status413PayloadTooLarge);

        var parsedPreset = VideoPreset.Balanced;
        if (!string.IsNullOrWhiteSpace(preset) && !VideoPresets.TryParse(preset, out parsedPreset))
            throw new BaseExceptions($"Unsupported preset. Supported: {VideoPresets.SupportedNames}", 400);
        if (maxResolution is not (null or (int)VideoResolution.P720 or (int)VideoResolution.P1080))
            throw new BaseExceptions("Unsupported resolution. Supported: 720, 1080", 400);

        var userId = User.GetCurrentUserId();
        await using var input = file.OpenReadStream();
        var format = await compressor.DetectFormatAsync(input, ct);

        // Never use the client-provided file name as an object key.
        var originalKey = $"videos/originals/{userId}/{Guid.NewGuid():N}{format.FileExtension}";
        await storageService.UploadAsync(originalKey, input, format.ContentType, ct);

        ProcessedVideo video;
        try
        {
            // Committed together with the ProcessVideo command (transactional outbox), as for images.
            video = await repository.CreateProcessedVideo(new ProcessedVideoData
            {
                OriginalStorageKey = originalKey,
                OriginalFileName = FileNames.Sanitize(file.FileName, "video" + format.FileExtension),
                OriginalContentType = format.ContentType,
                OriginalSize = file.Length,
                Preset = parsedPreset.ToName(),
                MaxResolution = maxResolution,
                UserId = userId
            }, QueueProcessing, ct);
        }
        catch
        {
            await DeleteFromStorage(originalKey);
            throw;
        }

        return AcceptedAtAction(nameof(GetProcessedVideo), new { id = video.ProcessedVideoId }, video.ToResponse());
    }

    /// <summary>The result; supports range requests, so players can seek.</summary>
    [HttpGet("{id}/content")]
    public async Task<IActionResult> GetContent(uint id, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var video = await repository.GetProcessedVideo(id, User.GetCurrentUserId(), ct);
        if (video.Status != ImageProcessingStatus.Completed || video.ResultStorageKey is null)
            throw new BaseExceptions("Video is not ready yet", 409);

        var name = Path.GetFileNameWithoutExtension(video.OriginalFileName);
        if (string.IsNullOrWhiteSpace(name))
            name = $"video-{video.ProcessedVideoId}";
        return await StreamFromStorage(video.ResultStorageKey, video.ResultContentType,
            download ? $"{name}-compressed{Path.GetExtension(video.ResultStorageKey)}" : null, ct);
    }

    [HttpGet("{id}/original")]
    public async Task<IActionResult> GetOriginal(uint id, [FromQuery] bool download = false, CancellationToken ct = default)
    {
        var video = await repository.GetProcessedVideo(id, User.GetCurrentUserId(), ct);
        return await StreamFromStorage(
            video.OriginalStorageKey, video.OriginalContentType, download ? video.OriginalFileName : null, ct);
    }

    /// <summary>Deletes the history entry with both files. Processing that is still running stops within seconds.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProcessedVideo(uint id, CancellationToken ct)
    {
        var video = await repository.DeleteProcessedVideo(id, User.GetCurrentUserId(), ct);
        // The row is already gone; files are removed best effort.
        await DeleteFromStorage(video.ResultStorageKey);
        await DeleteFromStorage(video.OriginalStorageKey);
        return NoContent();
    }

    /// <summary>The request-scoped provider is the bus outbox: this only adds a row to the request's DbContext.</summary>
    private async Task QueueProcessing(ProcessedVideo video, CancellationToken ct)
    {
        var endpoint = await sendEndpointProvider.GetSendEndpoint(QueueNames.ProcessVideoAddress);
        await endpoint.Send(new ProcessVideo(video.ProcessedVideoId), ct);
    }

    private async Task<IActionResult> StreamFromStorage(string key, string contentType, string? downloadName, CancellationToken ct)
    {
        var stored = await storageService.OpenSeekableAsync(key, ct)
                     ?? throw new BaseExceptions("Video file not found", 404);

        // Stored objects are immutable (unique key per upload), so the browser may cache them.
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(stored.Content, contentType, downloadName, enableRangeProcessing: true);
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
}
