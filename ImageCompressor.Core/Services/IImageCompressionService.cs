namespace ImageCompressor.Core.Services;

public interface IImageCompressionService
{
    /// <summary>
    /// Reads only the image header: checks that the file is a supported image and is within <see cref="ImageLimits"/>.
    /// </summary>
    /// <param name="input">Seekable source stream. Its position is restored to the start.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ImageCompressor.Exceptions.BaseExceptions">400 for empty, unsupported or too large images.</exception>
    Task<ImageFileInfo> IdentifyAsync(Stream input, CancellationToken ct = default);

    /// <summary>
    /// Compresses an image, optionally converting it to <see cref="CompressionOptions.TargetFormat"/>,
    /// and writes the result to <paramref name="output"/>.
    /// </summary>
    /// <param name="input">Seekable source stream.</param>
    /// <param name="output">Seekable, writable, empty stream (e.g. a temp file).</param>
    /// <param name="options">Quality and optional target format.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CompressionResult> CompressAsync(
        Stream input,
        Stream output,
        CompressionOptions options,
        CancellationToken ct = default);
}

public static class CompressionQuality
{
    public const int Min = 1;
    public const int Max = 100;
    public const int Default = 75;

    /// <summary>Default for conversions to lossy formats: conversion should change the format, not visibly the image.</summary>
    public const int ConversionDefault = 90;
}

public static class ImageLimits
{
    /// <summary>Maximum upload size in bytes (4 GiB).</summary>
    public const long MaxFileSize = 4L * 1024 * 1024 * 1024;

    /// <summary>Maximum image area. Decoding is done in memory, so the pixel count bounds RAM usage.</summary>
    public const long MaxPixels = 100_000_000;
}

/// <param name="Quality">From <see cref="CompressionQuality.Min"/> to <see cref="CompressionQuality.Max"/>.</param>
/// <param name="TargetFormat">Output format; <c>null</c> keeps the source format (HEIC/HEIF becomes JPEG).</param>
public sealed record CompressionOptions(int Quality = CompressionQuality.Default, OutputFormat? TargetFormat = null);

/// <param name="ContentType">MIME type of the source image.</param>
/// <param name="FileExtension">Extension of the source format with a leading dot, e.g. ".png".</param>
public sealed record ImageFileInfo(string ContentType, string FileExtension, int Width, int Height);

/// <param name="ContentType">MIME type of the result.</param>
/// <param name="FileExtension">Extension of the result with a leading dot, e.g. ".png".</param>
/// <param name="OriginalSize">Size of the source in bytes.</param>
/// <param name="CompressedSize">Size of the result in bytes. When the format is kept it is never larger than the source.</param>
public sealed record CompressionResult(string ContentType, string FileExtension, long OriginalSize, long CompressedSize);
