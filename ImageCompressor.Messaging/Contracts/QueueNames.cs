namespace ImageCompressor.Messaging.Contracts;

public static class QueueNames
{
    /// <summary>
    /// Queue of <see cref="CompressImage"/> commands. Commands are sent to the queue (not published), so the queue
    /// is created by the sender and no upload is lost while no worker has started yet.
    /// </summary>
    public const string CompressImage = "compress-image";

    public static Uri CompressImageAddress { get; } = new($"queue:{CompressImage}");
}
