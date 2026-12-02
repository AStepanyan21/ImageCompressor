namespace ImageCompressor.Messaging.Contracts;

/// <summary>
/// Published by the worker whenever processing of an image changes state
/// ("Processing", "Completed" or "Failed"). The API forwards it to the owner via SignalR.
/// </summary>
public record ImageStatusChanged(uint ImageId, uint UserId, string Status);
