using System.Buffers.Binary;
using System.IO.Compression;
using ImageCompressor.Core.Services;
using ImageCompressor.Exceptions;
using ImageMagick;

namespace ImageCompressor.Tests.Core;

public class ImageCompressionServiceTests
{
    private ImageCompressionService CreateService() => new();

    /// <summary>Random noise compresses poorly, so a quality change is clearly visible in the output size.</summary>
    private static MagickImage CreateNoisyImage(uint width = 64, uint height = 64)
    {
        var pixels = new byte[width * height * 3];
        new Random(42).NextBytes(pixels);
        var image = new MagickImage();
        image.ReadPixels(pixels, new PixelReadSettings(width, height, StorageType.Char, PixelMapping.RGB));
        return image;
    }

    private static byte[] Encode(MagickImage image, MagickFormat format, uint quality = 90, Action<MagickImage>? configure = null)
    {
        using var copy = (MagickImage)image.Clone();
        copy.Format = format;
        copy.Quality = quality;
        configure?.Invoke(copy);
        return copy.ToByteArray();
    }

    /// <summary>Output format by signature, checked independently of the service's own detector.</summary>
    private static MagickFormat DetectFormat(byte[] data) => new MagickImageInfo(data).Format;

    private sealed record Compressed(CompressionResult Result, byte[] Data)
    {
        public string ContentType => Result.ContentType;
        public string FileExtension => Result.FileExtension;
        public long OriginalSize => Result.OriginalSize;
    }

    private async Task<Compressed> CompressAsync(
        byte[] bytes,
        int quality = CompressionQuality.Default,
        OutputFormat? target = null)
    {
        using var input = new MemoryStream(bytes);
        using var output = new MemoryStream();
        var result = await CreateService().CompressAsync(input, output, new CompressionOptions(quality, target));
        Assert.Equal(output.Length, result.CompressedSize);
        return new Compressed(result, output.ToArray());
    }

    private static byte[] AnimatedGif(int frameCount = 3)
    {
        using var frames = new MagickImageCollection();
        MagickColor[] colors = [MagickColors.Red, MagickColors.Green, MagickColors.Blue, MagickColors.Yellow];
        for (var i = 0; i < frameCount; i++)
        {
            var frame = new MagickImage(colors[i % colors.Length], 16, 16) { AnimationDelay = 10 };
            frames.Add(frame);
        }
        return frames.ToByteArray(MagickFormat.Gif);
    }

