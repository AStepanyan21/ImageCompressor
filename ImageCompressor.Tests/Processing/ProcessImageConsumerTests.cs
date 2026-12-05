using ImageCompressor.Core.Services;
using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Processing.Options;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageCompressor.Tests.Processing;

public class ProcessImageConsumerTests
{
    private const uint ImageId = 42;
    private const uint UserId = 7;
    private const string OriginalKey = "originals/7/abc.png";

    private readonly Mock<IProcessedImageRepository> _repository = new();
    private readonly Mock<IStorageService> _storage = new();
    private readonly Mock<ConsumeContext<ProcessImage>> _context = new();
    private readonly List<ImageStatusChanged> _published = [];
    private readonly List<(string Key, byte[] Data, string ContentType)> _uploaded = [];

    public ProcessImageConsumerTests()
    {
        _context.SetupGet(c => c.Message).Returns(new ProcessImage(ImageId));
        _context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        _context
            .Setup(c => c.Publish(It.IsAny<ImageStatusChanged>(), It.IsAny<CancellationToken>()))
            .Callback<ImageStatusChanged, CancellationToken>((message, _) => _published.Add(message))
            .Returns(Task.CompletedTask);

        _storage
            .Setup(s => s.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, Stream, string, CancellationToken>((key, stream, contentType, _) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                _uploaded.Add((key, copy.ToArray(), contentType));
            })
            .Returns(Task.CompletedTask);

        _repository.Setup(r => r.TryStartProcessing(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository.Setup(r => r.MarkCompleted(ImageId, It.IsAny<CompletedImageData>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repository.Setup(r => r.MarkFailed(ImageId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    private ProcessImageConsumer CreateConsumer() => new(
        _repository.Object,
        _storage.Object,
        new ImageCompressionService(),
        Microsoft.Extensions.Options.Options.Create(new WorkerOptions()),
        NullLogger<ProcessImageConsumer>.Instance);

    private void SetupImage(
        ImageOperation operation = ImageOperation.Compress,
        string? targetFormat = null,
        int? quality = 50,
        string? originalKey = OriginalKey)
    {
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync(new ProcessedImage
        {
            ProcessedImageId = ImageId,
            UserId = UserId,
            OriginalStorageKey = originalKey,
            Operation = operation,
            OriginalFileName = "cat.png",
            Quality = quality,
            TargetFormat = targetFormat,
            Status = ImageProcessingStatus.Pending
        });
    }

    private void SetupOriginal(byte[] data)
    {
        _storage
            .Setup(s => s.DownloadAsync(OriginalKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new StoredObject(new MemoryStream(data), "image/png", data.Length));
    }

    private static byte[] NoisyPng()
    {
        var random = new Random(1);
        using var image = new Image<Rgba32>(48, 48);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
                foreach (ref var pixel in rows.GetRowSpan(y))
                    pixel = new Rgba32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
        });
        using var ms = new MemoryStream();
        image.Save(ms, new PngEncoder());
        return ms.ToArray();
    }

    private string[] PublishedStatuses() => _published.Select(p => p.Status).ToArray();

    [Fact]
    public async Task Consume_CompressesUploadsAndCompletes()
    {
        SetupImage();
        SetupOriginal(NoisyPng());

        await CreateConsumer().Consume(_context.Object);

        var upload = Assert.Single(_uploaded);
        Assert.StartsWith($"compressed/{UserId}/", upload.Key);
        Assert.EndsWith(".png", upload.Key);
        Assert.Equal("image/png", upload.ContentType);
        _repository.Verify(r => r.MarkCompleted(ImageId, It.Is<CompletedImageData>(d =>
            d.ResultStorageKey == upload.Key && d.ResultContentType == "image/png" && d.ResultSize == upload.Data.Length),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["Processing", "Completed"], PublishedStatuses());
        Assert.All(_published, p => Assert.Equal(UserId, p.UserId));
    }

    [Fact]
    public async Task Consume_ConvertsToTargetFormat()
    {
        SetupImage(ImageOperation.Convert, targetFormat: "webp", quality: 90);
        SetupOriginal(NoisyPng());

        await CreateConsumer().Consume(_context.Object);

        var upload = Assert.Single(_uploaded);
        Assert.StartsWith($"converted/{UserId}/", upload.Key);
        Assert.EndsWith(".webp", upload.Key);
        Assert.Equal("image/webp", upload.ContentType);
    }

    [Fact]
    public async Task Consume_InvalidImage_MarksFailedWithoutRetry()
    {
        SetupImage();
        SetupOriginal([1, 2, 3, 4]);

        await CreateConsumer().Consume(_context.Object);

        _repository.Verify(r => r.MarkFailed(ImageId, "File is not a supported image", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(_uploaded);
        Assert.Equal(["Processing", "Failed"], PublishedStatuses());
    }

    [Fact]
    public async Task Consume_MissingOriginal_MarksFailed()
    {
        SetupImage();
        _storage.Setup(s => s.DownloadAsync(OriginalKey, It.IsAny<CancellationToken>())).ReturnsAsync((StoredObject?)null);

        await CreateConsumer().Consume(_context.Object);

        _repository.Verify(r => r.MarkFailed(ImageId, "Original file is missing", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_DeletedImage_DoesNothing()
    {
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync((ProcessedImage?)null);

        await CreateConsumer().Consume(_context.Object);

        _repository.Verify(r => r.TryStartProcessing(It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_published);
    }

    [Fact]
    public async Task Consume_AlreadyFinished_SkipsRedeliveredMessage()
    {
        SetupImage();
        _repository.Setup(r => r.TryStartProcessing(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await CreateConsumer().Consume(_context.Object);

        _storage.Verify(s => s.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_published);
    }

    [Fact]
    public async Task Consume_DeletedDuringProcessing_RemovesUploadedResult()
    {
        SetupImage();
        SetupOriginal(NoisyPng());
        _repository.Setup(r => r.MarkCompleted(ImageId, It.IsAny<CompletedImageData>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await CreateConsumer().Consume(_context.Object);

        var upload = Assert.Single(_uploaded);
        _storage.Verify(s => s.DeleteAsync(upload.Key, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["Processing"], PublishedStatuses());
    }

    [Fact]
    public async Task Consume_StorageError_IsRethrownForRetry()
    {
        SetupImage();
        _storage.Setup(s => s.DownloadAsync(OriginalKey, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("S3 down"));

        await Assert.ThrowsAsync<IOException>(() => CreateConsumer().Consume(_context.Object));
        _repository.Verify(r => r.MarkFailed(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
