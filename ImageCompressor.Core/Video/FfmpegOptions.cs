namespace ImageCompressor.Core.Video;

public class FfmpegOptions
{
    public const string SectionName = "Ffmpeg";

    /// <summary>Path of the ffmpeg executable, or its name when it is in PATH.</summary>
    public string FfmpegPath { get; set; } = "ffmpeg";

    /// <summary>Path of the ffprobe executable, or its name when it is in PATH.</summary>
    public string FfprobePath { get; set; } = "ffprobe";

    /// <summary>x264 speed preset: slower ones make smaller files of the same quality.</summary>
    public string EncoderSpeed { get; set; } = "medium";

    /// <summary>Encoder threads per video; 0 uses all CPU cores.</summary>
    public int Threads { get; set; }

    /// <summary>A video that takes longer than this fails.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromHours(6);
}
