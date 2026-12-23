using System.Globalization;

namespace ImageCompressor.Core.Video;

internal static class FfmpegArguments
{
    public static List<string> Probe(string inputPath, DetectedVideoFormat format) =>
    [
        "-v", "error",
        .. Input(inputPath, format),
        "-show_format", "-show_streams",
        "-of", "json"
    ];

    public static List<string> Encode(
        string inputPath,
        string outputPath,
        DetectedVideoFormat format,
        VideoProbe probe,
        VideoCompressionOptions options,
        FfmpegOptions ffmpeg)
    {
        var (crf, audioBitrate) = options.Preset switch
        {
            VideoPreset.HighQuality => (20, "192k"),
            VideoPreset.Balanced => (24, "128k"),
            VideoPreset.SmallFile => (28, "96k"),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.Preset, "Unknown preset")
        };

        List<string> args =
        [
            "-hide_banner", "-nostdin", "-nostats", "-v", "error", "-y",
            .. Input(inputPath, format),
            "-map", $"0:{Number(probe.VideoStream)}",
            "-c:v", "libx264", "-preset", ffmpeg.EncoderSpeed, "-crf", Number(crf),
            // 8-bit 4:2:0 is the only pixel format every browser and device can play.
            "-pix_fmt", "yuv420p",
            "-threads", Number(ffmpeg.Threads)
        ];

        // FFmpeg applies the rotation before this filter, so these are the displayed dimensions.
        var (width, height) = TargetSize(probe.Width, probe.Height, options.MaxResolution);
        if ((width, height) != (probe.Width, probe.Height))
            args.AddRange(["-vf", $"scale={Number(width)}:{Number(height)}"]);

        if (probe.AudioStream is { } audioStream)
        {
            args.AddRange(["-map", $"0:{Number(audioStream)}", "-c:a", "aac", "-b:a", audioBitrate]);
            if (probe.AudioChannels > 2)
                args.AddRange(["-ac", "2"]);
        }

        args.AddRange(
        [
            // Drops the location, camera data, etc.
            "-map_metadata", "-1", "-map_chapters", "-1",
            // The index goes to the start of the file, so that playback starts before the whole file is loaded.
            "-movflags", "+faststart",
            "-progress", "pipe:1",
            "-f", "mp4", $"file:{outputPath}"
        ]);
        return args;
    }

    /// <summary>Limits the shorter side and makes both sides even, which 4:2:0 video requires.</summary>
    internal static (int Width, int Height) TargetSize(int width, int height, VideoResolution maxResolution)
    {
        var scale = IsDownscaled(width, height, maxResolution)
            ? (double)maxResolution / Math.Min(width, height)
            : 1;
        return (Even(width * scale), Even(height * scale));

        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2, MidpointRounding.ToZero) * 2);
    }

    internal static bool IsDownscaled(int width, int height, VideoResolution maxResolution) =>
        maxResolution != VideoResolution.Original && Math.Min(width, height) > (int)maxResolution;

    /// <summary>Only the detected demuxer and only local files, whatever the input refers to.</summary>
    private static string[] Input(string path, DetectedVideoFormat format) =>
        ["-protocol_whitelist", "file", "-f", format.Demuxer, "-i", $"file:{path}"];

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
