namespace ImageCompressor.Storage;

/// <summary>
/// Object keys of everything the app stores. Each call returns a new unique key; client file names are never part of
/// it. Keys are saved in the database, so changing a folder here only affects new objects.
/// </summary>
public static class StorageKeys
{
    public static string OriginalImage(uint userId, string extension) => Create("originals", userId, extension);

    public static string CompressedImage(uint userId, string extension) => Create("compressed", userId, extension);

    public static string ConvertedImage(uint userId, string extension) => Create("converted", userId, extension);

    public static string OriginalVideo(uint userId, string extension) => Create("videos/originals", userId, extension);

    public static string CompressedVideo(uint userId, string extension) => Create("videos/compressed", userId, extension);

    /// <param name="folder">Folder of the kind of objects.</param>
    /// <param name="userId">Owner.</param>
    /// <param name="extension">With a leading dot, e.g. ".png".</param>
    private static string Create(string folder, uint userId, string extension) =>
        $"{folder}/{userId}/{Guid.NewGuid():N}{extension}";
}
