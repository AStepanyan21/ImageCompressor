using ImageCompressor.Exceptions;
using ImageMagick;

namespace ImageCompressor.Core.Services;

/// <summary>
/// Decodes and encodes every format with ImageMagick (Magick.NET, Apache 2.0). The input format always comes from
/// <see cref="ImageFormatDetector"/> and is passed to ImageMagick explicitly.
/// </summary>
internal class ImageCompressionService : IImageCompressionService
{
    private const string NotSupportedMessage = "File is not a supported image";

    public async Task<ImageFileInfo> IdentifyAsync(Stream input, CancellationToken ct = default)
    {
        var (info, _) = await DetectAsync(input, ct);
        return info;
    }

    public async Task<CompressionResult> CompressAsync(
        Stream input,
        Stream output,
        CompressionOptions options,
        CancellationToken ct = default)
    {
        var quality = options.Quality;
        if (quality is < CompressionQuality.Min or > CompressionQuality.Max)
            throw new BaseExceptions(
                $"Quality must be between {CompressionQuality.Min} and {CompressionQuality.Max}", 400);
        if (!output.CanSeek || !output.CanWrite)
            throw new ArgumentException("Output stream must be seekable and writable", nameof(output));

        var (info, source) = await DetectAsync(input, ct);

        // HEIC cannot be written, so it becomes JPEG unless another format is requested.
        var target = options.TargetFormat ?? source.OutputFormat ?? OutputFormat.Jpeg;
        var keepsFormat = target.MimeType() == info.ContentType;

        output.SetLength(0);
        using (var frames = await ReadAsync(input, source, keepAllFrames: target.SupportsAnimation(), ct))
        {
            Prepare(frames, target, quality);
            await WriteAsync(frames, output, target, ct);
        }

        // Re-encoding an already well-optimized file can make it bigger; never return a worse result
        // when the format stays the same (a conversion has to produce the new format anyway).
        if (keepsFormat && output.Length >= input.Length)
        {
            output.SetLength(0);
            input.Position = 0;
            await input.CopyToAsync(output, ct);
        }

        await output.FlushAsync(ct);
        return new CompressionResult(target.MimeType(), target.FileExtension(), input.Length, output.Length);
    }

    /// <summary>Maps quality 1..100 to a palette size of 16..256 colors.</summary>
    internal static int PaletteSize(int quality) => Math.Clamp((int)Math.Round(256 * quality / 100.0), 16, 256);

    private static async Task<(ImageFileInfo Info, DetectedFormat Format)> DetectAsync(Stream input, CancellationToken ct)
    {
        if (!input.CanSeek)
            throw new ArgumentException("Input stream must be seekable", nameof(input));
        if (input.Length == 0)
            throw new BaseExceptions("File is empty", 400);

        var format = await ImageFormatDetector.DetectAsync(input, ct)
                     ?? throw new BaseExceptions(NotSupportedMessage, 400);

        uint width, height;
        try
        {
            // Reads the header only (no pixel data), so oversized images are rejected cheaply.
            var info = new MagickImageInfo(input, new MagickReadSettings { Format = format.MagickFormat });
            (width, height) = (info.Width, info.Height);
        }
        catch (MagickException)
        {
            throw new BaseExceptions(NotSupportedMessage, 400);
        }
        finally
        {
            input.Position = 0;
        }

        if ((long)width * height > ImageLimits.MaxPixels)
            throw new BaseExceptions(
                $"Image is too large: maximum is {ImageLimits.MaxPixels / 1_000_000} megapixels", 400);

        return (new ImageFileInfo(format.ContentType, format.FileExtension, (int)width, (int)height), format);
    }

    private static async Task<MagickImageCollection> ReadAsync(
        Stream input,
        DetectedFormat source,
        bool keepAllFrames,
        CancellationToken ct)
    {
        var settings = new MagickReadSettings { Format = source.MagickFormat };
        if (!keepAllFrames)
        {
            // Still formats keep only the first frame (of an animation or a multi-page TIFF): don't decode the rest.
            settings.FrameIndex = 0;
            settings.FrameCount = 1;
        }

        input.Position = 0;
        var frames = new MagickImageCollection();
        try
        {
            await frames.ReadAsync(input, settings, ct);
        }
        catch (MagickException)
        {
            frames.Dispose();
            throw new BaseExceptions(NotSupportedMessage, 400);
        }

        if (frames.Count == 0)
        {
            frames.Dispose();
            throw new BaseExceptions(NotSupportedMessage, 400);
        }

        // Animation frames may only store the changed area; expand them to full frames before editing.
        if (frames.Count > 1)
            frames.Coalesce();

        return frames;
    }

    private static void Prepare(MagickImageCollection frames, OutputFormat target, int quality)
    {
        foreach (var frame in frames)
        {
            // Bake EXIF orientation into pixels before dropping metadata, otherwise photos end up rotated.
            frame.AutoOrient();
            StripMetadata(frame);

            if (!target.SupportsTransparency() && frame.HasAlpha)
            {
                frame.BackgroundColor = MagickColors.White;
                frame.Alpha(AlphaAction.Remove);
            }

            ConfigureEncoder(frame, target, quality);
        }

        // PNG is lossless: below max quality reduce it to an optimized palette (like pngquant).
        // GIF is always a palette, the quality only chooses its size.
        if ((target == OutputFormat.Png && quality < CompressionQuality.Max) || target == OutputFormat.Gif)
        {
            var settings = new QuantizeSettings { Colors = (uint)PaletteSize(quality) };
            if (frames.Count == 1)
                frames[0].Quantize(settings);
            else
                frames.Quantize(settings);
        }

        // Store only what changes between GIF frames.
        if (target == OutputFormat.Gif && frames.Count > 1)
            frames.Optimize();
    }

    private static void ConfigureEncoder(IMagickImage<byte> image, OutputFormat target, int quality)
    {
        image.Format = target.ToMagick();
        switch (target)
        {
            case OutputFormat.Jpeg:
            case OutputFormat.Avif:
                image.Quality = (uint)quality;
                break;

            case OutputFormat.Webp:
                image.Quality = (uint)quality;
                if (quality == CompressionQuality.Max)
                    image.Settings.SetDefine(MagickFormat.WebP, "lossless", true);
                break;

            case OutputFormat.Png:
                // For PNG "quality" means zlib level and filter in ImageMagick; always use the strongest level.
                image.Settings.SetDefine(MagickFormat.Png, "compression-level", "9");
                // Without this ImageMagick adds creation/modification time chunks.
                image.Settings.SetDefine(MagickFormat.Png, "exclude-chunks", "date,time");
                break;

            case OutputFormat.Tiff:
                image.Settings.Compression = CompressionMethod.Zip;
                break;

            // GIF is quantized separately, BMP has no options.
        }
    }

    private static async Task WriteAsync(
        MagickImageCollection frames,
        Stream output,
        OutputFormat target,
        CancellationToken ct)
    {
        try
        {
            if (frames.Count == 1)
                await frames[0].WriteAsync(output, ct);
            else
                await frames.WriteAsync(output, target.ToMagick(), ct);
        }
        catch (MagickException)
        {
            // E.g. the image does not fit the target format's limits (WebP is at most 16383 px per side).
            throw new BaseExceptions($"The image cannot be saved as {target.ToName().ToUpperInvariant()}", 400);
        }
    }

    private static void StripMetadata(IMagickImage<byte> image)
    {
        // ICC profile is kept on purpose: removing it changes colors of wide-gamut photos.
        var colorProfile = image.GetColorProfile();
        image.Strip();
        if (colorProfile is not null)
            image.SetProfile(colorProfile);
    }
}
