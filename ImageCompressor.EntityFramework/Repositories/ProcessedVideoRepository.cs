using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.EntityFramework.Repositories;

/// <summary>Same rules as <see cref="IProcessedImageRepository"/>, for videos.</summary>
public interface IProcessedVideoRepository
{
    /// <summary>
    /// Creates a pending record and calls <paramref name="enqueue"/> with it in the same transaction, so a command
    /// sent through the outbox is committed together with the record.
    /// </summary>
    Task<ProcessedVideo> CreateProcessedVideo(
        ProcessedVideoData data,
        Func<ProcessedVideo, CancellationToken, Task> enqueue,
        CancellationToken ct = default);

    /// <summary>Returns the video only if it belongs to <paramref name="userId"/>, otherwise throws 404.</summary>
    Task<ProcessedVideo> GetProcessedVideo(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Returns the video regardless of owner, or <c>null</c> (for background processing).</summary>
    Task<ProcessedVideo?> FindProcessedVideo(uint id, CancellationToken ct = default);

    /// <summary>Newest first.</summary>
    Task<List<ProcessedVideo>> GetProcessedVideosByUserId(uint userId, CancellationToken ct = default);

    /// <summary>Returns <c>false</c> if the video is already finished or deleted.</summary>
    Task<bool> TryStartProcessing(uint id, CancellationToken ct = default);

    /// <summary>
    /// Saves the progress in percent. Returns <c>false</c> if the video was deleted or finished meanwhile,
    /// i.e. there is no point in processing it any further.
    /// </summary>
    Task<bool> UpdateProgress(uint id, int percent, CancellationToken ct = default);

    /// <summary>Returns <c>false</c> if the video was deleted or finished meanwhile.</summary>
    Task<bool> MarkCompleted(uint id, CompletedVideoData data, CancellationToken ct = default);

    /// <summary>Returns <c>false</c> if the video was deleted or already finished.</summary>
    Task<bool> MarkFailed(uint id, string errorMessage, CancellationToken ct = default);

    /// <summary>Deletes the video of <paramref name="userId"/> and returns it (for storage cleanup); 404 otherwise.</summary>
    Task<ProcessedVideo> DeleteProcessedVideo(uint id, uint userId, CancellationToken ct = default);
}

internal class ProcessedVideoRepository(ApplicationContext context) : IProcessedVideoRepository
{
    private const int MaxErrorMessageLength = 1000;

    public async Task<ProcessedVideo> CreateProcessedVideo(
        ProcessedVideoData data,
        Func<ProcessedVideo, CancellationToken, Task> enqueue,
        CancellationToken ct = default)
    {
        var video = new ProcessedVideo
        {
            OriginalStorageKey = data.OriginalStorageKey,
            OriginalFileName = data.OriginalFileName,
            OriginalContentType = data.OriginalContentType,
            OriginalSize = data.OriginalSize,
            Preset = data.Preset,
            MaxResolution = data.MaxResolution,
            Status = ImageProcessingStatus.Pending,
            CreatedAt = DateTime.UtcNow,
            UserId = data.UserId
        };

        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        context.ProcessedVideos.Add(video);
        await context.SaveChangesAsync(ct); // assigns ProcessedVideoId
        await enqueue(video, ct);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return video;
    }

    public async Task<ProcessedVideo> GetProcessedVideo(uint id, uint userId, CancellationToken ct = default) =>
        await context.ProcessedVideos
            .AsNoTracking()
            .FirstOrDefaultAsync(video => video.ProcessedVideoId == id && video.UserId == userId, ct)
        ?? throw NotFound();

    public Task<ProcessedVideo?> FindProcessedVideo(uint id, CancellationToken ct = default) =>
        context.ProcessedVideos
            .AsNoTracking()
            .FirstOrDefaultAsync(video => video.ProcessedVideoId == id, ct);

    public Task<List<ProcessedVideo>> GetProcessedVideosByUserId(uint userId, CancellationToken ct = default) =>
        context.ProcessedVideos
            .AsNoTracking()
            .Where(video => video.UserId == userId)
            .OrderByDescending(video => video.ProcessedVideoId)
            .ToListAsync(ct);

    public async Task<bool> TryStartProcessing(uint id, CancellationToken ct = default) =>
        await Unfinished(id)
            .ExecuteUpdateAsync(s => s.SetProperty(video => video.Status, ImageProcessingStatus.Processing), ct) > 0;

    public async Task<bool> UpdateProgress(uint id, int percent, CancellationToken ct = default) =>
        await InProcessing(id)
            .ExecuteUpdateAsync(s => s.SetProperty(video => video.Progress, percent), ct) > 0;

    public async Task<bool> MarkCompleted(uint id, CompletedVideoData data, CancellationToken ct = default) =>
        await InProcessing(id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(video => video.Status, ImageProcessingStatus.Completed)
                .SetProperty(video => video.Progress, 100)
                .SetProperty(video => video.ResultStorageKey, data.ResultStorageKey)
                .SetProperty(video => video.ResultContentType, data.ResultContentType)
                .SetProperty(video => video.ResultSize, data.ResultSize)
                .SetProperty(video => video.DurationSeconds, data.DurationSeconds)
                .SetProperty(video => video.OriginalWidth, data.OriginalWidth)
                .SetProperty(video => video.OriginalHeight, data.OriginalHeight)
                .SetProperty(video => video.ResultWidth, data.ResultWidth)
                .SetProperty(video => video.ResultHeight, data.ResultHeight)
                .SetProperty(video => video.ProcessedAt, DateTime.UtcNow), ct) > 0;

    public async Task<bool> MarkFailed(uint id, string errorMessage, CancellationToken ct = default)
    {
        var message = errorMessage.Length > MaxErrorMessageLength ? errorMessage[..MaxErrorMessageLength] : errorMessage;
        return await Unfinished(id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(video => video.Status, ImageProcessingStatus.Failed)
                .SetProperty(video => video.ErrorMessage, message)
                .SetProperty(video => video.ProcessedAt, DateTime.UtcNow), ct) > 0;
    }

    public async Task<ProcessedVideo> DeleteProcessedVideo(uint id, uint userId, CancellationToken ct = default)
    {
        var video = await GetProcessedVideo(id, userId, ct);
        // Not Remove + SaveChanges: a parallel delete of the same video is a 404, not a concurrency error.
        var deleted = await context.ProcessedVideos
            .Where(v => v.ProcessedVideoId == id && v.UserId == userId)
            .ExecuteDeleteAsync(ct);
        return deleted > 0 ? video : throw NotFound();
    }

    private IQueryable<ProcessedVideo> Unfinished(uint id) => context.ProcessedVideos
        .Where(video => video.ProcessedVideoId == id
                        && (video.Status == ImageProcessingStatus.Pending
                            || video.Status == ImageProcessingStatus.Processing));

    private IQueryable<ProcessedVideo> InProcessing(uint id) => context.ProcessedVideos
        .Where(video => video.ProcessedVideoId == id && video.Status == ImageProcessingStatus.Processing);

    private static BaseExceptions NotFound() => new("Video not found", 404);
}
