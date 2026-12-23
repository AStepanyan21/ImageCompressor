using System.Globalization;
using System.Text.Json;

namespace ImageCompressor.Core.Video;

/// <param name="VideoStream">Index of the video stream to encode.</param>
/// <param name="AudioStream">Index of the audio stream to encode; <c>null</c> for silent videos.</param>
/// <param name="Width">Width with the rotation applied.</param>
/// <param name="Height">Height with the rotation applied.</param>
internal sealed record VideoProbe(
    int VideoStream,
    int Width,
    int Height,
    TimeSpan? Duration,
    int? AudioStream,
    int AudioChannels)
{
    /// <summary>Reads <c>ffprobe -show_format -show_streams -of json</c>; <c>null</c> without a decodable video stream.</summary>
    public static VideoProbe? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("streams", out var streams))
            return null;

        JsonElement? video = null, audio = null;
        foreach (var stream in streams.EnumerateArray())
        {
            // FFmpeg reports no codec name for streams it cannot decode (e.g. spatial audio of recent iPhones).
            if (GetString(stream, "codec_name") is null or "none" or "unknown")
                continue;

            switch (GetString(stream, "codec_type"))
            {
                case "video" when video is null && !IsCoverArt(stream):
                    video = stream;
                    break;
                case "audio" when audio is null && GetInt(stream, "channels") > 0:
                    audio = stream;
                    break;
            }
        }

        if (video is not { } v)
            return null;

        var (width, height) = (GetInt(v, "width"), GetInt(v, "height"));
        if (width <= 0 || height <= 0)
            return null;
        if (IsSideways(v))
            (width, height) = (height, width);

        var duration = root.TryGetProperty("format", out var format) ? GetDuration(format) : null;
        return new VideoProbe(
            GetInt(v, "index"),
            width,
            height,
            duration ?? GetDuration(v),
            audio is { } a ? GetInt(a, "index") : null,
            audio is { } channels ? GetInt(channels, "channels") : 0);
    }

    private static bool IsCoverArt(JsonElement stream) =>
        stream.TryGetProperty("disposition", out var disposition) && GetInt(disposition, "attached_pic") == 1;

    private static bool IsSideways(JsonElement stream) =>
        stream.TryGetProperty("side_data_list", out var sideData)
        && sideData.EnumerateArray().Any(item => Math.Abs(GetInt(item, "rotation")) % 180 == 90);

    private static TimeSpan? GetDuration(JsonElement element) =>
        double.TryParse(GetString(element, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
        && seconds > 0 && seconds < TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds(seconds)
            : null;

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : 0;
}
