namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Internal step of the worker: the image is marked "Processing", now do the heavy work
/// (download, compress or convert, upload the result).
/// </summary>
public record RunImageProcessing(uint ImageId);
