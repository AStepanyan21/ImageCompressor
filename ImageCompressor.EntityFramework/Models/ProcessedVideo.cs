using System.ComponentModel.DataAnnotations;

namespace ImageCompressor.EntityFramework.Models;

/// <summary>One video compression: the uploaded original and its result.</summary>
public class ProcessedVideo
{
    [Key] public uint ProcessedVideoId { set; get; }

    public string OriginalStorageKey { get; set; } = string.Empty;

    /// <summary>Object key of the result in S3; <c>null</c> until processing completes.</summary>
    public string? ResultStorageKey { get; set; }

    public string OriginalFileName { get; set; } = string.Empty;
    public string OriginalContentType { get; set; } = string.Empty;

    /// <summary>MIME type of the result; empty until processing completes.</summary>
    public string ResultContentType { get; set; } = string.Empty;

    public long OriginalSize { get; set; }
    public long ResultSize { get; set; }

    /// <summary>API name of the quality preset, e.g. "balanced".</summary>
    [MaxLength(16)] public string Preset { get; set; } = string.Empty;

    /// <summary>Limit of the shorter side in pixels (720, 1080); <c>null</c> keeps the resolution.</summary>
    public int? MaxResolution { get; set; }

    public ImageProcessingStatus Status { get; set; }

    /// <summary>Percent; <c>null</c> while the video still waits for its turn.</summary>
    public int? Progress { get; set; }

    /// <summary>User-facing reason when <see cref="Status"/> is <see cref="ImageProcessingStatus.Failed"/>.</summary>
    public string? ErrorMessage { get; set; }

    // Known only after processing.
    public double? DurationSeconds { get; set; }
    public int? OriginalWidth { get; set; }
    public int? OriginalHeight { get; set; }
    public int? ResultWidth { get; set; }
    public int? ResultHeight { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }

    public uint UserId { get; set; }
    public User User { set; get; } = null!;
}
