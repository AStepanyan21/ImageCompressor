using ImageCompressor.Storage;

namespace ImageCompressor.Tests.Storage;

public class StorageKeysTests
{
    [Fact]
    public void Keys_HaveTheFolderOfTheirKindAndOwner()
    {
        Assert.Matches("^originals/7/[0-9a-f]{32}\\.png$", StorageKeys.OriginalImage(7, ".png"));
        Assert.Matches("^compressed/7/[0-9a-f]{32}\\.png$", StorageKeys.CompressedImage(7, ".png"));
        Assert.Matches("^converted/7/[0-9a-f]{32}\\.webp$", StorageKeys.ConvertedImage(7, ".webp"));
        Assert.Matches("^videos/originals/7/[0-9a-f]{32}\\.mov$", StorageKeys.OriginalVideo(7, ".mov"));
        Assert.Matches("^videos/compressed/7/[0-9a-f]{32}\\.mp4$", StorageKeys.CompressedVideo(7, ".mp4"));
    }

    [Fact]
    public void Keys_AreUnique() =>
        Assert.NotEqual(StorageKeys.OriginalImage(7, ".png"), StorageKeys.OriginalImage(7, ".png"));
}
