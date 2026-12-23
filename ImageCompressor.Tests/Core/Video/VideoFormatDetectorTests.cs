using System.Text;
using ImageCompressor.Core.Video;

namespace ImageCompressor.Tests.Core.Video;

public class VideoFormatDetectorTests
{
    private static byte[] Atom(string type, string content = "") =>
        [0, 0, 0, 32, .. Encoding.ASCII.GetBytes(type + content.PadRight(24, '\0'))];

    private static byte[] Ebml(string documentType) =>
        [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x82, 0x84, .. Encoding.ASCII.GetBytes(documentType)];

    [Theory]
    [InlineData("isom")]
    [InlineData("mp42")]
    [InlineData("M4V ")]
    public void Detect_Mp4(string brand) =>
        Assert.Equal(VideoFormatDetector.Mp4, VideoFormatDetector.Detect(Atom("ftyp", brand)));

    [Fact]
    public void Detect_QuickTime()
    {
        Assert.Equal(VideoFormatDetector.Mov, VideoFormatDetector.Detect(Atom("ftyp", "qt  ")));
        Assert.Equal(VideoFormatDetector.Mov, VideoFormatDetector.Detect(Atom("moov")));
    }

    [Fact]
    public void Detect_MatroskaAndWebm()
    {
        Assert.Equal(VideoFormatDetector.Mkv, VideoFormatDetector.Detect(Ebml("matroska")));
        Assert.Equal(VideoFormatDetector.Webm, VideoFormatDetector.Detect(Ebml("webm")));
    }

    [Theory]
    [InlineData("heic")]
    [InlineData("avif")]
    [InlineData("M4A ")]
    public void Detect_IgnoresImagesAndAudio(string brand) =>
        Assert.Null(VideoFormatDetector.Detect(Atom("ftyp", brand)));

    [Theory]
    [InlineData("")]
    [InlineData("#EXTM3U\n#EXTINF:1,\nhttp://localhost/secret")]
    [InlineData("ffconcat version 1.0\nfile /etc/passwd")]
    public void Detect_IgnoresOtherFiles(string content) =>
        Assert.Null(VideoFormatDetector.Detect(Encoding.ASCII.GetBytes(content)));
}
