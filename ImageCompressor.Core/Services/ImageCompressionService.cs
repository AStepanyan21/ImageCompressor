using ImageCompressor.Exceptions;
using ImageMagick;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Tiff.Constants;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Quantization;

namespace ImageCompressor.Core.Services;

/// <summary>
/// ImageSharp handles all formats it can read and write; HEIC/HEIF input and AVIF (input or output) go through
/// <see cref="MagickCodec"/>.
/// </summary>
internal class ImageCompressionService : IImageCompressionService
{
    public async Task<ImageFileInfo> IdentifyAsync(Stream input, CancellationToken ct = default)
    {
        var source = await DetectAsync(input, ct);
        return source.Info;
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

        var source = await DetectAsync(input, ct);

        // HEIC cannot be written, so it is converted to JPEG unless another format is requested.
        var target = options.TargetFormat
                     ?? (source.MagickFormat == MagickFormat.Heic ? OutputFormat.Jpeg : null);
        var keepsFormat = target is null || target.Value.MimeType() == source.Info.ContentType;

        output.SetLength(0);
        CompressionResult result;
        if (source.MagickFormat is { } magickFormat || target == OutputFormat.Avif)
        {
            result = await MagickCodec.CompressAsync(
                input, output,
                source.MagickFormat ?? MagickFormat.Unknown,
                target ?? OutputFormat.Avif,
                quality, ct);
        }
        else
        {
            result = await CompressWithImageSharpAsync(input, output, keepsFormat ? null : target, quality, ct);
        }

        // Re-encoding an already well-optimized file can make it bigger; never return a worse result
        // when the format stays the same (a conversion has to produce the new format anyway).
        if (keepsFormat && output.Length >= input.Length)
        {
            output.SetLength(0);
            input.Position = 0;
            await input.CopyToAsync(output, ct);
            result = result with { ContentType = source.Info.ContentType, FileExtension = source.Info.FileExtension };
        }

        await output.FlushAsync(ct);
        return result with { OriginalSize = input.Length, CompressedSize = output.Length };
    }

    private sealed record SourceImage(ImageFileInfo Info, MagickFormat? MagickFormat);

    private static async Task<SourceImage> DetectAsync(Stream input, CancellationToken ct)
    {
        if (!input.CanSeek)
            throw new ArgumentException("Input stream must be seekable", nameof(input));
        if (input.Length == 0)
            throw new BaseExceptions("File is empty", 400);

        SourceImage source;
        if (await MagickCodec.SniffAsync(input, ct) is { } magickFormat)
        {
            source = new SourceImage(MagickCodec.Identify(input, magickFormat), magickFormat);
        }
        else
        {
            input.Position = 0;
            try
            {
                var info = await Image.IdentifyAsync(input, ct);
                var format = info.Metadata.DecodedImageFormat
                             ?? throw new BaseExceptions("Unable to detect image format", 400);
                source = new SourceImage(
                    new ImageFileInfo(format.DefaultMimeType, "." + format.FileExtensions.First(), info.Width, info.Height),
                    null);
            }
            catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
            {
                throw new BaseExceptions("File is not a supported image", 400);
            }
            finally
            {
                input.Position = 0;
            }
        }

        if ((long)source.Info.Width * source.Info.Height > ImageLimits.MaxPixels)
            throw new BaseExceptions(
                $"Image is too large: maximum is {ImageLimits.MaxPixels / 1_000_000} megapixels", 400);

        return source;
    }

    private static async Task<CompressionResult> CompressWithImageSharpAsync(
        Stream input,
        Stream output,
        OutputFormat? convertTo,
        int quality,
        CancellationToken ct)
    {
        input.Position = 0;
        using var image = await LoadImageAsync(input, ct);

        var format = image.Metadata.DecodedImageFormat
                     ?? throw new BaseExceptions("Unable to detect image format", 400);

        // Bake EXIF orientation into pixels before dropping metadata, otherwise photos can end up rotated.
        image.Mutate(x => x.AutoOrient());
        StripMetadata(image);

        string contentType = format.DefaultMimeType;
        string extension = "." + format.FileExtensions.First();
        if (convertTo is { } target)
        {
            PrepareForConversion(image, target);
            format = ToImageSharp(target);
            contentType = target.MimeType();
            extension = target.FileExtension();
        }

        await image.SaveAsync(output, CreateEncoder(image, format, quality), ct);
        return new CompressionResult(contentType, extension, input.Length, output.Length);
    }

    private static async Task<Image> LoadImageAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            return await Image.LoadAsync(stream, ct);
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException)
        {
            throw new BaseExceptions("File is not a supported image", 400);
        }
    }

    private static void PrepareForConversion(Image image, OutputFormat target)
    {
        if (!target.SupportsAnimation())
        {
            // Only the first frame of an animation is kept for still-image formats.
            while (image.Frames.Count > 1)
                image.Frames.RemoveFrame(image.Frames.Count - 1);
        }

        if (!target.SupportsTransparency())
            image.Mutate(x => x.BackgroundColor(Color.White));
    }

    private static IImageFormat ToImageSharp(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => JpegFormat.Instance,
        OutputFormat.Png => PngFormat.Instance,
        OutputFormat.Webp => WebpFormat.Instance,
        OutputFormat.Gif => GifFormat.Instance,
        OutputFormat.Bmp => BmpFormat.Instance,
        OutputFormat.Tiff => TiffFormat.Instance,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not supported by ImageSharp")
    };

    private static ImageEncoder CreateEncoder(Image image, IImageFormat format, int quality) => format switch
    {
        JpegFormat => new JpegEncoder { Quality = quality },

        // PNG is lossless: below max quality reduce it to an optimized palette (like pngquant).
        PngFormat when quality < CompressionQuality.Max => new PngEncoder
        {
            ColorType = PngColorType.Palette,
            BitDepth = PngBitDepth.Bit8,
            CompressionLevel = PngCompressionLevel.BestCompression,
            Quantizer = CreateQuantizer(quality)
        },
        PngFormat => new PngEncoder { CompressionLevel = PngCompressionLevel.BestCompression },

        WebpFormat => new WebpEncoder
        {
            Quality = quality,
            FileFormat = quality < CompressionQuality.Max ? WebpFileFormatType.Lossy : WebpFileFormatType.Lossless
        },

        GifFormat => new GifEncoder { Quantizer = CreateQuantizer(quality) },

        TiffFormat => new TiffEncoder { Compression = TiffCompression.Deflate },

        // BMP, TGA, etc.: re-encode with the default encoder of the same format.
        _ => (ImageEncoder)image.Configuration.ImageFormatsManager.GetEncoder(format)
    };

    private static IQuantizer CreateQuantizer(int quality) =>
        new WuQuantizer(new QuantizerOptions { MaxColors = MagickCodec.PaletteSize(quality) });

    private static void StripMetadata(Image image)
    {
        // ICC profile is kept on purpose: removing it changes colors of wide-gamut photos.
        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;

        foreach (var frame in image.Frames)
        {
            frame.Metadata.ExifProfile = null;
            frame.Metadata.IptcProfile = null;
            frame.Metadata.XmpProfile = null;
        }
    }
}
