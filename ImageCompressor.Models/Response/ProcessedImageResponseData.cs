namespace ImageCompressor.Models.Response;

public record ProcessedImageResponseData
{
    public required uint Id { init; get; }

    /// <summary>"Compress" or "Convert".</summary>
    public required string Operation { init; get; }

    public required string OriginalFileName { init; get; }

    /// <summary>"Pending", "Processing", "Completed" or "Failed".</summary>
    public required string Status { init; get; }

    /// <summary>Why processing failed; only set for "Failed".</summary>
    public string? ErrorMessage { init; get; }

    /// <summary>MIME type of the result; empty until completed.</summary>
    public required string ResultContentType { init; get; }

    public string? OriginalContentType { init; get; }
    public required long OriginalSize { init; get; }
    public required long ResultSize { init; get; }

    /// <summary>Encoder quality; <c>null</c> for conversions to lossless formats.</summary>
    public int? Quality { init; get; }

    /// <summary>Output format of a conversion, e.g. "webp"; <c>null</c> for compression.</summary>
    public string? TargetFormat { init; get; }

    public required DateTime CreatedAt { init; get; }
    public DateTime? ProcessedAt { init; get; }

    /// <summary>Relative URL to view the result inline; <c>null</c> until completed.</summary>
    public string? Url { init; get; }

    /// <summary>Relative URL to download the result; <c>null</c> until completed.</summary>
    public string? DownloadUrl { init; get; }

    /// <summary>Relative URL to view the original; <c>null</c> for old images uploaded before originals were kept.</summary>
    public string? OriginalUrl { init; get; }

    /// <summary>Relative URL to download the original; <c>null</c> when <see cref="OriginalUrl"/> is.</summary>
    public string? OriginalDownloadUrl { init; get; }
}
