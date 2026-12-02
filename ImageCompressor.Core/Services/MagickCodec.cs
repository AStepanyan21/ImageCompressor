using ImageCompressor.Exceptions;
using ImageMagick;

namespace ImageCompressor.Core.Services;

/// <summary>
/// HEIC/HEIF/AVIF support via ImageMagick (ImageSharp cannot read them, nor write AVIF).
/// ImageMagick is only ever given files whose ISO-BMFF signature was checked, with the format set explicitly,
/// so it never auto-detects (and parses) arbitrary formats like SVG/MVG/PostScript.
/// </summary>
internal static class MagickCodec
{
    private const int HeaderSize = 64;

    private static readonly HashSet<string> AvifBrands = ["avif", "avis"];
    private static readonly HashSet<string> HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs", "mif1", "msf1"];

    /// <summary>Detects HEIC/HEIF/AVIF by the "ftyp" box at the start of the file.</summary>
    public static async Task<MagickFormat?> SniffAsync(Stream input, CancellationToken ct)
    {
        input.Position = 0;
        var header = new byte[HeaderSize];
        var read = await input.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, ct);
        input.Position = 0;

        if (read < 16 || header[4] != 'f' || header[5] != 't' || header[6] != 'y' || header[7] != 'p')
            return null;

        var boxSize = Math.Min(read, (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3]);
        var brands = new List<string> { Brand(header, 8) };
        // Compatible brands follow the major brand (4 bytes) and minor version (4 bytes).
        for (var offset = 16; offset + 4 <= boxSize; offset += 4)
            brands.Add(Brand(header, offset));

        if (brands.Any(AvifBrands.Contains))
            return MagickFormat.Avif;
        if (brands.Any(HeicBrands.Contains))
            return MagickFormat.Heic;
        return null;
    }

    public static ImageFileInfo Identify(Stream input, MagickFormat format)
    {
        input.Position = 0;
        try
        {
            var info = new MagickImageInfo(input, new MagickReadSettings { Format = format });
            return new ImageFileInfo(MimeType(format), Extension(format), (int)info.Width, (int)info.Height);
        }
        catch (MagickException)
        {
            throw new BaseExceptions("File is not a supported image", 400);
        }
        finally
        {
            input.Position = 0;
        }
    }

    public static async Task<CompressionResult> CompressAsync(
        Stream input,
        Stream output,
        MagickFormat sourceFormat,
        OutputFormat target,
        int quality,
        CancellationToken ct)
    {
        input.Position = 0;
        using var image = new MagickImage();
        try
        {
            await image.ReadAsync(input, new MagickReadSettings { Format = sourceFormat }, ct);
        }
        catch (MagickException)
        {
            throw new BaseExceptions("File is not a supported image", 400);
        }

        // Same rules as the ImageSharp path: bake orientation, drop EXIF/XMP/IPTC, keep the ICC profile.
        image.AutoOrient();
        var colorProfile = image.GetColorProfile();
        image.Strip();
        if (colorProfile is not null)
            image.SetProfile(colorProfile);

        if (!target.SupportsTransparency() && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        if (target is OutputFormat.Png or OutputFormat.Gif && quality < CompressionQuality.Max)
            image.Quantize(new QuantizeSettings { Colors = (uint)PaletteSize(quality) });

        if (target == OutputFormat.Webp && quality == CompressionQuality.Max)
            image.Settings.SetDefine(MagickFormat.WebP, "lossless", true);

        image.Quality = (uint)quality;
        image.Format = ToMagick(target);
        await image.WriteAsync(output, ct);

        return new CompressionResult(target.MimeType(), target.FileExtension(), input.Length, output.Length);
    }

    /// <summary>Maps quality 1..100 to a palette size of 16..256 colors.</summary>
    internal static int PaletteSize(int quality) => Math.Clamp((int)Math.Round(256 * quality / 100.0), 16, 256);

    private static string Brand(byte[] header, int offset) =>
        System.Text.Encoding.ASCII.GetString(header, offset, 4);

    private static string MimeType(MagickFormat format) => format == MagickFormat.Avif ? "image/avif" : "image/heic";

    private static string Extension(MagickFormat format) => format == MagickFormat.Avif ? ".avif" : ".heic";

    private static MagickFormat ToMagick(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => MagickFormat.Jpeg,
        OutputFormat.Png => MagickFormat.Png,
        OutputFormat.Webp => MagickFormat.WebP,
        OutputFormat.Gif => MagickFormat.Gif,
        OutputFormat.Bmp => MagickFormat.Bmp,
        OutputFormat.Tiff => MagickFormat.Tiff,
        OutputFormat.Avif => MagickFormat.Avif,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };
}
