namespace ImageCompressor.Core.Video;

/// <summary>Works with files, not streams: FFmpeg runs as a separate process and needs to seek in its input.</summary>
public interface IVideoCompressionService
{
    /// <summary>
    /// Quick check by the file signature, without FFmpeg. The stream must be seekable; its position is restored to the start.
    /// </summary>
    /// <exception cref="ImageCompressor.Exceptions.BaseExceptions">400 when the file is not a supported container.</exception>
    Task<VideoFormatInfo> DetectFormatAsync(Stream input, CancellationToken ct = default);

    /// <summary>
    /// Reads only the container headers: checks that the file is a supported video and is within <see cref="VideoLimits"/>.
    /// </summary>
    /// <exception cref="ImageCompressor.Exceptions.BaseExceptions">400 for empty, unsupported, too long or too large videos.</exception>
    Task<VideoFileInfo> IdentifyAsync(string inputPath, CancellationToken ct = default);

    /// <summary>
    /// Compresses a video to MP4 (H.264 + AAC) and writes it to <paramref name="outputPath"/> (overwritten if it exists).
    /// When the resolution is kept and the result is not smaller, the original bytes are written instead, in the
    /// original container: see <see cref="VideoCompressionResult.ContentType"/>.
    /// The caller deletes the output file, also after a failure or cancellation (which stops FFmpeg).
    /// </summary>
    /// <param name="progress">
    /// Receives the processed share from 0 to 1, about twice a second. Not called when the duration is unknown.
    /// </param>
    /// <exception cref="ImageCompressor.Exceptions.BaseExceptions">400 when the video cannot be processed; do not retry.</exception>
    Task<VideoCompressionResult> CompressAsync(
        string inputPath,
        string outputPath,
        VideoCompressionOptions options,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
}

public static class VideoLimits
{
    /// <summary>Maximum upload size in bytes (4 GiB).</summary>
    public const long MaxFileSize = 4L * 1024 * 1024 * 1024;

    /// <summary>4K in any orientation, including the slightly wider DCI 4K.</summary>
    public const long MaxPixels = 4096L * 2304;

    public static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(60);
}

public enum VideoPreset
{
    HighQuality,
    Balanced,
    SmallFile
}

/// <summary>Maximum size of the shorter side, so portrait videos are limited the same way. Videos are never upscaled.</summary>
public enum VideoResolution
{
    Original = 0,
    P720 = 720,
    P1080 = 1080
}

public sealed record VideoCompressionOptions(
    VideoPreset Preset = VideoPreset.Balanced,
    VideoResolution MaxResolution = VideoResolution.Original);

/// <param name="ContentType">MIME type, e.g. "video/mp4".</param>
/// <param name="FileExtension">Extension with a leading dot, e.g. ".mp4".</param>
public sealed record VideoFormatInfo(string ContentType, string FileExtension);

/// <param name="ContentType">MIME type, e.g. "video/mp4".</param>
/// <param name="FileExtension">Extension with a leading dot, e.g. ".mp4".</param>
/// <param name="Width">Width as displayed, i.e. with the rotation applied.</param>
/// <param name="Height">Height as displayed, i.e. with the rotation applied.</param>
/// <param name="Duration"><c>null</c> when the container does not store it (e.g. WebM recorded in a browser).</param>
public sealed record VideoFileInfo(string ContentType, string FileExtension, int Width, int Height, TimeSpan? Duration);

/// <param name="ContentType">MIME type of the result; differs from "video/mp4" only when a non-MP4 original was kept.</param>
public sealed record VideoCompressionResult(
    string ContentType,
    string FileExtension,
    long OriginalSize,
    long CompressedSize,
    int Width,
    int Height);
