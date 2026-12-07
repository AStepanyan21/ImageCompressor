using System.Net;
using System.Net.Http.Json;
using System.Text;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.Models.Response;
using ImageMagick;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.Tests.Integration;

[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "Integration")]
public class ImageEndpointsTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task Compress_IsProcessedInBackground_AndServesResultAndOriginal()
    {
        var user = await fixture.CreateUserAsync();
        var original = ApiTestHelpers.CreateImage();

        var response = await user.Client.PostAsync("/api/image/compress",
            ApiTestHelpers.ImageForm(original, "photo.png", fields: ("quality", "60")));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.ReadImageAsync();
        Assert.Equal("Pending", accepted.Status);
        Assert.Equal("Compress", accepted.Operation);
        Assert.Equal(60, accepted.Quality);
        Assert.Equal(original.Length, accepted.OriginalSize);
        Assert.Null(accepted.Url);
        Assert.EndsWith($"/api/image/{accepted.Id}", response.Headers.Location!.ToString());

        var completed = await user.Client.WaitForProcessingAsync(accepted.Id);
        Assert.Equal("Completed", completed.Status);
        Assert.Equal("image/png", completed.ResultContentType);
        Assert.InRange(completed.ResultSize, 1, original.Length);
        Assert.NotNull(completed.ProcessedAt);

        var content = await user.Client.GetAsync(completed.Url);
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal("image/png", content.Content.Headers.ContentType!.MediaType);
        Assert.Equal(completed.ResultSize, (await content.Content.ReadAsByteArrayAsync()).Length);

        var download = await user.Client.GetAsync(completed.DownloadUrl);
        Assert.Equal("photo-compressed.png", download.Content.Headers.ContentDisposition!.FileNameStar);

        var stored = await user.Client.GetByteArrayAsync(completed.OriginalUrl);
        Assert.Equal(original, stored);
    }

    [Fact]
    public async Task Convert_ToLossyFormat_UsesDefaultQuality()
    {
        var user = await fixture.CreateUserAsync();

        var accepted = await user.Client.UploadAsync("convert", fields: ("format", "webp"));

        Assert.Equal("Convert", accepted.Operation);
        Assert.Equal("webp", accepted.TargetFormat);
        Assert.Equal(90, accepted.Quality);

        var completed = await user.Client.WaitForProcessingAsync(accepted.Id);
        Assert.Equal("Completed", completed.Status);
        Assert.Equal("image/webp", completed.ResultContentType);

        var bytes = await user.Client.GetByteArrayAsync(completed.Url);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(bytes, 8, 4));

        var download = await user.Client.GetAsync(completed.DownloadUrl);
        Assert.Equal("photo.webp", download.Content.Headers.ContentDisposition!.FileNameStar);
    }

    [Fact]
    public async Task Convert_ToLosslessFormat_IgnoresQuality()
    {
        var user = await fixture.CreateUserAsync();

        var accepted = await user.Client.UploadAsync("convert", fields: [("format", "bmp"), ("quality", "50")]);

        Assert.Null(accepted.Quality);
        var completed = await user.Client.WaitForProcessingAsync(accepted.Id);
        Assert.Equal("Completed", completed.Status);
        Assert.Equal("image/bmp", completed.ResultContentType);
    }

    [Theory]
    [InlineData(null, "Output format is required")]
    [InlineData("svg", "Unsupported output format")]
    [InlineData("png", "Image is already in PNG format")]
    public async Task Convert_InvalidFormat_Returns400(string? format, string expectedMessage)
    {
        var user = await fixture.CreateUserAsync();
        (string, string)[] fields = format is null ? [] : [("format", format)];

        var response = await user.Client.PostAsync("/api/image/convert",
            ApiTestHelpers.ImageForm(ApiTestHelpers.CreateImage(), fields: fields));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.StartsWith(expectedMessage, await response.ReadErrorMessageAsync());
        await AssertHistoryIsEmpty(user);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("101")]
    public async Task Compress_QualityOutOfRange_Returns400(string quality)
    {
        var user = await fixture.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/image/compress",
            ApiTestHelpers.ImageForm(ApiTestHelpers.CreateImage(), fields: ("quality", quality)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Quality must be between 1 and 100", await response.ReadErrorMessageAsync());
    }

    [Fact]
    public async Task Compress_NotAnImage_Returns400AndStoresNothing()
    {
        var user = await fixture.CreateUserAsync();
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"/>");

        var response = await user.Client.PostAsync("/api/image/compress",
            ApiTestHelpers.ImageForm(svg, "image.png", "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await response.ReadErrorMessageAsync()));
        await AssertHistoryIsEmpty(user);
    }

    [Fact]
    public async Task Compress_EmptyFile_Returns400()
    {
        var user = await fixture.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/image/compress", ApiTestHelpers.ImageForm([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("File is empty", await response.ReadErrorMessageAsync());
    }

    [Fact]
    public async Task ImageEndpoints_WithoutSession_Return401()
    {
        var client = fixture.CreateClient();

        var upload = await client.PostAsync("/api/image/compress", ApiTestHelpers.ImageForm(ApiTestHelpers.CreateImage()));
        var list = await client.GetAsync("/api/image");

        Assert.Equal(HttpStatusCode.Unauthorized, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task History_IsNewestFirst_AndFilteredByOperation()
    {
        var user = await fixture.CreateUserAsync();
        var compressed = await user.Client.UploadAsync("compress");
        var converted = await user.Client.UploadAsync("convert", fields: ("format", "jpeg"));

        var all = await user.Client.GetFromJsonAsync<ProcessedImageResponseData[]>("/api/image");
        var onlyCompress = await user.Client.GetFromJsonAsync<ProcessedImageResponseData[]>("/api/image?operation=compress");
        var onlyConvert = await user.Client.GetFromJsonAsync<ProcessedImageResponseData[]>("/api/image?operation=Convert");
        var unknown = await user.Client.GetAsync("/api/image?operation=resize");

        Assert.Equal([converted.Id, compressed.Id], all!.Select(image => image.Id));
        Assert.Equal(compressed.Id, Assert.Single(onlyCompress!).Id);
        Assert.Equal(converted.Id, Assert.Single(onlyConvert!).Id);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task OtherUsersImage_Returns404Everywhere()
    {
        var owner = await fixture.CreateUserAsync();
        var stranger = await fixture.CreateUserAsync();
        var image = await owner.Client.UploadAsync("compress");
        await owner.Client.WaitForProcessingAsync(image.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/image/{image.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/image/{image.Id}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/image/{image.Id}/original")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.DeleteAsync($"/api/image/{image.Id}")).StatusCode);
        Assert.Empty((await stranger.Client.GetFromJsonAsync<ProcessedImageResponseData[]>("/api/image"))!);

        // The owner still has it.
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync($"/api/image/{image.Id}")).StatusCode);
    }

    [Fact]
    public async Task Content_BeforeCompletion_Returns409()
    {
        var user = await fixture.CreateUserAsync();
        // A record nobody queued, so it stays Pending for as long as the test needs.
        var imageId = await fixture.QueryDbAsync(async db =>
        {
            var userId = await db.Users.Where(u => u.Username == user.Username).Select(u => u.UserId).SingleAsync();
            var image = new ProcessedImage
            {
                Operation = ImageOperation.Compress,
                OriginalFileName = "pending.png",
                OriginalContentType = "image/png",
                Status = ImageProcessingStatus.Pending,
                CreatedAt = DateTime.UtcNow,
                UserId = userId
            };
            db.ProcessedImages.Add(image);
            await db.SaveChangesAsync();
            return image.ProcessedImageId;
        });

        var content = await user.Client.GetAsync($"/api/image/{imageId}/content");
        var original = await user.Client.GetAsync($"/api/image/{imageId}/original");

        Assert.Equal(HttpStatusCode.Conflict, content.StatusCode);
        Assert.Equal("Image is not ready yet", await content.ReadErrorMessageAsync());
        Assert.Equal(HttpStatusCode.NotFound, original.StatusCode);
    }

    [Fact]
    public async Task Delete_RemovesRecordAndBothFiles()
    {
        var user = await fixture.CreateUserAsync();
        var image = await user.Client.UploadAsync("convert", ApiTestHelpers.CreateImage(MagickFormat.Jpeg),
            ("format", "png"));
        await user.Client.WaitForProcessingAsync(image.Id);
        var keys = await fixture.QueryDbAsync(db => db.ProcessedImages
            .Where(i => i.ProcessedImageId == image.Id)
            .Select(i => new { i.OriginalStorageKey, i.ResultStorageKey })
            .SingleAsync());
        Assert.True(await fixture.ObjectExistsAsync(keys.OriginalStorageKey!));
        Assert.True(await fixture.ObjectExistsAsync(keys.ResultStorageKey!));

        var response = await user.Client.DeleteAsync($"/api/image/{image.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.Client.GetAsync($"/api/image/{image.Id}")).StatusCode);
        Assert.False(await fixture.ObjectExistsAsync(keys.OriginalStorageKey!));
        Assert.False(await fixture.ObjectExistsAsync(keys.ResultStorageKey!));
    }

    [Fact]
    public async Task StorageKeys_AreGeneratedOnTheServer()
    {
        var user = await fixture.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/image/compress",
            ApiTestHelpers.ImageForm(ApiTestHelpers.CreateImage(), "../../etc/passwd.png"));
        var image = await response.ReadImageAsync();

        Assert.Equal("passwd.png", image.OriginalFileName);
        var key = await fixture.QueryDbAsync(db => db.ProcessedImages
            .Where(i => i.ProcessedImageId == image.Id).Select(i => i.OriginalStorageKey).SingleAsync());
        Assert.Matches(@"^originals/\d+/[0-9a-f]{32}\.png$", key);
    }

    private static async Task AssertHistoryIsEmpty(TestUser user) =>
        Assert.Empty((await user.Client.GetFromJsonAsync<ProcessedImageResponseData[]>("/api/image"))!);
}
