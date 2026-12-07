namespace ImageCompressor.Messaging.Contracts;

/// <summary>Internal step of the worker: the image cannot be processed (bad input), mark it "Failed".</summary>
public record ImageProcessingFailed(uint ImageId, string ErrorMessage);
