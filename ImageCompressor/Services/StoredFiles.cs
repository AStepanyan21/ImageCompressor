using ImageCompressor.Storage.Interfaces;

namespace ImageCompressor.Services;

/// <param name="Content">Seekable content; the caller owns and disposes it.</param>
/// <param name="FileName">Name given by the client, not trusted.</param>
public sealed record UploadedFile(Stream Content, string FileName, long Size);

/// <summary>A stored file ready to be sent to its owner.</summary>
/// <param name="Content">The caller must dispose it (<c>File(...)</c> results do).</param>
/// <param name="FileName">Suggested name for a download.</param>
public sealed record StoredFile(Stream Content, string ContentType, string FileName);

internal static class StorageCleanup
{
    /// <summary>
    /// Best-effort delete of a file nothing references any more: a failure is only logged. Not cancelled together with
    /// the request, otherwise the file would stay behind.
    /// </summary>
    public static async Task TryDeleteAsync(this IStorageService storage, string? key, ILogger logger)
    {
        if (key is null)
            return;

        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete object {StorageKey}", key);
        }
    }
}
