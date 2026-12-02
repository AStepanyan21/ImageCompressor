using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Models.Response;

namespace ImageCompressor.Mapping;

public static class ImageResponseMapper
{
    public static CompressedImageResponseData ToResponse(this CompressedImage image)
    {
        var baseUrl = $"/api/image/{image.CompressedImageId}";
        var isReady = image.Status == ImageProcessingStatus.Completed && image.StorageKey is not null;
        var hasOriginal = image.OriginalStorageKey is not null;

        return new CompressedImageResponseData
        {
            Id = image.CompressedImageId,
            OriginalFileName = image.OriginalFileName,
            Status = image.Status.ToString(),
            ErrorMessage = image.Status == ImageProcessingStatus.Failed ? image.ErrorMessage : null,
            ContentType = image.ContentType,
            OriginalContentType = image.OriginalContentType,
            OriginalSize = image.OriginalSize,
            CompressedSize = image.CompressedSize,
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
