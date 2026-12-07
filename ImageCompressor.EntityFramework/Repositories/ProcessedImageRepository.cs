using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.EntityFramework.Repositories;

public interface IProcessedImageRepository
{
    /// <summary>
    /// Creates a record in <see cref="ImageProcessingStatus.Pending"/> state and calls <paramref name="enqueue"/>
    /// with it (its id is already assigned) in the same transaction. Whatever <paramref name="enqueue"/> adds to the
    /// context, e.g. a command sent through the outbox, is committed together with the record or not at all.
    /// </summary>
    Task<ProcessedImage> CreateProcessedImage(
        ProcessedImageData data,
        Func<ProcessedImage, CancellationToken, Task> enqueue,
        CancellationToken ct = default);

    /// <summary>Returns the image only if it belongs to <paramref name="userId"/>, otherwise throws 404.</summary>
    Task<ProcessedImage> GetProcessedImage(uint id, uint userId, CancellationToken ct = default);

    /// <summary>Returns the image regardless of owner, or <c>null</c> (for background processing).</summary>
    Task<ProcessedImage?> FindProcessedImage(uint id, CancellationToken ct = default);

    /// <summary>Newest first; <paramref name="operation"/> = <c>null</c> returns all operations.</summary>
    Task<List<ProcessedImage>> GetProcessedImagesByUserId(
        uint userId, ImageOperation? operation = null, CancellationToken ct = default);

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
    Task<ProcessedImage> DeleteProcessedImage(uint id, uint userId, CancellationToken ct = default);
}

internal class ProcessedImageRepository(ApplicationContext context) : IProcessedImageRepository
{
    private const int MaxErrorMessageLength = 1000;

    public async Task<ProcessedImage> CreateProcessedImage(
        ProcessedImageData data,
        Func<ProcessedImage, CancellationToken, Task> enqueue,
        CancellationToken ct = default)
    {
        var image = new ProcessedImage
        {
            Operation = data.Operation,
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

        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        context.ProcessedImages.Add(image);
        await context.SaveChangesAsync(ct); // assigns ProcessedImageId
        await enqueue(image, ct);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return image;
    }

    public async Task<ProcessedImage> GetProcessedImage(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await context.ProcessedImages
            .AsNoTracking()
            .FirstOrDefaultAsync(image => image.ProcessedImageId == id && image.UserId == userId, ct);

        return image ?? throw new BaseExceptions("Image not found", 404);
    }

    public Task<ProcessedImage?> FindProcessedImage(uint id, CancellationToken ct = default)
    {
        return context.ProcessedImages
            .AsNoTracking()
            .FirstOrDefaultAsync(image => image.ProcessedImageId == id, ct);
    }

    public Task<List<ProcessedImage>> GetProcessedImagesByUserId(
        uint userId, ImageOperation? operation = null, CancellationToken ct = default)
    {
        return context.ProcessedImages
            .AsNoTracking()
            .Where(image => image.UserId == userId && (operation == null || image.Operation == operation))
            .OrderByDescending(image => image.ProcessedImageId)
            .ToListAsync(ct);
    }

    public async Task<bool> TryStartProcessing(uint id, CancellationToken ct = default)
    {
        var updated = await context.ProcessedImages
            .Where(image => image.ProcessedImageId == id
                            && (image.Status == ImageProcessingStatus.Pending
                                || image.Status == ImageProcessingStatus.Processing))
            .ExecuteUpdateAsync(s => s.SetProperty(image => image.Status, ImageProcessingStatus.Processing), ct);
        return updated > 0;
    }

    public async Task<bool> MarkCompleted(uint id, CompletedImageData data, CancellationToken ct = default)
    {
        var updated = await context.ProcessedImages
            .Where(image => image.ProcessedImageId == id && image.Status == ImageProcessingStatus.Processing)
            .ExecuteUpdateAsync(s => s
                .SetProperty(image => image.Status, ImageProcessingStatus.Completed)
                .SetProperty(image => image.ResultStorageKey, data.ResultStorageKey)
                .SetProperty(image => image.ResultContentType, data.ResultContentType)
                .SetProperty(image => image.ResultSize, data.ResultSize)
                .SetProperty(image => image.ErrorMessage, (string?)null)
                .SetProperty(image => image.ProcessedAt, DateTime.UtcNow), ct);
        return updated > 0;
    }

    public async Task<bool> MarkFailed(uint id, string errorMessage, CancellationToken ct = default)
    {
        var message = errorMessage.Length > MaxErrorMessageLength ? errorMessage[..MaxErrorMessageLength] : errorMessage;
        var updated = await context.ProcessedImages
            .Where(image => image.ProcessedImageId == id
                            && (image.Status == ImageProcessingStatus.Pending
                                || image.Status == ImageProcessingStatus.Processing))
            .ExecuteUpdateAsync(s => s
                .SetProperty(image => image.Status, ImageProcessingStatus.Failed)
                .SetProperty(image => image.ErrorMessage, message)
                .SetProperty(image => image.ProcessedAt, DateTime.UtcNow), ct);
        return updated > 0;
    }

    public async Task<ProcessedImage> DeleteProcessedImage(uint id, uint userId, CancellationToken ct = default)
    {
        var image = await context.ProcessedImages
            .FirstOrDefaultAsync(image => image.ProcessedImageId == id && image.UserId == userId, ct)
            ?? throw new BaseExceptions("Image not found", 404);

        context.ProcessedImages.Remove(image);
        await context.SaveChangesAsync(ct);
        return image;
    }
}
