using ImageCompressor.Core.Services;
using ImageCompressor.Exceptions;
using ImageMagick;
using ExifProfile = SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifProfile;
using ExifTag = SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace ImageCompressor.Tests.Core;

public class ImageCompressionServiceTests
{
    private ImageCompressionService CreateService() => new();

    /// <summary>Random noise compresses poorly, so a quality change is clearly visible in the output size.</summary>
    private static Image<Rgba32> CreateNoisyImage(int width = 64, int height = 64)
    {
        var random = new Random(42);
        var image = new Image<Rgba32>(width, height);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                foreach (ref var pixel in rows.GetRowSpan(y))
                {
                    pixel = new Rgba32((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                }
            }
        });
        return image;
    }

    private static byte[] Encode(Image image, ImageEncoder encoder)
    {
        using var ms = new MemoryStream();
        image.Save(ms, encoder);
        return ms.ToArray();
    }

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

    private static byte[] EncodeWithMagick(Image<Rgba32> image, MagickFormat format)
    {
        using var png = new MemoryStream(Encode(image, new PngEncoder()));
        using var magick = new MagickImage(png, new MagickReadSettings { Format = MagickFormat.Png });
        magick.Format = format;
        magick.Quality = 90;
        return magick.ToByteArray();
    }

    private static Image<Rgba32> CreateTransparentImage()
    {
        var image = new Image<Rgba32>(8, 8);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
                rows.GetRowSpan(y).Fill(new Rgba32(0, 0, 0, 0));
        });
        return image;
    }

    [Fact]
    public async Task CompressAsync_Jpeg_KeepsJpegFormatAndReducesSize()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new JpegEncoder { Quality = 100 });

        var result = await CompressAsync(original, quality: 50);

        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal(".jpg", result.FileExtension);
        Assert.Equal(original.Length, result.OriginalSize);
        Assert.True(result.Data.Length < original.Length);
        Assert.IsType<JpegFormat>(Image.DetectFormat(result.Data));
    }

    [Fact]
    public async Task CompressAsync_Png_KeepsPngFormat()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new PngEncoder());

        var result = await CompressAsync(original);

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(".png", result.FileExtension);
        Assert.IsType<PngFormat>(Image.DetectFormat(result.Data));
    }

    [Fact]
    public async Task CompressAsync_Webp_KeepsWebpFormat()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });

        var result = await CompressAsync(original);

        Assert.Equal("image/webp", result.ContentType);
        Assert.Equal(".webp", result.FileExtension);
        Assert.IsType<WebpFormat>(Image.DetectFormat(result.Data));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(75)]
    [InlineData(100)]
    public async Task CompressAsync_NeverReturnsLargerFileThanOriginal(int quality)
    {
        using var image = CreateNoisyImage();
        // Already heavily compressed: re-encoding at high quality would make it bigger.
        var original = Encode(image, new JpegEncoder { Quality = 10 });

        var result = await CompressAsync(original, quality);

        Assert.True(result.Data.Length <= original.Length);
    }

    [Fact]
    public async Task CompressAsync_RemovesExifMetadata()
    {
        using var image = CreateNoisyImage();
        // ImageSharp 4 rejects empty EXIF profiles, so fill it before assigning.
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCamera");
        image.Metadata.ExifProfile = exif;
        var original = Encode(image, new JpegEncoder { Quality = 100 });

        var result = await CompressAsync(original, quality: 50);

        using var compressed = Image.Load(result.Data);
        Assert.Null(compressed.Metadata.ExifProfile);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-5)]
    public async Task CompressAsync_QualityOutOfRange_ThrowsBadRequest(int quality)
    {
        using var image = CreateNoisyImage(4, 4);
        var original = Encode(image, new PngEncoder());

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
    public async Task CompressAsync_EmptyStream_ThrowsBadRequest()
    {
        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CompressAsync([]));
        Assert.Equal(400, ex.StatusCode);
    }

    [Theory]
    [InlineData(OutputFormat.Jpeg, typeof(JpegFormat))]
    [InlineData(OutputFormat.Png, typeof(PngFormat))]
    [InlineData(OutputFormat.Webp, typeof(WebpFormat))]
    [InlineData(OutputFormat.Gif, typeof(GifFormat))]
    [InlineData(OutputFormat.Bmp, typeof(SixLabors.ImageSharp.Formats.Bmp.BmpFormat))]
    [InlineData(OutputFormat.Tiff, typeof(SixLabors.ImageSharp.Formats.Tiff.TiffFormat))]
    public async Task CompressAsync_ConvertsToRequestedFormat(OutputFormat target, Type expectedFormat)
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new JpegEncoder { Quality = 90 });

        var result = await CompressAsync(original, target: target);

        Assert.Equal(target.MimeType(), result.ContentType);
        Assert.Equal(target.FileExtension(), result.FileExtension);
        Assert.IsType(expectedFormat, Image.DetectFormat(result.Data));
    }

    [Fact]
    public async Task CompressAsync_ConversionMayBeLargerThanOriginal()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new JpegEncoder { Quality = 10 });

        var result = await CompressAsync(original, target: OutputFormat.Bmp);

        // Still BMP: the "never larger" fallback only applies when the format is kept.
        Assert.IsType<SixLabors.ImageSharp.Formats.Bmp.BmpFormat>(Image.DetectFormat(result.Data));
        Assert.True(result.Data.Length > original.Length);
    }

    [Fact]
    public async Task CompressAsync_TransparentToJpeg_FlattensOnWhite()
    {
        using var image = CreateTransparentImage();
        var original = Encode(image, new PngEncoder());

        var result = await CompressAsync(original, quality: 100, target: OutputFormat.Jpeg);

        using var converted = Image.Load<Rgba32>(result.Data);
        var pixel = converted[4, 4];
        Assert.True(pixel.R > 245 && pixel.G > 245 && pixel.B > 245, $"Expected white, got {pixel}");
    }

    [Fact]
    public async Task CompressAsync_ToAvif_ProducesAvif()
    {
        using var image = CreateNoisyImage();
        var original = Encode(image, new PngEncoder());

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
        var avif = EncodeWithMagick(image, MagickFormat.Avif);

        var result = await CompressAsync(avif, target: OutputFormat.Png);

        Assert.Equal("image/png", result.ContentType);
        using var decoded = Image.Load(result.Data);
        Assert.Equal(64, decoded.Width);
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
        using var decoded = Image.Load(result.Data);
        Assert.IsType<JpegFormat>(decoded.Metadata.DecodedImageFormat);
        Assert.Equal(64, decoded.Width);
    }

    [Fact]
    public async Task CompressAsync_HeicToWebp_Works()
    {
        var result = await CompressAsync(HeicSample(), target: OutputFormat.Webp);

        Assert.IsType<WebpFormat>(Image.DetectFormat(result.Data));
    }

    [Fact]
    public async Task IdentifyAsync_ReturnsFormatAndDimensions()
    {
        using var image = CreateNoisyImage(30, 20);
        using var input = new MemoryStream(Encode(image, new PngEncoder()));

        var info = await CreateService().IdentifyAsync(input);

        Assert.Equal(new ImageFileInfo("image/png", ".png", 30, 20), info);
        Assert.Equal(0, input.Position);
    }

    [Fact]
    public async Task IdentifyAsync_TooManyPixels_ThrowsBadRequest()
    {
        // 10001 x 10000 > 100 MP; only the header is read, so the huge image is never decoded.
        using var image = new Image<SixLabors.ImageSharp.PixelFormats.L8>(10_001, 10_000);
        using var input = new MemoryStream(Encode(image, new PngEncoder { CompressionLevel = PngCompressionLevel.BestCompression }));

        var ex = await Assert.ThrowsAsync<BaseExceptions>(() => CreateService().IdentifyAsync(input));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("megapixels", ex.Message);
    }

    [Fact]
    public async Task IdentifyAsync_SvgIsRejected()
    {
        using var input = new MemoryStream("<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'/>"u8.ToArray());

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
}
