using System.Text;

namespace ImageCompressor.Core.Video;

/// <param name="Demuxer">FFmpeg demuxer that must read this file.</param>
internal sealed record DetectedVideoFormat(string Demuxer, string ContentType, string FileExtension);

/// <summary>
/// Detects the container by its signature. FFmpeg is always given the demuxer explicitly and never auto-detects:
/// otherwise a playlist (HLS, concat, ...) could make it read other files or URLs.
/// </summary>
internal static class VideoFormatDetector
{
    private const int HeaderSize = 64;

    public static readonly DetectedVideoFormat Mp4 = new("mov", "video/mp4", ".mp4");
    public static readonly DetectedVideoFormat Mov = new("mov", "video/quicktime", ".mov");
    public static readonly DetectedVideoFormat Mkv = new("matroska", "video/x-matroska", ".mkv");
    public static readonly DetectedVideoFormat Webm = new("matroska", "video/webm", ".webm");

    /// <summary>Major brands of images and audio, which share the ISO-BMFF container with MP4.</summary>
    private static readonly HashSet<string> NonVideoBrands =
        ["avif", "avis", "heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs", "mif1", "msf1", "M4A ", "M4B "];

    /// <summary>First atoms of old QuickTime files, which have no "ftyp".</summary>
    private static readonly HashSet<string> QuickTimeAtoms = ["moov", "mdat", "wide", "free", "skip"];

    /// <summary>Reads the first bytes of <paramref name="input"/> and restores its position to the start.</summary>
    public static async Task<DetectedVideoFormat?> DetectAsync(Stream input, CancellationToken ct)
    {
        input.Position = 0;
        var header = new byte[HeaderSize];
        var read = await input.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, ct);
        input.Position = 0;
        return Detect(header.AsSpan(0, read));
    }

    internal static DetectedVideoFormat? Detect(ReadOnlySpan<byte> header)
    {
        // EBML; the document type ("webm" or "matroska") is stored within the first bytes.
        if (header.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
            return header.IndexOf("webm"u8) >= 0 ? Webm : Mkv;

        if (header.Length < 12)
            return null;

        var atom = Encoding.ASCII.GetString(header[4..8]);
        if (atom != "ftyp")
            return QuickTimeAtoms.Contains(atom) ? Mov : null;

        var brand = Encoding.ASCII.GetString(header[8..12]);
        if (NonVideoBrands.Contains(brand))
            return null;
        return brand == "qt  " ? Mov : Mp4;
    }
}
