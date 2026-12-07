namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Published by the worker whenever processing of an image changes state
/// ("Processing", "Completed" or "Failed"), in the same transaction as the change (consumer outbox).
/// The API forwards it to the owner via SignalR.
/// </summary>
public record ImageStatusChanged(uint ImageId, uint UserId, string Status);
