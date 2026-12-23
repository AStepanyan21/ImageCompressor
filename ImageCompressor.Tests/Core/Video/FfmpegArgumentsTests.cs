using ImageCompressor.Core.Video;

namespace ImageCompressor.Tests.Core.Video;

public class FfmpegArgumentsTests
{
    [Theory]
    [InlineData(3840, 2160, VideoResolution.P1080, 1920, 1080)]
    [InlineData(2160, 3840, VideoResolution.P1080, 1080, 1920)]
    [InlineData(1920, 1080, VideoResolution.P720, 1280, 720)]
    [InlineData(1920, 800, VideoResolution.P720, 1728, 720)]
    // Never upscaled.
    [InlineData(640, 360, VideoResolution.P1080, 640, 360)]
    [InlineData(1920, 1080, VideoResolution.Original, 1920, 1080)]
    // Always even.
    [InlineData(641, 361, VideoResolution.Original, 640, 360)]
    [InlineData(1, 1, VideoResolution.Original, 2, 2)]
    public void TargetSize(int width, int height, VideoResolution max, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), FfmpegArguments.TargetSize(width, height, max));

    [Fact]
    public void Input_IsLimitedToTheDetectedDemuxerAndLocalFiles()
    {
        var probe = new VideoProbe(0, 640, 360, null, null, 0);
        var encode = FfmpegArguments.Encode(
            "/tmp/in", "/tmp/out", VideoFormatDetector.Webm, probe, new VideoCompressionOptions(), new FfmpegOptions());

        foreach (var args in new[] { encode, FfmpegArguments.Probe("/tmp/in", VideoFormatDetector.Webm) })
            Assert.Contains("-protocol_whitelist file -f matroska -i file:/tmp/in", string.Join(' ', args));
    }

    [Fact]
    public void Probe_SkipsCoverArtAndUndecodableAudio_AndAppliesRotation()
    {
        var probe = VideoProbe.Parse("""
            {
              "streams": [
                { "index": 0, "codec_type": "video", "codec_name": "mjpeg", "width": 500, "height": 500, "disposition": { "attached_pic": 1 } },
                { "index": 1, "codec_type": "audio", "channels": 4 },
                { "index": 2, "codec_type": "video", "codec_name": "hevc", "width": 1920, "height": 1080, "side_data_list": [{ "rotation": -90 }] },
                { "index": 3, "codec_type": "audio", "codec_name": "aac", "channels": 2 }
              ],
              "format": { "duration": "12.500000" }
            }
            """);

        Assert.Equal(new VideoProbe(2, 1080, 1920, TimeSpan.FromSeconds(12.5), 3, 2), probe);
    }

    [Fact]
    public void Probe_WithoutVideo_IsNull() =>
        Assert.Null(VideoProbe.Parse("""{ "streams": [{ "index": 0, "codec_type": "audio", "codec_name": "aac", "channels": 2 }] }"""));
}
