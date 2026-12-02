using System.ComponentModel.DataAnnotations;

namespace ImageCompressor.EntityFramework.Models;

public class CompressedImage
{
    [Key] public uint CompressedImageId { set; get; }

    /// <summary>Object key of the compressed image in S3; <c>null</c> until processing completes.</summary>
    public string? StorageKey { get; set; }

    /// <summary>Object key of the uploaded original in S3; <c>null</c> for images uploaded before originals were kept.</summary>
    public string? OriginalStorageKey { get; set; }

    public string OriginalFileName { get; set; } = string.Empty;
    public string? OriginalContentType { get; set; }

    /// <summary>MIME type of the compressed image; empty until processing completes.</summary>
    public string ContentType { get; set; } = string.Empty;

    public long OriginalSize { get; set; }
    public long CompressedSize { get; set; }
    public int Quality { get; set; }

    /// <summary>Requested output format (e.g. "webp"); <c>null</c> keeps the source format.</summary>
    public string? TargetFormat { get; set; }

    public ImageProcessingStatus Status { get; set; }

    /// <summary>User-facing reason when <see cref="Status"/> is <see cref="ImageProcessingStatus.Failed"/>.</summary>
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }

    public uint UserId { get; set; }
    public User User { set; get; } = null!;
}

public enum ImageProcessingStatus
{
    Pending,
    Processing,
    Completed,
    Failed
}
