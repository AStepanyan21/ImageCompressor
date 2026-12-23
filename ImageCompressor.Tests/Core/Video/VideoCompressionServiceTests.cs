using System.Diagnostics;
using ImageCompressor.Core.Video;
using ImageCompressor.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Tests.Core.Video;

/// <summary>Runs the real ffmpeg on short generated clips.</summary>
public sealed class VideoCompressionServiceTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("video-tests-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string PathOf(string name) => Path.Combine(_directory, name);

    private static VideoCompressionService CreateService(Action<FfmpegOptions>? configure = null)
    {
        var options = new FfmpegOptions { EncoderSpeed = "ultrafast" };
        configure?.Invoke(options);
        return new VideoCompressionService(Microsoft.Extensions.Options.Options.Create(options), NullLogger<VideoCompressionService>.Instance);
    }

    private static async Task<string> RunAsync(string program, params string[] args)
    {
        var output = new List<string>();
        var result = await ProcessRunner.RunAsync(program, args, output.Add, CancellationToken.None);
        Assert.True(result.ExitCode == 0, result.Error);
        return string.Join('\n', output);
    }

    /// <summary>A clip with a moving picture and a tone, encoded at a wastefully high bitrate unless overridden.</summary>
    private async Task<string> CreateClipAsync(
        string name, string size = "640x360", double seconds = 2, string[]? encoding = null, bool audio = true)
    {
        var path = PathOf(name);
        var duration = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string[] audioInput = audio ? ["-f", "lavfi", "-i", $"sine=duration={duration}"] : [];
        await RunAsync("ffmpeg",
        [
            "-v", "error", "-f", "lavfi", "-i", $"testsrc2=size={size}:rate=25:duration={duration}", .. audioInput,
            .. encoding ?? ["-c:v", "libx264", "-preset", "ultrafast", "-crf", "5", "-pix_fmt", "yuv420p"],
            path
        ]);
        return path;
    }

    private static Task<string> ProbeAsync(string path, string entries) =>
        RunAsync("ffprobe", "-v", "error", "-show_entries", entries, "-of", "default=noprint_wrappers=1:nokey=1", path);

    /// <summary>Unlike <see cref="Progress{T}"/>, reports synchronously.</summary>
    private sealed class ProgressRecorder(Action<double>? onReport = null) : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value)
        {
            Values.Add(value);
            onReport?.Invoke(value);
        }
    }

    [FfmpegFact]
    public async Task Compress_MakesASmallerH264Mp4_AndReportsProgress()
    {
        var input = await CreateClipAsync("in.mov");
        var output = PathOf("out.mp4");
        var progress = new ProgressRecorder();

        var result = await CreateService().CompressAsync(input, output, new VideoCompressionOptions(), progress);

        Assert.Equal(("video/mp4", ".mp4", 640, 360), (result.ContentType, result.FileExtension, result.Width, result.Height));
        Assert.Equal(new FileInfo(input).Length, result.OriginalSize);
        Assert.Equal(new FileInfo(output).Length, result.CompressedSize);
        Assert.True(result.CompressedSize < result.OriginalSize);
        Assert.Equal("h264\naac", await ProbeAsync(output, "stream=codec_name"));
        Assert.NotEmpty(progress.Values);
        Assert.All(progress.Values, value => Assert.InRange(value, 0, 1));
        Assert.True(progress.Values[^1] > 0.9);
    }

    [FfmpegFact]
    public async Task Compress_PresetsChangeTheSize()
    {
        var input = await CreateClipAsync("in.mp4");

        var sizes = new List<long>();
        foreach (var preset in new[] { VideoPreset.HighQuality, VideoPreset.Balanced, VideoPreset.SmallFile })
            sizes.Add((await CreateService().CompressAsync(input, PathOf("out"), new VideoCompressionOptions(preset))).CompressedSize);

        Assert.True(sizes[0] > sizes[1] && sizes[1] > sizes[2], string.Join(" > ", sizes));
    }

    [FfmpegFact]
    public async Task Compress_LimitsTheResolution()
    {
        var input = await CreateClipAsync("in.mp4", "1080x1920", seconds: 0.4);
        var result = await CreateService().CompressAsync(
            input, PathOf("out"), new VideoCompressionOptions(MaxResolution: VideoResolution.P720));
        Assert.Equal((720, 1280), (result.Width, result.Height));
    }

    [FfmpegFact]
    public async Task Compress_KeepsTheOriginal_WhenTheResultIsNotSmaller()
    {
        var input = await CreateClipAsync(
            "in.mkv", encoding: ["-c:v", "libx264", "-preset", "slow", "-crf", "45", "-c:a", "aac", "-b:a", "16k"]);
        var output = PathOf("out");

        var result = await CreateService().CompressAsync(input, output, new VideoCompressionOptions(VideoPreset.HighQuality));

        Assert.Equal(("video/x-matroska", ".mkv"), (result.ContentType, result.FileExtension));
        Assert.Equal(result.OriginalSize, result.CompressedSize);
        Assert.Equal(await File.ReadAllBytesAsync(input), await File.ReadAllBytesAsync(output));
    }

    [FfmpegFact]
    public async Task Compress_AcceptsWebm_WithoutAudio()
    {
        var input = await CreateClipAsync(
            "in.webm", audio: false, encoding: ["-c:v", "libvpx", "-b:v", "20M", "-qmin", "1", "-qmax", "5", "-deadline", "realtime"]);

        var info = await CreateService().IdentifyAsync(input);
        Assert.Equal(("video/webm", ".webm"), (info.ContentType, info.FileExtension));

        await CreateService().CompressAsync(input, PathOf("out"), new VideoCompressionOptions(VideoPreset.SmallFile));
        Assert.Equal("h264", await ProbeAsync(PathOf("out"), "stream=codec_name"));
    }

    [FfmpegFact]
    public async Task Compress_RemovesMetadata()
    {
        var input = await CreateClipAsync("in.mp4", encoding:
        [
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "5", "-pix_fmt", "yuv420p",
            "-metadata", "title=secret-title", "-metadata", "location=+55.7558+037.6173/"
        ]);
        Assert.Contains("secret-title", await ProbeAsync(input, "format_tags"));

        await CreateService().CompressAsync(input, PathOf("out"), new VideoCompressionOptions());

        var tags = await ProbeAsync(PathOf("out"), "format_tags");
        Assert.DoesNotContain("secret-title", tags);
        Assert.DoesNotContain("55.7558", tags);
    }

    [FfmpegFact]
    public async Task Identify_ReturnsSizeAndDuration()
    {
        var info = await CreateService().IdentifyAsync(await CreateClipAsync("in.mp4"));
        Assert.Equal(("video/mp4", ".mp4", 640, 360), (info.ContentType, info.FileExtension, info.Width, info.Height));
        Assert.InRange(info.Duration!.Value.TotalSeconds, 1.9, 2.2);
    }

    [FfmpegFact]
    public async Task Identify_RejectsTooLongVideos()
    {
        var input = await CreateClipAsync("in.mp4", "16x16", audio: false, encoding:
            ["-vf", "setpts=N*100/TB", "-fps_mode", "passthrough", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p"]);
        var error = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(input));
        Assert.Contains("too long", error.Message);
    }

    [FfmpegFact]
    public async Task Identify_RejectsTooHighResolution()
    {
        var input = await CreateClipAsync("in.mp4", "5120x2880", seconds: 0.04, audio: false);
        var error = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(input));
        Assert.Contains("resolution", error.Message);
    }

    [FfmpegFact]
    public async Task Identify_RejectsTruncatedAndAudioOnlyFiles()
    {
        var video = await CreateClipAsync("in.mp4");
        var truncated = PathOf("truncated.mp4");
        await File.WriteAllBytesAsync(truncated, (await File.ReadAllBytesAsync(video))[..5000]);
        var audio = PathOf("audio.mp4");
        await RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=duration=1", "-c:a", "aac", audio);

        foreach (var path in new[] { truncated, audio })
        {
            var error = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(path));
            Assert.Equal((400, "File is not a supported video"), (error.StatusCode, error.Message));
        }
    }

    [Theory]
    [InlineData("", "File is empty")]
    [InlineData("#EXTM3U\n#EXTINF:1,\n/etc/passwd\n", "File is not a supported video")]
    public async Task Identify_RejectsOtherFiles_WithoutRunningFfmpeg(string content, string message)
    {
        var path = PathOf("in.mp4");
        await File.WriteAllTextAsync(path, content);
        var service = CreateService(options => options.FfprobePath = "/no/such/program");

        var error = await Assert.ThrowsAsync<BaseExceptions>(() => service.IdentifyAsync(path));
        Assert.Equal((400, message), (error.StatusCode, error.Message));
    }

    [FfmpegFact]
    public async Task Compress_Cancellation_StopsFfmpeg()
    {
        var input = await CreateClipAsync("in.mp4", "1280x720", seconds: 10);
        using var cancellation = new CancellationTokenSource();
        // Slow enough to still be running when the first progress report arrives.
        var service = CreateService(options => { options.EncoderSpeed = "veryslow"; options.Threads = 1; });

        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CompressAsync(
            input, PathOf("out"), new VideoCompressionOptions(), new ProgressRecorder(_ => cancellation.Cancel()), cancellation.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"Took {stopwatch.Elapsed}");
        // The process is gone: nothing writes to the output any more.
        var size = new FileInfo(PathOf("out")).Length;
        await Task.Delay(500);
        Assert.Equal(size, new FileInfo(PathOf("out")).Length);
    }

    [FfmpegFact]
    public async Task Compress_Timeout_IsNotRetried()
    {
        var input = await CreateClipAsync("in.mp4");
        var service = CreateService(options => options.Timeout = TimeSpan.FromMilliseconds(1));
        var error = await Assert.ThrowsAsync<BaseExceptions>(
            () => service.CompressAsync(input, PathOf("out"), new VideoCompressionOptions()));
        Assert.Contains("too long", error.Message);
    }

    [Fact]
    public async Task MissingFfmpeg_IsAServerError()
    {
        var path = PathOf("in.mp4");
        await File.WriteAllBytesAsync(path, [0, 0, 0, 32, .. "ftypisom"u8, .. new byte[20]]);
        var service = CreateService(options => options.FfprobePath = "/no/such/program");
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.IdentifyAsync(path));
    }
}
