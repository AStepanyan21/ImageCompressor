using System.Diagnostics.CodeAnalysis;

namespace ImageCompressor.Core.Video;

/// <summary>Names of the presets in the API.</summary>
public static class VideoPresets
{
    private static readonly Dictionary<string, VideoPreset> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["high"] = VideoPreset.HighQuality,
        ["balanced"] = VideoPreset.Balanced,
        ["small"] = VideoPreset.SmallFile
    };

    public static string SupportedNames { get; } = string.Join(", ", ByName.Keys);

    public static bool TryParse([NotNullWhen(true)] string? name, out VideoPreset preset)
    {
        preset = VideoPreset.Balanced;
        return name is not null && ByName.TryGetValue(name, out preset);
    }

    public static string ToName(this VideoPreset preset) => ByName.First(pair => pair.Value == preset).Key;
}
