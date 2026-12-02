namespace ImageCompressor.Models.Response;

public record CompressedImageResponseData
{
    public required uint Id { init; get; }
    public required string OriginalFileName { init; get; }

    /// <summary>"Pending", "Processing", "Completed" or "Failed".</summary>
    public required string Status { init; get; }

    /// <summary>Why processing failed; only set for "Failed".</summary>
    public string? ErrorMessage { init; get; }

    /// <summary>MIME type of the compressed image; empty until completed.</summary>
    public required string ContentType { init; get; }

    public string? OriginalContentType { init; get; }
    public required long OriginalSize { init; get; }
    public required long CompressedSize { init; get; }
    public required int Quality { init; get; }

    /// <summary>Requested output format, e.g. "webp"; <c>null</c> keeps the source format.</summary>
    public string? TargetFormat { init; get; }

    public required DateTime CreatedAt { init; get; }
    public DateTime? ProcessedAt { init; get; }

    /// <summary>Relative URL to view the compressed image inline; <c>null</c> until completed.</summary>
    public string? Url { init; get; }

    /// <summary>Relative URL to download the compressed image; <c>null</c> until completed.</summary>
    public string? DownloadUrl { init; get; }

    /// <summary>Relative URL to view the original; <c>null</c> for old images uploaded before originals were kept.</summary>
    public string? OriginalUrl { init; get; }

    /// <summary>Relative URL to download the original; <c>null</c> when <see cref="OriginalUrl"/> is.</summary>
    public string? OriginalDownloadUrl { init; get; }
}
