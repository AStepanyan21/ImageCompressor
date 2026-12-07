namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Internal step of the worker: the result of image <paramref name="ImageId"/> is uploaded to
/// <paramref name="ResultStorageKey"/> and the image can be marked "Completed".
/// </summary>
public record ImageProcessed(uint ImageId, string ResultStorageKey, string ResultContentType, long ResultSize);
