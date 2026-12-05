namespace ImageCompressor.Messaging.Contracts;

public static class QueueNames
{
    /// <summary>
    /// Queue of <see cref="ProcessImage"/> commands. Commands are sent to the queue (not published), so the queue
    /// is created by the sender and no upload is lost while no worker has started yet.
    /// </summary>
    public const string ProcessImage = "process-image";

    public static Uri ProcessImageAddress { get; } = new($"queue:{ProcessImage}");
}
