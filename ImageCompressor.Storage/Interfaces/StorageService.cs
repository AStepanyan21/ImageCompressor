namespace ImageCompressor.Storage.Interfaces;

public interface IStorageService
{
    /// <summary>
    /// Streams <paramref name="content"/> to storage (multipart for large objects), so files of several GB
    /// never have to fit in memory. The stream is read from its current position and is not disposed.
    /// </summary>
    Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default);

    /// <summary>Returns the stored object or <c>null</c> when it does not exist.</summary>
    Task<StoredObject?> DownloadAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Like <see cref="DownloadAsync"/>, but the content is seekable and only the part that is read is downloaded.
    /// </summary>
    Task<StoredObject?> OpenSeekableAsync(string key, CancellationToken ct = default);

    /// <summary>Deletes the object. Deleting a missing object is not an error.</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);
}

/// <param name="Content">Object content. The caller owns and must dispose the stream.</param>
public sealed record StoredObject(Stream Content, string ContentType, long ContentLength);
