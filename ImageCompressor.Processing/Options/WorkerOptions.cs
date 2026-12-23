namespace ImageCompressor.Processing.Options;

public class WorkerOptions
{
    public const string SectionName = "Worker";

    /// <summary>Run image and video processing consumers in this process (the API hosts them as a background task when true).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// How many images are processed at the same time. Each one is decoded in memory
    /// (up to ~400 MB for a 100 MP image), so keep it low.
    /// </summary>
    public int ConcurrentMessageLimit { get; set; } = 2;

    /// <summary>
    /// How many videos are processed at the same time, apart from images. One FFmpeg already uses all CPU cores
    /// (see <c>Ffmpeg:Threads</c>).
    /// </summary>
    public int VideoConcurrentMessageLimit { get; set; } = 1;

    /// <summary>How often the progress of a video is saved, and how fast its deletion is noticed.</summary>
    public TimeSpan VideoProgressInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Directory for temporary original/result files; the system temp directory when empty.</summary>
    public string? TempDirectory { get; set; }
}
