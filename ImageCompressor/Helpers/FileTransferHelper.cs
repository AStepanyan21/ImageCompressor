using ImageCompressor.Exceptions;
using ImageCompressor.Services;
using Microsoft.AspNetCore.Mvc;

namespace ImageCompressor.Helpers;

internal static class FileTransferHelper
{
    public const string FileTooLargeMessage = "File is too large: maximum size is 4 GB";

    /// <summary>
    /// Opens a not empty upload of at most <paramref name="maxSize"/> bytes. ASP.NET Core buffers large multipart files
    /// to disk, so the stream is seekable and not held in memory; the caller disposes it.
    /// </summary>
    public static UploadedFile OpenUpload(this IFormFile? file, long maxSize)
    {
        if (file == null || file.Length == 0)
            throw new ApiException("File is empty", 400);
        if (file.Length > maxSize)
            throw new ApiException(FileTooLargeMessage, StatusCodes.Status413PayloadTooLarge);

        return new UploadedFile(file.OpenReadStream(), file.FileName, file.Length);
    }

    /// <summary>Streams a stored file to its owner, inline or as a download.</summary>
    public static FileStreamResult StoredFile(
        this ControllerBase controller, StoredFile file, bool download, bool enableRangeProcessing = false)
    {
        // Stored objects are immutable (unique key per upload), so the browser may cache them.
        controller.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return controller.File(
            file.Content, file.ContentType, download ? file.FileName : null, enableRangeProcessing);
    }
}
