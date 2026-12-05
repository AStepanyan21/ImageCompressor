using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Models.Response;

namespace ImageCompressor.Mapping;

public static class ImageResponseMapper
{
    public static ProcessedImageResponseData ToResponse(this ProcessedImage image)
    {
        var baseUrl = $"/api/image/{image.ProcessedImageId}";
        var isReady = image.Status == ImageProcessingStatus.Completed && image.ResultStorageKey is not null;
        var hasOriginal = image.OriginalStorageKey is not null;

        return new ProcessedImageResponseData
        {
            Id = image.ProcessedImageId,
            Operation = image.Operation.ToString(),
            OriginalFileName = image.OriginalFileName,
            Status = image.Status.ToString(),
            ErrorMessage = image.Status == ImageProcessingStatus.Failed ? image.ErrorMessage : null,
            ResultContentType = image.ResultContentType,
            OriginalContentType = image.OriginalContentType,
            OriginalSize = image.OriginalSize,
            ResultSize = image.ResultSize,
            Quality = image.Quality,
            TargetFormat = image.TargetFormat,
            CreatedAt = DateTime.SpecifyKind(image.CreatedAt, DateTimeKind.Utc),
            ProcessedAt = image.ProcessedAt is { } processedAt ? DateTime.SpecifyKind(processedAt, DateTimeKind.Utc) : null,
            Url = isReady ? $"{baseUrl}/content" : null,
            DownloadUrl = isReady ? $"{baseUrl}/content?download=true" : null,
            OriginalUrl = hasOriginal ? $"{baseUrl}/original" : null,
            OriginalDownloadUrl = hasOriginal ? $"{baseUrl}/original?download=true" : null
        };
    }
}
