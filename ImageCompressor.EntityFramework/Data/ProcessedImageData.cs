using ImageCompressor.EntityFramework.Models;

namespace ImageCompressor.EntityFramework.Data;

/// <summary>A new upload waiting for processing.</summary>
public class ProcessedImageData
{
    public ImageOperation Operation { get; set; }
    public string OriginalStorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string OriginalContentType { get; set; } = string.Empty;
    public long OriginalSize { get; set; }
    public int? Quality { get; set; }
    public string? TargetFormat { get; set; }
    public uint UserId { get; set; }
}

/// <summary>Result of successful processing.</summary>
public class CompletedImageData
{
    public string ResultStorageKey { get; set; } = string.Empty;
    public string ResultContentType { get; set; } = string.Empty;
    public long ResultSize { get; set; }
}
