namespace ImageCompressor.EntityFramework.Data;

/// <summary>A new upload waiting for processing.</summary>
public class ProcessedVideoData
{
    public string OriginalStorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string OriginalContentType { get; set; } = string.Empty;
    public long OriginalSize { get; set; }
    public string Preset { get; set; } = string.Empty;
    public int? MaxResolution { get; set; }
    public uint UserId { get; set; }
}

/// <summary>Result of successful processing.</summary>
public class CompletedVideoData
{
    public string ResultStorageKey { get; set; } = string.Empty;
    public string ResultContentType { get; set; } = string.Empty;
    public long ResultSize { get; set; }
    public double? DurationSeconds { get; set; }
    public int OriginalWidth { get; set; }
    public int OriginalHeight { get; set; }
    public int ResultWidth { get; set; }
    public int ResultHeight { get; set; }
}