    [Fact]
    public async Task CompressAsync_Jpeg_KeepsJpegFormatAndReducesSize()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Jpeg, quality: 100);

        var result = await CompressAsync(original, quality: 50);

        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal(".jpg", result.FileExtension);
        Assert.Equal(original.Length, result.OriginalSize);
        Assert.True(result.Data.Length < original.Length);
        Assert.Equal(MagickFormat.Jpeg, DetectFormat(result.Data));
    }

    [Fact]
    public async Task CompressAsync_Png_KeepsPngFormat()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Png);

        var result = await CompressAsync(original);

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(".png", result.FileExtension);
        Assert.Equal(MagickFormat.Png, DetectFormat(result.Data));
    }

    [Fact]
    public async Task CompressAsync_PngBelowMaxQuality_ReducesToPalette()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Png);

        var result = await CompressAsync(original, quality: 10);

        using var compressed = new MagickImage(result.Data);
        Assert.True(compressed.TotalColors <= ImageCompressionService.PaletteSize(10));
        Assert.True(result.Data.Length < original.Length);
    }

    [Fact]
    public async Task CompressAsync_Webp_KeepsWebpFormat()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.WebP, quality: 100,
            configure: img => img.Settings.SetDefine(MagickFormat.WebP, "lossless", true));

        var result = await CompressAsync(original);

        Assert.Equal("image/webp", result.ContentType);
        Assert.Equal(".webp", result.FileExtension);
        Assert.Equal(MagickFormat.WebP, DetectFormat(result.Data));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(75)]
    [InlineData(100)]
    public async Task CompressAsync_NeverReturnsLargerFileThanOriginal(int quality)
    {
        using var image = CreateNoisyImage();
        // Already heavily compressed: re-encoding at high quality would make it bigger.
        var original = Encode(image, MagickFormat.Jpeg, quality: 10);

        var result = await CompressAsync(original, quality);

        Assert.True(result.Data.Length <= original.Length);
    }

    [Fact]
    public async Task CompressAsync_RemovesExifMetadata()
    {
        using var image = CreateNoisyImage();
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCamera");
        image.SetProfile(exif);
        var original = Encode(image, MagickFormat.Jpeg, quality: 100);
        Assert.NotNull(new MagickImage(original).GetExifProfile());

        var result = await CompressAsync(original, quality: 50);

        using var compressed = new MagickImage(result.Data);
        Assert.Null(compressed.GetExifProfile());
    }

    [Fact]
    public async Task CompressAsync_AppliesExifOrientation()
    {
        using var image = CreateNoisyImage(40, 20);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)6); // rotate 90° clockwise to display
        image.SetProfile(exif);
        // ImageMagick writes the orientation attribute into EXIF, so it has to be set too.
        image.Orientation = ImageMagick.Orientation.RightTop;
        var original = Encode(image, MagickFormat.Jpeg, quality: 100);
        Assert.Equal((ushort)6, new MagickImage(original).GetExifProfile()?.GetValue(ExifTag.Orientation)?.Value);

        var result = await CompressAsync(original, quality: 50);

        using var compressed = new MagickImage(result.Data);
        Assert.Equal(20u, compressed.Width);
        Assert.Equal(40u, compressed.Height);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-5)]
    public async Task CompressAsync_QualityOutOfRange_ThrowsBadRequest(int quality)
    {
        using var image = CreateNoisyImage(4, 4);
        var original = Encode(image, MagickFormat.Png);

        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CompressAsync(original, quality));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task CompressAsync_InvalidImage_ThrowsBadRequest()
    {
        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CompressAsync([0x00, 0x01, 0x02, 0x03]));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task CompressAsync_TruncatedImage_ThrowsBadRequest()
    {
        using var image = CreateNoisyImage();
        var png = Encode(image, MagickFormat.Png);

        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CompressAsync(png[..40]));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task CompressAsync_EmptyStream_ThrowsBadRequest()
    {
        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CompressAsync([]));
        Assert.Equal(400, ex.StatusCode);
    }

    [Theory]
    [InlineData(OutputFormat.Jpeg, MagickFormat.Jpeg)]
    [InlineData(OutputFormat.Png, MagickFormat.Png)]
    [InlineData(OutputFormat.Webp, MagickFormat.WebP)]
    [InlineData(OutputFormat.Gif, MagickFormat.Gif)]
    [InlineData(OutputFormat.Bmp, MagickFormat.Bmp)]
    [InlineData(OutputFormat.Tiff, MagickFormat.Tiff)]
    [InlineData(OutputFormat.Avif, MagickFormat.Avif)]
    public async Task CompressAsync_ConvertsToRequestedFormat(OutputFormat target, MagickFormat expected)
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Jpeg);

        var result = await CompressAsync(original, target: target);

        Assert.Equal(target.MimeType(), result.ContentType);
        Assert.Equal(target.FileExtension(), result.FileExtension);
        Assert.Equal(target, ImageFormatDetector.Detect(result.Data)?.OutputFormat);
        using var decoded = new MagickImage(result.Data, new MagickReadSettings { Format = expected });
        Assert.Equal(64u, decoded.Width);
    }

    [Fact]
    public async Task CompressAsync_ConversionMayBeLargerThanOriginal()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Jpeg, quality: 10);

        var result = await CompressAsync(original, target: OutputFormat.Bmp);

        // Still BMP: the "never larger" fallback only applies when the format is kept.
        Assert.Equal(OutputFormat.Bmp, ImageFormatDetector.Detect(result.Data)?.OutputFormat);
        Assert.True(result.Data.Length > original.Length);
    }

    [Fact]
    public async Task CompressAsync_LosslessConversion_KeepsPixels()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Png);

        var result = await CompressAsync(original, quality: CompressionQuality.Max, target: OutputFormat.Webp);

        using var expected = new MagickImage(original);
        using var actual = new MagickImage(result.Data);
        Assert.Equal(0, expected.Compare(actual, ErrorMetric.Absolute));
    }

    [Fact]
    public async Task CompressAsync_TransparentToJpeg_FlattensOnWhite()
    {
        using var image = new MagickImage(MagickColors.Transparent, 8, 8);
        var original = Encode(image, MagickFormat.Png);

        var result = await CompressAsync(original, quality: 100, target: OutputFormat.Jpeg);

        using var converted = new MagickImage(result.Data);
        var pixel = converted.GetPixels().GetPixel(4, 4).ToColor()!;
        Assert.True(pixel.R > 245 && pixel.G > 245 && pixel.B > 245, $"Expected white, got {pixel}");
    }

    [Fact]
    public async Task CompressAsync_AnimatedGif_KeepsAllFrames()
    {
        var original = AnimatedGif(frameCount: 3);

        var result = await CompressAsync(original, quality: 50, target: OutputFormat.Gif);

        using var frames = new MagickImageCollection(result.Data);
        Assert.Equal(3, frames.Count);
    }

    [Fact]
    public async Task CompressAsync_AnimatedGifToPng_KeepsFirstFrame()
    {
        var original = AnimatedGif(frameCount: 3);

        var result = await CompressAsync(original, target: OutputFormat.Png);

        using var frames = new MagickImageCollection(result.Data);
        Assert.Single(frames);
        var pixel = frames[0].GetPixels().GetPixel(8, 8).ToColor()!;
        Assert.True(pixel.R > 200 && pixel.G < 50 && pixel.B < 50, $"Expected the red first frame, got {pixel}");
    }

    [Fact]
    public async Task CompressAsync_ToAvif_ProducesAvif()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, MagickFormat.Png);

        var result = await CompressAsync(original, target: OutputFormat.Avif);

        Assert.Equal("image/avif", result.ContentType);
        Assert.Equal(".avif", result.FileExtension);
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(result.Data, 4, 4));
        using var decoded = new MagickImage(result.Data, new MagickReadSettings { Format = MagickFormat.Avif });
        Assert.Equal(64u, decoded.Width);
    }

    [Fact]
    public async Task CompressAsync_AvifInput_ConvertsToPng()
    {
        using var image = CreateNoisyImage();
        var avif = Encode(image, MagickFormat.Avif);

        var result = await CompressAsync(avif, target: OutputFormat.Png);

        Assert.Equal("image/png", result.ContentType);
        using var decoded = new MagickImage(result.Data);
        Assert.Equal(64u, decoded.Width);
    }

    /// <summary>64x48 HEIC produced by macOS <c>sips</c> (ImageMagick builds usually cannot encode HEIC).</summary>
    private static byte[] HeicSample() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.heic"));

    [Fact]
    public async Task IdentifyAsync_Heic_ReturnsHeicInfo()
    {
        using var input = new MemoryStream(HeicSample());

        var info = await CreateService().IdentifyAsync(input);

        Assert.Equal(new ImageFileInfo("image/heic", ".heic", 64, 48), info);
    }

    [Fact]
    public async Task CompressAsync_HeicInputWithoutTarget_BecomesJpeg()
    {
        var result = await CompressAsync(HeicSample());

        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal(".jpg", result.FileExtension);
        Assert.Equal(MagickFormat.Jpeg, DetectFormat(result.Data));
        using var decoded = new MagickImage(result.Data);
        Assert.Equal(64u, decoded.Width);
    }

    [Fact]
    public async Task CompressAsync_HeicToWebp_Works()
    {
        var result = await CompressAsync(HeicSample(), target: OutputFormat.Webp);

        Assert.Equal(MagickFormat.WebP, DetectFormat(result.Data));
    }

    [Theory]
    [InlineData(MagickFormat.Png, "image/png", ".png")]
    [InlineData(MagickFormat.Jpeg, "image/jpeg", ".jpg")]
    [InlineData(MagickFormat.Gif, "image/gif", ".gif")]
    [InlineData(MagickFormat.Bmp, "image/bmp", ".bmp")]
    [InlineData(MagickFormat.Tiff, "image/tiff", ".tiff")]
    [InlineData(MagickFormat.WebP, "image/webp", ".webp")]
    [InlineData(MagickFormat.Avif, "image/avif", ".avif")]
    public async Task IdentifyAsync_ReturnsFormatAndDimensions(MagickFormat format, string contentType, string extension)
    {
        using var image = CreateNoisyImage(30, 20);
        using var input = new MemoryStream(Encode(image, format));

        var info = await CreateService().IdentifyAsync(input);

        Assert.Equal(new ImageFileInfo(contentType, extension, 30, 20), info);
        Assert.Equal(0, input.Position);
    }

    [Fact]
    public async Task IdentifyAsync_TooManyPixels_ThrowsBadRequest()
    {
        // 10001 x 10000 > 100 MP; only the header is read, so the huge image is never decoded.
        using var input = new MemoryStream(BlankGrayscalePng(10_001, 10_000));

        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(input));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("megapixels", ex.Message);
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'/>")]
    [InlineData("%!PS-Adobe-3.0\n%%BoundingBox: 0 0 10 10\nshowpage\n")]
    [InlineData("push graphic-context\nviewbox 0 0 10 10\npop graphic-context\n")]
    [InlineData("P1\n2 2\n0 1 1 0\n")]
    public async Task IdentifyAsync_FormatsOutsideTheAllowListAreRejected(string content)
    {
        using var input = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(content));

        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(input));
        Assert.Equal(400, ex.StatusCode);
    }

    [Theory]
    [InlineData("jpg", OutputFormat.Jpeg)]
    [InlineData("JPEG", OutputFormat.Jpeg)]
    [InlineData(" webp ", OutputFormat.Webp)]
    [InlineData("tif", OutputFormat.Tiff)]
    [InlineData("avif", OutputFormat.Avif)]
    public void OutputFormats_TryParse_AcceptsKnownNames(string value, OutputFormat expected)
    {
        Assert.True(OutputFormats.TryParse(value, out var format));
        Assert.Equal(expected, format);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("heic")]
    [InlineData("svg")]
    public void OutputFormats_TryParse_RejectsUnknownNames(string? value)
    {
        Assert.False(OutputFormats.TryParse(value, out _));
    }

    /// <summary>
    /// Builds a valid 8-bit grayscale PNG by hand: all-zero rows compress to almost nothing, so a 100+ MP file
    /// stays small and the test does not need to allocate the pixels.
    /// </summary>
    private static byte[] BlankGrayscalePng(int width, int height)
    {
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth; color type 0 (grayscale), default compression/filter/interlace
        WriteChunk(png, "IHDR", ihdr);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[width + 1]; // filter byte + pixels, all zero
            for (var y = 0; y < height; y++)
                zlib.Write(row);
        }
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);
        var typeAndData = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        stream.Write(typeAndData);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, Crc32(typeAndData));
        stream.Write(buffer);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
