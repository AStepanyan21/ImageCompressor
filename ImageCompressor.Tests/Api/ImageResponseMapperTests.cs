using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Mapping;

namespace ImageCompressor.Tests.Api;

public class ImageResponseMapperTests
{
    private static ProcessedImage Image(ProcessingStatus status, string? storageKey, string? originalKey) => new()
    {
        ProcessedImageId = 9,
        Status = status,
        ResultStorageKey = storageKey,
        OriginalStorageKey = originalKey,
        ErrorMessage = "boom",
        CreatedAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Unspecified)
    };

    [Fact]
    public void Pending_HasNoResultUrls_ButLinksOriginal()
    {
        var response = Image(ProcessingStatus.Pending, null, "originals/1/a.png").ToResponse();

        Assert.Equal("Pending", response.Status);
        Assert.Null(response.Url);
        Assert.Null(response.DownloadUrl);
        Assert.Null(response.ErrorMessage);
        Assert.Equal("/api/image/9/original", response.OriginalUrl);
        Assert.Equal("/api/image/9/original?download=true", response.OriginalDownloadUrl);
        Assert.Equal(DateTimeKind.Utc, response.CreatedAt.Kind);
    }

    [Fact]
    public void Completed_LegacyImageWithoutOriginal()
    {
        var response = Image(ProcessingStatus.Completed, "compressed/1/a.png", null).ToResponse();

        Assert.Equal("/api/image/9/content", response.Url);
        Assert.Equal("/api/image/9/content?download=true", response.DownloadUrl);
        Assert.Null(response.OriginalUrl);
        Assert.Null(response.OriginalDownloadUrl);
    }

    [Theory]
    [InlineData(ImageOperation.Compress, "Compress")]
    [InlineData(ImageOperation.Convert, "Convert")]
    public void ExposesOperation(ImageOperation operation, string expected)
    {
        var image = Image(ProcessingStatus.Completed, "converted/1/a.webp", "originals/1/a.png");
        image.Operation = operation;

        Assert.Equal(expected, image.ToResponse().Operation);
    }

    [Fact]
    public void Failed_ExposesErrorMessage()
    {
        var response = Image(ProcessingStatus.Failed, null, "originals/1/a.png").ToResponse();

        Assert.Equal("Failed", response.Status);
        Assert.Equal("boom", response.ErrorMessage);
        Assert.Null(response.Url);
    }
}
