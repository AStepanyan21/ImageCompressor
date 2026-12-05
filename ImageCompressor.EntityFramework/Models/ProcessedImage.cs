using System.ComponentModel.DataAnnotations;

namespace ImageCompressor.EntityFramework.Models;

/// <summary>One compression or conversion: the uploaded original ("before") and its result ("after").</summary>
public class ProcessedImage
{
    [Key] public uint ProcessedImageId { set; get; }

    public ImageOperation Operation { get; set; }

    /// <summary>Object key of the result in S3; <c>null</c> until processing completes.</summary>
    public string? ResultStorageKey { get; set; }

    /// <summary>Object key of the uploaded original in S3; <c>null</c> for images uploaded before originals were kept.</summary>
    public string? OriginalStorageKey { get; set; }

    public string OriginalFileName { get; set; } = string.Empty;
    public string? OriginalContentType { get; set; }

    /// <summary>MIME type of the result; empty until processing completes.</summary>
    public string ResultContentType { get; set; } = string.Empty;

    public long OriginalSize { get; set; }
    public long ResultSize { get; set; }

    /// <summary>Encoder quality 1-100; <c>null</c> for conversions to lossless formats.</summary>
    public int? Quality { get; set; }

    /// <summary>Output format of a conversion (e.g. "webp"); <c>null</c> for compression (source format is kept).</summary>
    public string? TargetFormat { get; set; }

    public ImageProcessingStatus Status { get; set; }

    /// <summary>User-facing reason when <see cref="Status"/> is <see cref="ImageProcessingStatus.Failed"/>.</summary>
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }

    public uint UserId { get; set; }
    public User User { set; get; } = null!;
}

public enum ImageOperation
{
    Compress,
    Convert
}

public enum ImageProcessingStatus
{
    Pending,
    Processing,
    Completed,
    Failed
}
