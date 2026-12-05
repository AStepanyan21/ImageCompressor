using ImageMagick;

namespace ImageCompressor.Core.Services;

/// <param name="MagickFormat">Coder ImageMagick must use for this file.</param>
/// <param name="ContentType">MIME type, e.g. "image/png".</param>
/// <param name="FileExtension">Extension with a leading dot, e.g. ".png".</param>
/// <param name="OutputFormat">Same format as an output format; <c>null</c> when it cannot be written (HEIC).</param>
internal sealed record DetectedFormat(
    MagickFormat MagickFormat,
    string ContentType,
    string FileExtension,
    OutputFormat? OutputFormat);

/// <summary>
/// Detects the input format by its signature (magic bytes). ImageMagick is always given this format explicitly and
/// never auto-detects: otherwise it would also parse SVG, MVG, PostScript, etc. Anything not recognized here is
/// rejected before ImageMagick sees it.
/// </summary>
internal static class ImageFormatDetector
{
    private const int HeaderSize = 64;

    private static readonly HashSet<string> AvifBrands = ["avif", "avis"];
    private static readonly HashSet<string> HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs", "mif1", "msf1"];

    private static readonly DetectedFormat Heic = new(MagickFormat.Heic, "image/heic", ".heic", null);

    /// <summary>Reads the first bytes of <paramref name="input"/> and restores its position to the start.</summary>
    public static async Task<DetectedFormat?> DetectAsync(Stream input, CancellationToken ct)
    {
        input.Position = 0;
        var header = new byte[HeaderSize];
        var read = await input.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, ct);
        input.Position = 0;

        return Detect(header.AsSpan(0, read));
    }

    internal static DetectedFormat? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return Known(OutputFormat.Jpeg);
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
            return Known(OutputFormat.Png);
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            return Known(OutputFormat.Gif);
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return Known(OutputFormat.Webp);
        if (header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8))
            return Known(OutputFormat.Tiff);
        // "BM" plus a plausible header: the DIB header size at offset 14 is one of the known versions.
        if (header.Length >= 18 && header.StartsWith("BM"u8) && IsBmpInfoHeaderSize(BitConverter.ToUInt32(header[14..18])))
            return Known(OutputFormat.Bmp);

        return DetectIsoBmff(header);
    }

    /// <summary>HEIC/HEIF/AVIF: an ISO-BMFF "ftyp" box with a known major or compatible brand.</summary>
    private static DetectedFormat? DetectIsoBmff(ReadOnlySpan<byte> header)
    {
        if (header.Length < 16 || !header[4..8].SequenceEqual("ftyp"u8))
            return null;

        var boxSize = Math.Min(header.Length, (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3]);
        var brands = new List<string> { Brand(header, 8) };
        // Compatible brands follow the major brand (4 bytes) and minor version (4 bytes).
        for (var offset = 16; offset + 4 <= boxSize; offset += 4)
            brands.Add(Brand(header, offset));

        if (brands.Any(AvifBrands.Contains))
            return Known(OutputFormat.Avif);
        if (brands.Any(HeicBrands.Contains))
            return Heic;
        return null;
    }

    private static DetectedFormat Known(OutputFormat format) =>
        new(format.ToMagick(), format.MimeType(), format.FileExtension(), format);

    private static bool IsBmpInfoHeaderSize(uint size) => size is 12 or 16 or 40 or 52 or 56 or 64 or 108 or 124;

    private static string Brand(ReadOnlySpan<byte> header, int offset) =>
        System.Text.Encoding.ASCII.GetString(header.Slice(offset, 4));
}
