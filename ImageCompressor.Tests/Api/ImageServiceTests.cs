using ImageCompressor.Core.Images;
using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Services;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Api;

/// <summary>Failure paths that are hard to reach through the endpoints; the rest is in ImageEndpointsTests.</summary>
public class ImageServiceTests
{
    private readonly Mock<IStorageService> _storage = new();
    private readonly Mock<IImageCompressionService> _compressor = new();
    private readonly Mock<IProcessedImageRepository> _repository = new();
    private readonly ImageService _service;

    public ImageServiceTests()
    {
        _compressor.Setup(c => c.IdentifyAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImageFileInfo("image/png", ".png", 10, 10));
        _service = new ImageService(_storage.Object, _compressor.Object, _repository.Object,
            Mock.Of<ISendEndpointProvider>(), NullLogger<ImageService>.Instance);
    }

    private static UploadedFile Upload() => new(new MemoryStream([1]), "photo.png", 1);

    [Fact]
    public async Task Compress_WhenTheRecordIsNotSaved_DeletesTheUploadedOriginal()
    {
        string? uploaded = null;
        _storage.Setup(s => s.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), "image/png", It.IsAny<CancellationToken>()))
            .Callback((string key, Stream _, string _, CancellationToken _) => uploaded = key)
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.CreateProcessedImage(It.IsAny<ProcessedImageData>(),
                It.IsAny<Func<ProcessedImage, CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CompressAsync(Upload(), 75, userId: 7));

        Assert.NotNull(uploaded);
        _storage.Verify(s => s.DeleteAsync(uploaded, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Convert_ToTheSameFormat_IsRejectedBeforeTheUpload()
    {
        var error = await Assert.ThrowsAsync<ApiException>(
            () => _service.ConvertAsync(Upload(), "png", quality: null, userId: 7));

        Assert.Equal(400, error.StatusCode);
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_WhenStorageFails_StillSucceedsAndTriesBothFiles()
    {
        _repository.Setup(r => r.DeleteProcessedImage(5, 7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage { ResultStorageKey = "result", OriginalStorageKey = "original" });
        _storage.Setup(s => s.DeleteAsync("result", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("s3 down"));

        await _service.DeleteAsync(5, 7);

        _storage.Verify(s => s.DeleteAsync("original", It.IsAny<CancellationToken>()), Times.Once);
    }
}
