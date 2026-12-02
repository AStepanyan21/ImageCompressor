namespace ImageCompressor.EntityFramework.DAO;

/// <summary>A new upload waiting for compression.</summary>
public class CompressedImageData
{
    public string OriginalStorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string OriginalContentType { get; set; } = string.Empty;
    public long OriginalSize { get; set; }
    public int Quality { get; set; }
    public string? TargetFormat { get; set; }
    public uint UserId { get; set; }
}

/// <summary>Result of a successful compression.</summary>
public class CompletedImageData
{
    public string StorageKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long CompressedSize { get; set; }
}
