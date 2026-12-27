using ImageCompressor.Core.Video;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Options;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// The heavy step: downloads the original, compresses it with FFmpeg and uploads the result.
/// While it works, the progress is saved to the database every few seconds; that is also how it notices that the
/// video was deleted and stops FFmpeg.
/// </summary>
/// <remarks>
/// Like <see cref="ProcessImageConsumer"/>, runs without a transaction and leaves the status to
/// <see cref="FinishVideoProcessingConsumer"/>.
/// </remarks>
internal class ProcessVideoConsumer(
    IProcessedVideoRepository repository,
    IStorageService storage,
    IVideoCompressionService compressor,
    IOptions<WorkerOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<ProcessVideoConsumer> logger) : IConsumer<RunVideoProcessing>
{
    private readonly WorkerOptions _options = options.Value;

    public async Task Consume(ConsumeContext<RunVideoProcessing> context)
    {
        var ct = context.CancellationToken;
        var videoId = context.Message.VideoId;

        var video = await repository.FindProcessedVideo(videoId, ct);
        if (video?.Status != ProcessingStatus.Processing)
        {
            logger.LogInformation("Video {VideoId} is already finished or deleted, skipping", videoId);
            return;
        }

        var directory = string.IsNullOrWhiteSpace(_options.TempDirectory) ? Path.GetTempPath() : _options.TempDirectory;
        var inputPath = Path.Combine(directory, $"vidc-{Guid.NewGuid():N}.in");
        var outputPath = Path.Combine(directory, $"vidc-{Guid.NewGuid():N}.out");
        try
        {
            var result = await CompressMonitored(context, video, inputPath, outputPath);
            if (result is null)
            {
                logger.LogInformation("Video {VideoId} was deleted during processing, stopped", videoId);
                return;
            }

            await UploadResult(context, video, outputPath, result);
        }
        catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            // FFmpeg is stopped, but this message must be neither acknowledged nor failed: when the connection
            // closes, RabbitMQ gives it to another worker, or to this one after a restart.
            logger.LogInformation("Shutting down, video {VideoId} will be processed again", videoId);
            DeleteFiles(inputPath, outputPath);
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (ApiException ex)
        {
            // Bad input (not a video, too long, ...): retrying will not help.
            logger.LogWarning("Video {VideoId} failed: {Error}", videoId, ex.Message);
            await SendToFinish(context, new VideoProcessingFailed(videoId, ex.Message));
        }
        finally
        {
            DeleteFiles(inputPath, outputPath);
        }
    }

    private sealed record Result(VideoFileInfo Source, VideoCompressionResult Compressed);

    /// <summary>Returns <c>null</c> if the video was deleted meanwhile.</summary>
    private async Task<Result?> CompressMonitored(
        ConsumeContext context, ProcessedVideo video, string inputPath, string outputPath)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(
            context.CancellationToken, lifetime.ApplicationStopping);
        using var monitorStop = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
        var state = new ProcessingState();

        // The only user of the DbContext until it is awaited below.
        var monitor = MonitorAsync(context, video.ProcessedVideoId, state, work, monitorStop.Token);
        try
        {
            await DownloadOriginal(video, inputPath, work.Token);
            var source = await compressor.IdentifyAsync(inputPath, work.Token);
            var compressed = await compressor.CompressAsync(inputPath, outputPath, GetOptions(video), state, work.Token);
            return new Result(source, compressed);
        }
        catch (OperationCanceledException) when (state.IsAbandoned)
        {
            return null;
        }
        finally
        {
            await monitorStop.CancelAsync();
            await monitor;
        }
    }

    /// <summary>
    /// Saves and publishes the progress until <paramref name="stop"/>. Cancels <paramref name="work"/> when the video
    /// no longer needs processing.
    /// </summary>
    private async Task MonitorAsync(
        ConsumeContext context, uint videoId, ProcessingState state, CancellationTokenSource work, CancellationToken stop)
    {
        int? published = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var percent = state.Percent;
                if (!await repository.UpdateProgress(videoId, percent, stop))
                {
                    state.IsAbandoned = true;
                    await work.CancelAsync();
                    return;
                }

                if (percent != published)
                {
                    await context.Publish(new VideoStatusChanged(videoId), stop);
                    published = percent;
                }

                await Task.Delay(_options.VideoProgressInterval, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Losing a progress update is no reason to lose the work done so far.
                logger.LogWarning(ex, "Failed to save the progress of video {VideoId}", videoId);
                await Task.Delay(_options.VideoProgressInterval, CancellationToken.None);
            }
        }
    }

    private async Task DownloadOriginal(ProcessedVideo video, string path, CancellationToken ct)
    {
        var stored = await storage.DownloadAsync(video.OriginalStorageKey, ct)
                     ?? throw new ApiException("Original file is missing", 404);
        await using var content = stored.Content;
        await using var file = new FileStream(
            path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, FileOptions.Asynchronous);
        await content.CopyToAsync(file, ct);
    }

    private async Task UploadResult(ConsumeContext context, ProcessedVideo video, string path, Result result)
    {
        var ct = context.CancellationToken;
        var (source, compressed) = result;
        var storageKey = StorageKeys.CompressedVideo(video.UserId, compressed.FileExtension);
        await using (var output = File.OpenRead(path))
        {
            await storage.UploadAsync(storageKey, output, compressed.ContentType, ct);
        }

        try
        {
            await SendToFinish(context, new VideoProcessed(
                video.ProcessedVideoId, storageKey, compressed.ContentType, compressed.CompressedSize,
                source.Duration?.TotalSeconds, source.Width, source.Height, compressed.Width, compressed.Height));
        }
        catch
        {
            // The retry uploads a new result under a new key: do not leave this one behind.
            await storage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }

        logger.LogInformation("Video {VideoId} processed: {OriginalSize} -> {ResultSize} bytes",
            video.ProcessedVideoId, compressed.OriginalSize, compressed.CompressedSize);
    }

    private static VideoCompressionOptions GetOptions(ProcessedVideo video)
    {
        // Both were validated by the API.
        VideoPresets.TryParse(video.Preset, out var preset);
        return new VideoCompressionOptions(preset, (VideoResolution)(video.MaxResolution ?? 0));
    }

    private static async Task SendToFinish<T>(ConsumeContext context, T message) where T : class
    {
        var endpoint = await context.GetSendEndpoint(QueueNames.FinishVideoProcessingAddress);
        await endpoint.Send(message, context.CancellationToken);
    }

    private void DeleteFiles(params string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to delete temporary file {Path}", path);
            }
        }
    }

    /// <summary>Shared by the work and its monitor, which run in parallel.</summary>
    private sealed class ProcessingState : IProgress<double>
    {
        private volatile int _percent;
        private volatile bool _isAbandoned;

        /// <summary>The video was deleted (or finished by another delivery) and the work was cancelled.</summary>
        public bool IsAbandoned
        {
            get => _isAbandoned;
            set => _isAbandoned = value;
        }

        public int Percent => _percent;

        public void Report(double value) => _percent = (int)(value * 100);
    }
}

internal class ProcessVideoConsumerDefinition : ConsumerDefinition<ProcessVideoConsumer>
{
    public ProcessVideoConsumerDefinition(IOptions<WorkerOptions> options)
    {
        EndpointName = QueueNames.RunVideoProcessing;
        ConcurrentMessageLimit = Math.Max(1, options.Value.VideoConcurrentMessageLimit);
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<ProcessVideoConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        // As for images: transient failures are retried, no outbox because of its long transaction.
        endpointConfigurator.UseMessageRetry(retry =>
        {
            retry.Intervals(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2));
            retry.Ignore<ApiException>();
            retry.Ignore<OperationCanceledException>();
        });
    }
}
