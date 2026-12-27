namespace ImageCompressor.Services;

internal static class FileNames
{
    private const int MaxLength = 255;

    /// <summary>The client's file name without a path, for display and downloads only (never a storage key).</summary>
    public static string Sanitize(string? fileName, string fallback)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
            name = fallback;

        return name.Length > MaxLength ? name[..MaxLength] : name;
    }
}
