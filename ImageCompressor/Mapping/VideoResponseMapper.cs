using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Models.Response;

namespace ImageCompressor.Mapping;

public static class VideoResponseMapper
{
    public static ProcessedVideoResponseData ToResponse(this ProcessedVideo video)
    {
        var baseUrl = $"/api/video/{video.ProcessedVideoId}";
        var isReady = video.Status == ImageProcessingStatus.Completed && video.ResultStorageKey is not null;

        return new ProcessedVideoResponseData
        {
            Id = video.ProcessedVideoId,
            OriginalFileName = video.OriginalFileName,
            Status = video.Status.ToString(),
            Progress = video.Progress,
            ErrorMessage = video.Status == ImageProcessingStatus.Failed ? video.ErrorMessage : null,
            OriginalContentType = video.OriginalContentType,
            ResultContentType = video.ResultContentType,
            OriginalSize = video.OriginalSize,
            ResultSize = video.ResultSize,
            Preset = video.Preset,
            MaxResolution = video.MaxResolution,
            DurationSeconds = video.DurationSeconds,
            OriginalWidth = video.OriginalWidth,
            OriginalHeight = video.OriginalHeight,
            ResultWidth = video.ResultWidth,
            ResultHeight = video.ResultHeight,
            CreatedAt = DateTime.SpecifyKind(video.CreatedAt, DateTimeKind.Utc),
            ProcessedAt = video.ProcessedAt is { } processedAt ? DateTime.SpecifyKind(processedAt, DateTimeKind.Utc) : null,
            Url = isReady ? $"{baseUrl}/content" : null,
            DownloadUrl = isReady ? $"{baseUrl}/content?download=true" : null,
            OriginalDownloadUrl = $"{baseUrl}/original?download=true"
        };
    }
}
