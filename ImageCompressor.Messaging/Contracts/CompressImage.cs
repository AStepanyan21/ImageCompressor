namespace ImageCompressor.Messaging.Contracts;

/// <summary>Command for the worker: compress the uploaded original of image <paramref name="ImageId"/>.</summary>
/// <remarks>Everything else (keys, quality, format) is read from the database, so the message stays tiny.</remarks>
public record CompressImage(uint ImageId);
