namespace ImageCompressor.Tests.Core.Video;

/// <summary>A test that runs the real ffmpeg. Skipped when it is not installed, except in CI, where it must be.</summary>
public sealed class FfmpegFactAttribute : FactAttribute
{
    private static readonly bool IsAvailable = IsInPath("ffmpeg") && IsInPath("ffprobe");

    public FfmpegFactAttribute()
    {
        if (!IsAvailable && Environment.GetEnvironmentVariable("CI") is null)
            Skip = "ffmpeg and ffprobe are not in PATH";
    }

    private static bool IsInPath(string program)
    {
        var fileName = OperatingSystem.IsWindows() ? program + ".exe" : program;
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Any(directory => File.Exists(Path.Combine(directory, fileName)));
    }
}
