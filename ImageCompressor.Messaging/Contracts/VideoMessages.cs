namespace ImageCompressor.Messaging.Contracts;

// The video pipeline works like the image one (see QueueNames), on its own queues:
// a video takes minutes to hours and must not hold up images.

/// <summary>Command from the API: compress the uploaded video. Sent through the outbox together with the new record.</summary>
public record ProcessVideo(uint VideoId);

/// <summary>Internal step of the worker: the video is marked "Processing", now do the heavy work.</summary>
public record RunVideoProcessing(uint VideoId);

/// <summary>Internal step of the worker: the result is uploaded and the video can be marked "Completed".</summary>
public record VideoProcessed(
    uint VideoId,
    string ResultStorageKey,
    string ResultContentType,
    long ResultSize,
    double? DurationSeconds,
    int OriginalWidth,
    int OriginalHeight,
    int ResultWidth,
    int ResultHeight);

/// <summary>Internal step of the worker: the video cannot be processed (bad input), mark it "Failed".</summary>
public record VideoProcessingFailed(uint VideoId, string ErrorMessage);

/// <summary>
/// Published when the status or the progress of a video changes. The API forwards the current state of the video
/// to its owner via SignalR.
/// </summary>
public record VideoStatusChanged(uint VideoId);
