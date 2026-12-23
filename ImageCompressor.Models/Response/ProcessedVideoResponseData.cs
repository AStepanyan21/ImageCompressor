namespace ImageCompressor.Models.Response;

public record ProcessedVideoResponseData
{
    public required uint Id { init; get; }
    public required string OriginalFileName { init; get; }

    /// <summary>"Pending", "Processing", "Completed" or "Failed".</summary>
    public required string Status { init; get; }

    /// <summary>Percent; <c>null</c> while the video waits for its turn, also in "Processing".</summary>
    public int? Progress { init; get; }

    /// <summary>Why processing failed; only set for "Failed".</summary>
    public string? ErrorMessage { init; get; }

    public required string OriginalContentType { init; get; }

    /// <summary>MIME type of the result; empty until completed.</summary>
    public required string ResultContentType { init; get; }

    public required long OriginalSize { init; get; }
    public required long ResultSize { init; get; }

    /// <summary>"high", "balanced" or "small".</summary>
    public required string Preset { init; get; }

    /// <summary>Requested limit of the shorter side (720, 1080); <c>null</c> when the resolution is kept.</summary>
    public int? MaxResolution { init; get; }

    /// <summary>Known after processing, if the file stores it.</summary>
    public double? DurationSeconds { init; get; }

    public int? OriginalWidth { init; get; }
    public int? OriginalHeight { init; get; }
    public int? ResultWidth { init; get; }
    public int? ResultHeight { init; get; }

    public required DateTime CreatedAt { init; get; }
    public DateTime? ProcessedAt { init; get; }

    /// <summary>Relative URL to play the result (supports range requests); <c>null</c> until completed.</summary>
    public string? Url { init; get; }

    /// <summary>Relative URL to download the result; <c>null</c> until completed.</summary>
    public string? DownloadUrl { init; get; }

    /// <summary>Relative URL to download the original.</summary>
    public required string OriginalDownloadUrl { init; get; }
}
