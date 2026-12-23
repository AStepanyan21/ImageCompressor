using System.Globalization;
using System.Text;
using ImageCompressor.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Core.Video;

internal class VideoCompressionService(IOptions<FfmpegOptions> options, ILogger<VideoCompressionService> logger)
    : IVideoCompressionService
{
    private const string UnsupportedMessage = "File is not a supported video";
    private const string ProgressTimeKey = "out_time_us=";
    /// <summary>128 + SIGKILL: most likely the system ran out of memory.</summary>
    private const int KilledExitCode = 137;

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMinutes(1);
    private static readonly string TooLongMessage =
        $"Video is too long. The maximum duration is {VideoLimits.MaxDuration.TotalMinutes:0} minutes";

    private readonly FfmpegOptions _options = options.Value;

    public async Task<VideoFormatInfo> DetectFormatAsync(Stream input, CancellationToken ct = default)
    {
        var format = await DetectAsync(input, ct);
        return new VideoFormatInfo(format.ContentType, format.FileExtension);
    }

    public async Task<VideoFileInfo> IdentifyAsync(string inputPath, CancellationToken ct = default)
    {
        var (format, probe) = await InspectAsync(inputPath, ct);
        return new VideoFileInfo(format.ContentType, format.FileExtension, probe.Width, probe.Height, probe.Duration);
    }

    public async Task<VideoCompressionResult> CompressAsync(
        string inputPath,
        string outputPath,
        VideoCompressionOptions options,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var (format, probe) = await InspectAsync(inputPath, ct);

        var arguments = FfmpegArguments.Encode(inputPath, outputPath, format, probe, options, _options);
        var result = await RunAsync(
            _options.FfmpegPath, arguments, line => HandleProgress(line, probe.Duration, progress), _options.Timeout, ct);
        if (result.ExitCode != 0)
            throw EncodingFailed(result);

        // FFmpeg may also "succeed" without a single frame, when nothing in a damaged file could be decoded.
        var encoded = await ProbeAsync(outputPath, VideoFormatDetector.Mp4, ct);
        if (encoded is null)
            throw new BaseExceptions("Video could not be processed", 400);

        var originalSize = new FileInfo(inputPath).Length;
        var compressedSize = new FileInfo(outputPath).Length;
        if (compressedSize >= originalSize && !FfmpegArguments.IsDownscaled(probe.Width, probe.Height, options.MaxResolution))
        {
            File.Copy(inputPath, outputPath, overwrite: true);
            return new VideoCompressionResult(
                format.ContentType, format.FileExtension, originalSize, originalSize, probe.Width, probe.Height);
        }

        return new VideoCompressionResult(
            VideoFormatDetector.Mp4.ContentType, VideoFormatDetector.Mp4.FileExtension,
            originalSize, compressedSize, encoded.Width, encoded.Height);
    }

    private async Task<(DetectedVideoFormat Format, VideoProbe Probe)> InspectAsync(string path, CancellationToken ct)
    {
        var size = new FileInfo(path).Length;
        if (size == 0)
            throw new BaseExceptions("File is empty", 400);
        if (size > VideoLimits.MaxFileSize)
            throw new BaseExceptions("File is too large. The maximum size is 4 GB", 400);

        DetectedVideoFormat format;
        await using (var input = File.OpenRead(path))
        {
            format = await DetectAsync(input, ct);
        }

        var probe = await ProbeAsync(path, format, ct)
            ?? throw new BaseExceptions(UnsupportedMessage, 400);

        if ((long)probe.Width * probe.Height > VideoLimits.MaxPixels)
            throw new BaseExceptions("Video resolution is too high. The maximum is 4K", 400);
        if (probe.Duration > VideoLimits.MaxDuration)
            throw new BaseExceptions(TooLongMessage, 400);

        return (format, probe);
    }

    private static async Task<DetectedVideoFormat> DetectAsync(Stream input, CancellationToken ct) =>
        await VideoFormatDetector.DetectAsync(input, ct) ?? throw new BaseExceptions(UnsupportedMessage, 400);

    private async Task<VideoProbe?> ProbeAsync(string path, DetectedVideoFormat format, CancellationToken ct)
    {
        var json = new StringBuilder();
        var result = await RunAsync(
            _options.FfprobePath, FfmpegArguments.Probe(path, format), line => json.AppendLine(line), ProbeTimeout, ct);
        if (result.ExitCode == 0)
            return VideoProbe.Parse(json.ToString());

        logger.LogInformation("ffprobe rejected a file (exit code {ExitCode}): {Error}", result.ExitCode, result.Error);
        return null;
    }

    /// <summary>Handles a <c>key=value</c> line of <c>-progress</c>.</summary>
    private static void HandleProgress(string line, TimeSpan? duration, IProgress<double>? progress)
    {
        // The value is "N/A" until the first frame is written.
        if (!line.StartsWith(ProgressTimeKey, StringComparison.Ordinal)
            || !long.TryParse(line.AsSpan(ProgressTimeKey.Length), CultureInfo.InvariantCulture, out var microseconds))
            return;

        var time = TimeSpan.FromMicroseconds(Math.Max(0, microseconds));
        // The duration in the header may be missing or wrong, so the limit is checked against the real one too.
        // A second of tolerance: the audio track may be slightly longer.
        if (time > VideoLimits.MaxDuration + TimeSpan.FromSeconds(1))
            throw new BaseExceptions(TooLongMessage, 400);

        if (duration is { } total)
            progress?.Report(Math.Min(1, time / total));
    }

    private Exception EncodingFailed(ProcessResult result)
    {
        logger.LogWarning("ffmpeg failed with exit code {ExitCode}: {Error}", result.ExitCode, result.Error);

        // Problems of this machine, not of the video: a retry may help.
        if (result.ExitCode == KilledExitCode || result.Error.Contains("No space left on device", StringComparison.Ordinal))
            return new InvalidOperationException($"ffmpeg failed with exit code {result.ExitCode}: {result.Error}");
        return new BaseExceptions("Video could not be processed", 400);
    }

    private static async Task<ProcessResult> RunAsync(
        string fileName, List<string> arguments, Action<string> onOutputLine, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutSource.CancelAfter(timeout);
        try
        {
            return await ProcessRunner.RunAsync(fileName, arguments, onOutputLine, timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new BaseExceptions("Video processing took too long", 400);
        }
    }
}
