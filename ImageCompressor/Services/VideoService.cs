using ImageCompressor.Core.Video;
using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Interfaces;
using MassTransit;

namespace ImageCompressor.Services;

/// <summary>Same rules as <see cref="IImageService"/>, for videos.</summary>
public interface IVideoService
{
    /// <summary>
    /// Stores the original and queues its compression. Returns the "Pending" record. Only the file signature is
    /// checked here, the rest during processing.
    /// </summary>
    /// <param name="file">The video.</param>
    /// <param name="preset">Name of the preset, see <see cref="VideoPresets"/>; "balanced" when empty.</param>
    /// <param name="maxResolution">720, 1080 or <c>null</c> to keep the resolution.</param>
    /// <param name="userId">Owner.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ProcessedVideo> CompressAsync(
        UploadedFile file, string? preset, int? maxResolution, uint userId, CancellationToken ct = default);

    /// <summary>Newest first.</summary>
    Task<List<ProcessedVideo>> GetHistoryAsync(uint userId, CancellationToken ct = default);

    Task<ProcessedVideo> GetAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Opens the result as a seekable stream; 409 until processing completes.</summary>
    Task<StoredFile> OpenResultAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Opens the original as a seekable stream.</summary>
    Task<StoredFile> OpenOriginalAsync(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Deletes the record with both files. Processing that is still running stops within seconds.</summary>
    Task DeleteAsync(uint id, uint userId, CancellationToken ct = default);
}

internal class VideoService(
    IStorageService storage,
    IVideoCompressionService compressor,
    IProcessedVideoRepository repository,
    ISendEndpointProvider sendEndpointProvider,
    ILogger<VideoService> logger) : IVideoService
{
    public async Task<ProcessedVideo> CompressAsync(
        UploadedFile file, string? preset, int? maxResolution, uint userId, CancellationToken ct = default)
    {
        var parsedPreset = VideoPreset.Balanced;
        if (!string.IsNullOrWhiteSpace(preset) && !VideoPresets.TryParse(preset, out parsedPreset))
            throw new ApiException($"Unsupported preset. Supported: {VideoPresets.SupportedNames}", 400);
        if (maxResolution is not (null or (int)VideoResolution.P720 or (int)VideoResolution.P1080))
            throw new ApiException("Unsupported resolution. Supported: 720, 1080", 400);

        var format = await compressor.DetectFormatAsync(file.Content, ct);

        var originalKey = StorageKeys.OriginalVideo(userId, format.FileExtension);
        await storage.UploadAsync(originalKey, file.Content, format.ContentType, ct);

        try
        {
            // Committed together with the ProcessVideo command (transactional outbox), as for images.
            return await repository.CreateProcessedVideo(new ProcessedVideoData
            {
                OriginalStorageKey = originalKey,
                OriginalFileName = FileNames.Sanitize(file.FileName, "video" + format.FileExtension),
                OriginalContentType = format.ContentType,
                OriginalSize = file.Size,
                Preset = parsedPreset.ToName(),
                MaxResolution = maxResolution,
                UserId = userId
            }, QueueProcessing, ct);
        }
        catch
        {
            await storage.TryDeleteAsync(originalKey, logger);
            throw;
        }
    }

    public Task<List<ProcessedVideo>> GetHistoryAsync(uint userId, CancellationToken ct = default) =>
        repository.GetProcessedVideosByUserId(userId, ct);

    public Task<ProcessedVideo> GetAsync(uint id, uint userId, CancellationToken ct = default) =>
        repository.GetProcessedVideo(id, userId, ct);

    public async Task<StoredFile> OpenResultAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var video = await repository.GetProcessedVideo(id, userId, ct);
        if (video.Status != ProcessingStatus.Completed || video.ResultStorageKey is null)
            throw new ApiException("Video is not ready yet", 409);

        var name = Path.GetFileNameWithoutExtension(video.OriginalFileName);
        if (string.IsNullOrWhiteSpace(name))
            name = $"video-{video.ProcessedVideoId}";
        return await Open(video.ResultStorageKey, video.ResultContentType,
            $"{name}-compressed{Path.GetExtension(video.ResultStorageKey)}", ct);
    }

    public async Task<StoredFile> OpenOriginalAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var video = await repository.GetProcessedVideo(id, userId, ct);
        return await Open(video.OriginalStorageKey, video.OriginalContentType, video.OriginalFileName, ct);
    }

    public async Task DeleteAsync(uint id, uint userId, CancellationToken ct = default)
    {
        var video = await repository.DeleteProcessedVideo(id, userId, ct);
        // The row is already gone; files are removed best effort.
        await storage.TryDeleteAsync(video.ResultStorageKey, logger);
        await storage.TryDeleteAsync(video.OriginalStorageKey, logger);
    }

    /// <summary>The request-scoped provider is the bus outbox: this only adds a row to the request's DbContext.</summary>
    private async Task QueueProcessing(ProcessedVideo video, CancellationToken ct)
    {
        var endpoint = await sendEndpointProvider.GetSendEndpoint(QueueNames.ProcessVideoAddress);
        await endpoint.Send(new ProcessVideo(video.ProcessedVideoId), ct);
    }

    private async Task<StoredFile> Open(string key, string contentType, string fileName, CancellationToken ct)
    {
        var stored = await storage.OpenSeekableAsync(key, ct) ?? throw new ApiException("Video file not found", 404);
        return new StoredFile(stored.Content, contentType, fileName);
    }
}
