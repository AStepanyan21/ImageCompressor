namespace ImageCompressor.Core.Services;

/// <summary>Formats an image can be converted to.</summary>
public enum OutputFormat
{
    Jpeg,
    Png,
    Webp,
    Gif,
    Bmp,
    Tiff,
    Avif
}

public static class OutputFormats
{
    public static IReadOnlyList<OutputFormat> All { get; } = Enum.GetValues<OutputFormat>();

    /// <summary>Lower-case name used in the API, DB and messages, e.g. "webp".</summary>
    public static string ToName(this OutputFormat format) => format.ToString().ToLowerInvariant();

    /// <summary>Parses "jpeg"/"jpg", "png", "webp", "gif", "bmp", "tiff"/"tif", "avif" (case-insensitive).</summary>
    public static bool TryParse(string? value, out OutputFormat format)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "jpeg" or "jpg": format = OutputFormat.Jpeg; return true;
            case "png": format = OutputFormat.Png; return true;
            case "webp": format = OutputFormat.Webp; return true;
            case "gif": format = OutputFormat.Gif; return true;
            case "bmp": format = OutputFormat.Bmp; return true;
            case "tiff" or "tif": format = OutputFormat.Tiff; return true;
            case "avif": format = OutputFormat.Avif; return true;
            default: format = default; return false;
        }
    }

    public static string MimeType(this OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => "image/jpeg",
        OutputFormat.Png => "image/png",
        OutputFormat.Webp => "image/webp",
        OutputFormat.Gif => "image/gif",
        OutputFormat.Bmp => "image/bmp",
        OutputFormat.Tiff => "image/tiff",
        OutputFormat.Avif => "image/avif",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };

    internal static ImageMagick.MagickFormat ToMagick(this OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => ImageMagick.MagickFormat.Jpeg,
        OutputFormat.Png => ImageMagick.MagickFormat.Png,
        OutputFormat.Webp => ImageMagick.MagickFormat.WebP,
        OutputFormat.Gif => ImageMagick.MagickFormat.Gif,
        OutputFormat.Bmp => ImageMagick.MagickFormat.Bmp,
        OutputFormat.Tiff => ImageMagick.MagickFormat.Tiff,
        OutputFormat.Avif => ImageMagick.MagickFormat.Avif,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };

    public static string FileExtension(this OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => ".jpg",
        OutputFormat.Tiff => ".tiff",
        _ => "." + format.ToName()
    };

    /// <summary>
    /// Formats whose encoder takes a quality setting. Others are written losslessly when encoded at
    /// <see cref="CompressionQuality.Max"/> (PNG/GIF keep all colors up to the 256-color GIF limit).
    /// </summary>
    public static bool IsLossy(this OutputFormat format) =>
        format is OutputFormat.Jpeg or OutputFormat.Webp or OutputFormat.Avif;

    /// <summary>Formats without an alpha channel: transparent areas are flattened onto white.</summary>
    internal static bool SupportsTransparency(this OutputFormat format) =>
        format is not (OutputFormat.Jpeg or OutputFormat.Bmp);

    /// <summary>Formats that keep all frames of an animation; others keep only the first frame.</summary>
    internal static bool SupportsAnimation(this OutputFormat format) =>
        format is OutputFormat.Gif or OutputFormat.Webp;
}
