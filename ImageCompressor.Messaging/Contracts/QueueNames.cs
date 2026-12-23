namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Queues of the processing pipeline. Commands are sent to queues (not published), so a queue is created by its
/// first sender and no message is lost while no worker has started yet.
/// </summary>
/// <remarks>
/// <see cref="ProcessImage"/> → <c>process-image</c> (marks the image "Processing")
/// → <see cref="RunImageProcessing"/> → <c>run-image-processing</c> (the heavy work, no database transaction)
/// → <see cref="ImageProcessed"/> / <see cref="ImageProcessingFailed"/> → <c>finish-image-processing</c>
/// (marks the image "Completed" or "Failed"). The first and the last step change the status and publish
/// <see cref="ImageStatusChanged"/> in one transaction (consumer outbox).
/// </remarks>
public static class QueueNames
{
    public const string ProcessImage = "process-image";
    public const string RunImageProcessing = "run-image-processing";
    public const string FinishImageProcessing = "finish-image-processing";

    // Same three steps for videos.
    public const string ProcessVideo = "process-video";
    public const string RunVideoProcessing = "run-video-processing";
    public const string FinishVideoProcessing = "finish-video-processing";

    public static Uri ProcessImageAddress { get; } = new($"queue:{ProcessImage}");
    public static Uri RunImageProcessingAddress { get; } = new($"queue:{RunImageProcessing}");
    public static Uri FinishImageProcessingAddress { get; } = new($"queue:{FinishImageProcessing}");
    public static Uri ProcessVideoAddress { get; } = new($"queue:{ProcessVideo}");
    public static Uri RunVideoProcessingAddress { get; } = new($"queue:{RunVideoProcessing}");
    public static Uri FinishVideoProcessingAddress { get; } = new($"queue:{FinishVideoProcessing}");
}
