using ImageCompressor.Core.Video;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Processing.Options;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Processing;

public sealed class ProcessVideoConsumerTests : IDisposable
{
    private const uint VideoId = 42;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _directory = Directory.CreateTempSubdirectory("video-consumer-").FullName;
    private readonly Mock<IProcessedVideoRepository> _repository = new();
    private readonly Mock<IStorageService> _storage = new();
    private readonly Mock<IHostApplicationLifetime> _lifetime = new();
    private readonly FakeCompressor _compressor = new();
    private readonly ConsumerTestContext<RunVideoProcessing> _context = new(new RunVideoProcessing(VideoId));

    public ProcessVideoConsumerTests()
    {
        SetupVideo(ImageProcessingStatus.Processing);
        _repository.Setup(r => r.UpdateProgress(VideoId, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _storage.Setup(s => s.DownloadAsync("videos/originals/7/in.mov", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new StoredObject(new MemoryStream("original"u8.ToArray()), "video/quicktime", 8));
        _context.CapturePublish<VideoStatusChanged>();
        _context.CaptureSend<VideoProcessed>();
        _context.CaptureSend<VideoProcessingFailed>();
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void SetupVideo(ImageProcessingStatus status) =>
        _repository.Setup(r => r.FindProcessedVideo(VideoId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedVideo
            {
                ProcessedVideoId = VideoId,
                UserId = 7,
                Status = status,
                OriginalStorageKey = "videos/originals/7/in.mov",
                Preset = "small",
                MaxResolution = 720
            });

    private ProcessVideoConsumer CreateConsumer() => new(
        _repository.Object,
        _storage.Object,
        _compressor,
        Microsoft.Extensions.Options.Options.Create(new WorkerOptions
        {
            TempDirectory = _directory,
            VideoProgressInterval = TimeSpan.FromMilliseconds(10)
        }),
        _lifetime.Object,
        NullLogger<ProcessVideoConsumer>.Instance);

    /// <summary>Writes a fixed result; <see cref="Work"/> replaces the encoding itself.</summary>
    private sealed class FakeCompressor : IVideoCompressionService
    {
        public Func<IProgress<double>, CancellationToken, Task> Work { get; set; } = (_, _) => Task.CompletedTask;
        public VideoCompressionOptions? Options { get; private set; }
        public TaskCompletionSource Started { get; } = new();

        public Task<VideoFormatInfo> DetectFormatAsync(Stream input, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VideoFileInfo> IdentifyAsync(string inputPath, CancellationToken ct = default) =>
            Task.FromResult(new VideoFileInfo("video/quicktime", ".mov", 1920, 1080, TimeSpan.FromSeconds(12)));

        public async Task<VideoCompressionResult> CompressAsync(
            string inputPath, string outputPath, VideoCompressionOptions options, IProgress<double>? progress, CancellationToken ct)
        {
            Options = options;
            Assert.Equal("original", await File.ReadAllTextAsync(inputPath, ct));
            await File.WriteAllTextAsync(outputPath, "small", ct);
            Started.TrySetResult();
            await Work(progress!, ct);
            return new VideoCompressionResult("video/mp4", ".mp4", 8, 5, 1280, 720);
        }
    }

    [Fact]
    public async Task Success_UploadsTheResult_AndSendsItToFinish()
    {
        await CreateConsumer().Consume(_context.Object);

        Assert.Equal(new VideoCompressionOptions(VideoPreset.SmallFile, VideoResolution.P720), _compressor.Options);
        var (address, message) = Assert.Single(_context.Sent);
        Assert.Equal(QueueNames.FinishVideoProcessingAddress, address);
        var processed = Assert.IsType<VideoProcessed>(message);
        Assert.Matches("^videos/compressed/7/[0-9a-f]{32}\\.mp4$", processed.ResultStorageKey);
        Assert.Equal(
            new VideoProcessed(VideoId, processed.ResultStorageKey, "video/mp4", 5, 12, 1920, 1080, 1280, 720), processed);
        _storage.Verify(s => s.UploadAsync(
            processed.ResultStorageKey, It.IsAny<Stream>(), "video/mp4", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Progress_IsSavedAndPublishedOnlyWhenItChanges()
    {
        var halfSaved = new TaskCompletionSource();
        var saves = 0;
        _repository.Setup(r => r.UpdateProgress(VideoId, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true)
            // Several saves of the same value, to see that they are published once.
            .Callback(() => { if (++saves == 3) halfSaved.TrySetResult(); });
        _compressor.Work = async (progress, _) =>
        {
            progress.Report(0.505);
            await halfSaved.Task.WaitAsync(Timeout);
        };

        await CreateConsumer().Consume(_context.Object);

        Assert.InRange(_context.Published.Count, 1, 2); // 0% (may be skipped) and 50%
        Assert.All(_context.Published, message => Assert.Equal(new VideoStatusChanged(VideoId), message));
    }

    [Fact]
    public async Task DeletedVideo_StopsTheWork_WithoutResult()
    {
        _compressor.Work = async (_, ct) =>
        {
            _repository.Setup(r => r.UpdateProgress(VideoId, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
            await Task.Delay(System.Threading.Timeout.Infinite, ct);
        };

        await CreateConsumer().Consume(_context.Object).WaitAsync(Timeout);

        Assert.Empty(_context.Sent);
        _storage.Verify(s => s.UploadAsync(
            It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task ProgressErrors_DoNotStopTheWork()
    {
        _repository.Setup(r => r.UpdateProgress(VideoId, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is down"));
        await CreateConsumer().Consume(_context.Object);
        Assert.IsType<VideoProcessed>(Assert.Single(_context.Sent).Message);
    }

    [Fact]
    public async Task BadVideo_IsReportedAsFailed()
    {
        _compressor.Work = (_, _) => throw new BaseExceptions("Video is too long", 400);
        await CreateConsumer().Consume(_context.Object);
        Assert.Equal(new VideoProcessingFailed(VideoId, "Video is too long"), Assert.Single(_context.Sent).Message);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task MissingOriginal_IsReportedAsFailed()
    {
        _storage.Setup(s => s.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((StoredObject?)null);
        await CreateConsumer().Consume(_context.Object);
        Assert.Equal(new VideoProcessingFailed(VideoId, "Original file is missing"), Assert.Single(_context.Sent).Message);
    }

    [Fact]
    public async Task OtherErrors_AreThrownForARetry()
    {
        _compressor.Work = (_, _) => throw new InvalidOperationException("no space left");
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateConsumer().Consume(_context.Object));
        Assert.Empty(_context.Sent);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task FinishCannotBeReached_DeletesTheUploadedResult()
    {
        _context.SendError = new InvalidOperationException("broker is down");
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateConsumer().Consume(_context.Object));
        _storage.Verify(s => s.DeleteAsync(It.IsRegex("^videos/compressed/7/"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(ImageProcessingStatus.Completed)]
    [InlineData(ImageProcessingStatus.Failed)]
    public async Task FinishedVideo_IsSkipped(ImageProcessingStatus status)
    {
        SetupVideo(status);
        await CreateConsumer().Consume(_context.Object);
        Assert.Empty(_context.Sent);
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Shutdown_StopsTheWork_ButDoesNotFinishTheMessage()
    {
        using var stopping = new CancellationTokenSource();
        using var connection = new CancellationTokenSource();
        _lifetime.SetupGet(l => l.ApplicationStopping).Returns(stopping.Token);
        _context.Context.SetupGet(c => c.CancellationToken).Returns(connection.Token);
        var workStopped = new TaskCompletionSource();
        _compressor.Work = async (_, ct) =>
        {
            try
            {
                await Task.Delay(System.Threading.Timeout.Infinite, ct);
            }
            finally
            {
                workStopped.TrySetResult();
            }
        };

        var consuming = CreateConsumer().Consume(_context.Object);
        await _compressor.Started.Task.WaitAsync(Timeout);
        await stopping.CancelAsync();
        await workStopped.Task.WaitAsync(Timeout);
        await Task.Delay(100);

        Assert.False(consuming.IsCompleted);
        Assert.Empty(_context.Sent);
        await connection.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => consuming.WaitAsync(Timeout));
        Assert.Empty(Directory.GetFiles(_directory));
    }
}
