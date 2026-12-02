using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.EntityFramework.Repositories;

public interface ICompressedImageRepository
{
    /// <summary>Creates a record in <see cref="ImageProcessingStatus.Pending"/> state.</summary>
    Task<CompressedImage> CreateCompressedImage(CompressedImageData data, CancellationToken ct = default);

    /// <summary>Returns the image only if it belongs to <paramref name="userId"/>, otherwise throws 404.</summary>
    Task<CompressedImage> GetCompressedImage(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Returns the image regardless of owner, or <c>null</c> (for background processing).</summary>
    Task<CompressedImage?> FindCompressedImage(uint id, CancellationToken ct = default);

    Task<List<CompressedImage>> GetCompressedImagesByUserId(uint userId, CancellationToken ct = default);

    /// <summary>
    /// Moves a pending (or interrupted processing) image to <see cref="ImageProcessingStatus.Processing"/>.
    /// Returns <c>false</c> if it is already finished or deleted, so a redelivered message is not processed twice.
    /// </summary>
    Task<bool> TryStartProcessing(uint id, CancellationToken ct = default);

    /// <summary>Returns <c>false</c> if the image was deleted or finished meanwhile.</summary>
    Task<bool> MarkCompleted(uint id, CompletedImageData data, CancellationToken ct = default);

    /// <summary>Returns <c>false</c> if the image was deleted or already completed.</summary>
    Task<bool> MarkFailed(uint id, string errorMessage, CancellationToken ct = default);

    /// <summary>Deletes the image of <paramref name="userId"/> and returns it (for storage cleanup); 404 otherwise.</summary>
    Task<CompressedImage> DeleteCompressedImage(uint id, uint userId, CancellationToken ct = default);
}

internal class CompressedImageRepository(ApplicationContext context) : ICompressedImageRepository
{
    private const int MaxErrorMessageLength = 1000;

    public async Task<CompressedImage> CreateCompressedImage(CompressedImageData data, CancellationToken ct = default)
    {
        var image = new CompressedImage
        {
            OriginalStorageKey = data.OriginalStorageKey,
            OriginalFileName = data.OriginalFileName,
            OriginalContentType = data.OriginalContentType,
            OriginalSize = data.OriginalSize,
            Quality = data.Quality,
            TargetFormat = data.TargetFormat,
            Status = ImageProcessingStatus.Pending,
            CreatedAt = DateTime.UtcNow,
            UserId = data.UserId
        };
        context.CompressedImages.Add(image);
        await context.SaveChangesAsync(ct);
        return image;
    }

    public async Task<CompressedImage> GetCompressedImage(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await context.CompressedImages
            .AsNoTracking()
            .FirstOrDefaultAsync(image => image.CompressedImageId == id && image.UserId == userId, ct);

        return image ?? throw new BaseExceptions("Image not found", 404);
    }

    public Task<CompressedImage?> FindCompressedImage(uint id, CancellationToken ct = default)
    {
        return context.CompressedImages
            .AsNoTracking()
            .FirstOrDefaultAsync(image => image.CompressedImageId == id, ct);
    }

    public Task<List<CompressedImage>> GetCompressedImagesByUserId(uint userId, CancellationToken ct = default)
    {
        return context.CompressedImages
            .AsNoTracking()
            .Where(image => image.UserId == userId)
            .OrderByDescending(image => image.CompressedImageId)
            .ToListAsync(ct);
    }

    public async Task<bool> TryStartProcessing(uint id, CancellationToken ct = default)
    {
        var updated = await context.CompressedImages
            .Where(image => image.CompressedImageId == id
                            && (image.Status == ImageProcessingStatus.Pending
                                || image.Status == ImageProcessingStatus.Processing))
            .ExecuteUpdateAsync(s => s.SetProperty(image => image.Status, ImageProcessingStatus.Processing), ct);
        return updated > 0;
    }

    public async Task<bool> MarkCompleted(uint id, CompletedImageData data, CancellationToken ct = default)
    {
        var updated = await context.CompressedImages
            .Where(image => image.CompressedImageId == id && image.Status == ImageProcessingStatus.Processing)
            .ExecuteUpdateAsync(s => s
                .SetProperty(image => image.Status, ImageProcessingStatus.Completed)
                .SetProperty(image => image.StorageKey, data.StorageKey)
                .SetProperty(image => image.ContentType, data.ContentType)
                .SetProperty(image => image.CompressedSize, data.CompressedSize)
                .SetProperty(image => image.ErrorMessage, (string?)null)
                .SetProperty(image => image.ProcessedAt, DateTime.UtcNow), ct);
        return updated > 0;
    }

    public async Task<bool> MarkFailed(uint id, string errorMessage, CancellationToken ct = default)
    {
        var message = errorMessage.Length > MaxErrorMessageLength ? errorMessage[..MaxErrorMessageLength] : errorMessage;
        var updated = await context.CompressedImages
            .Where(image => image.CompressedImageId == id
                            && (image.Status == ImageProcessingStatus.Pending
                                || image.Status == ImageProcessingStatus.Processing))
            .ExecuteUpdateAsync(s => s
                .SetProperty(image => image.Status, ImageProcessingStatus.Failed)
                .SetProperty(image => image.ErrorMessage, message)
                .SetProperty(image => image.ProcessedAt, DateTime.UtcNow), ct);
        return updated > 0;
    }

    public async Task<CompressedImage> DeleteCompressedImage(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await context.CompressedImages
            .FirstOrDefaultAsync(image => image.CompressedImageId == id && image.UserId == userId, ct)
            ?? throw new BaseExceptions("Image not found", 404);

        context.CompressedImages.Remove(image);
        await context.SaveChangesAsync(ct);
        return image;
    }
}
