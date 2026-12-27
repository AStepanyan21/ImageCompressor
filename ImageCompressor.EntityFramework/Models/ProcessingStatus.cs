namespace ImageCompressor.EntityFramework.Models;

/// <summary>State of an image or a video in the processing pipeline. Stored as a string.</summary>
public enum ProcessingStatus
{
    Pending,
    Processing,
    Completed,
    Failed
}
