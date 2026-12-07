using ImageCompressor.Core.Services;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Processing.Options;
using ImageCompressor.Storage.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ImageMagick;

namespace ImageCompressor.Tests.Processing;

/// <summary>The heavy step: it never changes the status itself, it reports to the finish step.</summary>
public class ProcessImageConsumerTests
{
    private const uint ImageId = 42;
    private const uint UserId = 7;
    private const string OriginalKey = "originals/7/abc.png";

    private readonly Mock<IProcessedImageRepository> _repository = new();
    private readonly Mock<IStorageService> _storage = new();
    private readonly ConsumerTestContext<RunImageProcessing> _context = new(new RunImageProcessing(ImageId));
    private readonly List<(string Key, byte[] Data, string ContentType)> _uploaded = [];

    public ProcessImageConsumerTests()
    {
        _context.CaptureSend<ImageProcessed>();
        _context.CaptureSend<ImageProcessingFailed>();
        _context.CapturePublish<ImageStatusChanged>();

        _storage
            .Setup(s => s.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, Stream, string, CancellationToken>((key, stream, contentType, _) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                _uploaded.Add((key, copy.ToArray(), contentType));
            })
            .Returns(Task.CompletedTask);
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
        string? originalKey = OriginalKey,
        ImageProcessingStatus status = ImageProcessingStatus.Processing)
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
            Status = status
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
        var pixels = new byte[48 * 48 * 3];
        new Random(1).NextBytes(pixels);
        using var image = new MagickImage();
        image.ReadPixels(pixels, new PixelReadSettings(48, 48, StorageType.Char, PixelMapping.RGB));
        return image.ToByteArray(MagickFormat.Png);
    }

    /// <summary>Status changes and events belong to the outbox steps, never to this long-running consumer.</summary>
    private void VerifyNoStatusChangeOrEvent()
    {
        _repository.Verify(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>()), Times.Once);
        _repository.VerifyNoOtherCalls();
        Assert.Empty(_context.Published);
    }

    [Fact]
    public async Task Consume_CompressesUploads_AndReportsTheResult()
    {
        SetupImage();
        SetupOriginal(NoisyPng());

        await CreateConsumer().Consume(_context.Object);

        var upload = Assert.Single(_uploaded);
        Assert.StartsWith($"compressed/{UserId}/", upload.Key);
        Assert.EndsWith(".png", upload.Key);
        Assert.Equal("image/png", upload.ContentType);

        var (address, message) = Assert.Single(_context.Sent);
        Assert.Equal(QueueNames.FinishImageProcessingAddress, address);
        Assert.Equal(new ImageProcessed(ImageId, upload.Key, "image/png", upload.Data.Length), message);
        VerifyNoStatusChangeOrEvent();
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
        Assert.IsType<ImageProcessed>(Assert.Single(_context.Sent).Message);
    }

    [Fact]
    public async Task Consume_InvalidImage_ReportsFailureWithoutRetry()
    {
        SetupImage();
        SetupOriginal([1, 2, 3, 4]);

        await CreateConsumer().Consume(_context.Object);

        Assert.Empty(_uploaded);
        Assert.Equal(new ImageProcessingFailed(ImageId, "File is not a supported image"), Assert.Single(_context.Sent).Message);
        VerifyNoStatusChangeOrEvent();
    }

    [Fact]
    public async Task Consume_MissingOriginal_ReportsFailure()
    {
        SetupImage();
        _storage.Setup(s => s.DownloadAsync(OriginalKey, It.IsAny<CancellationToken>())).ReturnsAsync((StoredObject?)null);

        await CreateConsumer().Consume(_context.Object);

        Assert.Equal(new ImageProcessingFailed(ImageId, "Original file is missing"), Assert.Single(_context.Sent).Message);
    }

    [Fact]
    public async Task Consume_RecordWithoutOriginal_ReportsFailure()
    {
        SetupImage(originalKey: null);

        await CreateConsumer().Consume(_context.Object);

        Assert.Equal(new ImageProcessingFailed(ImageId, "Original file is missing"), Assert.Single(_context.Sent).Message);
        _storage.Verify(s => s.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Consume_DeletedImage_DoesNothing()
    {
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync((ProcessedImage?)null);

        await CreateConsumer().Consume(_context.Object);

        Assert.Empty(_context.Sent);
        _storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(ImageProcessingStatus.Completed)]
    [InlineData(ImageProcessingStatus.Failed)]
    public async Task Consume_AlreadyFinished_SkipsRedeliveredMessage(ImageProcessingStatus status)
    {
        SetupImage(status: status);

        await CreateConsumer().Consume(_context.Object);

        _storage.Verify(s => s.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_context.Sent);
    }

    [Fact]
    public async Task Consume_ReportCannotBeSent_RemovesUploadedResultAndRethrowsForRetry()
    {
        SetupImage();
        SetupOriginal(NoisyPng());
        _context.SendError = new InvalidOperationException("broker down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateConsumer().Consume(_context.Object));

        var upload = Assert.Single(_uploaded);
        _storage.Verify(s => s.DeleteAsync(upload.Key, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_StorageError_IsRethrownForRetry()
    {
        SetupImage();
        _storage.Setup(s => s.DownloadAsync(OriginalKey, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("S3 down"));

        await Assert.ThrowsAsync<IOException>(() => CreateConsumer().Consume(_context.Object));

        Assert.Empty(_context.Sent);
    }
}
