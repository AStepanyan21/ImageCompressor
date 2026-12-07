namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Command from the API: compress or convert the uploaded original of image <paramref name="ImageId"/>.
/// Sent through the API's transactional outbox together with the new record.
/// </summary>
/// <remarks>Everything else (operation, keys, quality, format) is read from the database, so the message stays tiny.</remarks>
public record ProcessImage(uint ImageId);
