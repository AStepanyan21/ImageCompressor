using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ImageCompressor.Core.Video;
using ImageCompressor.Hubs;
using ImageCompressor.Models.Response;
using ImageCompressor.Tests.Core.Video;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.Tests.Integration;

/// <summary>Tests that need a processed video run the real ffmpeg (see <see cref="FfmpegFactAttribute"/>).</summary>
[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "Integration")]
public class VideoEndpointsTests(IntegrationTestFixture fixture)
{
    private static readonly TimeSpan ProcessingTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Looks like MP4 by its signature only.</summary>
    private static readonly byte[] FakeMp4 = [0, 0, 0, 32, .. "ftypisom"u8, .. new byte[200]];

    private static async Task<byte[]> CreateClipAsync(string size = "640x360", double seconds = 2)
    {
        var path = Path.Combine(Path.GetTempPath(), $"clip-{Guid.NewGuid():N}.mp4");
        try
        {
            var result = await ProcessRunner.RunAsync("ffmpeg",
            [
                "-v", "error", "-f", "lavfi",
                "-i", FormattableString.Invariant($"testsrc2=size={size}:rate=25:duration={seconds}"),
                "-c:v", "libx264", "-preset", "ultrafast", "-crf", "5", "-pix_fmt", "yuv420p", path
            ], _ => { }, CancellationToken.None);
            Assert.True(result.ExitCode == 0, result.Error);
            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient client, byte[] content, params (string Name, string Value)[] fields) =>
        client.PostAsync("/api/video/compress", ApiTestHelpers.ImageForm(content, "clip.mp4", "video/mp4", fields));

    private static async Task<ProcessedVideoResponseData> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<ProcessedVideoResponseData>(ApiTestHelpers.Json)
        ?? throw new InvalidOperationException("Empty response body");

    private static async Task<ProcessedVideoResponseData> UploadAsync(
        HttpClient client, byte[] content, params (string Name, string Value)[] fields)
    {
        var response = await PostAsync(client, content, fields);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return await ReadAsync(response);
    }

    private static async Task<ProcessedVideoResponseData> WaitAsync(
        HttpClient client, uint id, Func<ProcessedVideoResponseData, bool>? until = null)
    {
        until ??= video => video.Status is "Completed" or "Failed";
        using var timeout = new CancellationTokenSource(ProcessingTimeout);
        while (true)
        {
            var video = await ReadAsync(await client.GetAsync($"/api/video/{id}", timeout.Token));
            if (until(video))
                return video;
            await Task.Delay(100, timeout.Token);
        }
    }

    [FfmpegFact]
    public async Task Compress_IsProcessedInBackground_AndCanBePlayedWithSeeking()
    {
        var user = await fixture.CreateUserAsync();
        var original = await CreateClipAsync("1920x1080", 1);

        var accepted = await UploadAsync(user.Client, original, ("preset", "small"), ("maxResolution", "720"));
        Assert.Equal(("Pending", "small", (int?)720, (int?)null),
            (accepted.Status, accepted.Preset, accepted.MaxResolution, accepted.Progress));
        Assert.Null(accepted.Url);

        var video = await WaitAsync(user.Client, accepted.Id);
        Assert.True(video.Status == "Completed", video.ErrorMessage);
        Assert.Equal((100, "video/mp4"), (video.Progress, video.ResultContentType));
        Assert.Equal((1920, 1080, 1280, 720),
            (video.OriginalWidth, video.OriginalHeight, video.ResultWidth, video.ResultHeight));
        Assert.InRange(video.DurationSeconds!.Value, 0.9, 1.1);
        Assert.InRange(video.ResultSize, 1, original.Length - 1);

        var content = await user.Client.GetAsync(video.Url);
        var bytes = await content.Content.ReadAsByteArrayAsync();
        Assert.Equal("bytes", Assert.Single(content.Headers.AcceptRanges));
        Assert.Equal(video.ResultSize, bytes.Length);

        foreach (var (from, to) in new (long?, long?)[] { (0, 1), (1000, 1999), (video.ResultSize - 10, null), (null, 25) })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, video.Url);
            request.Headers.Range = new RangeHeaderValue(from, to);
            var partial = await user.Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
            var range = partial.Content.Headers.ContentRange!;
            Assert.Equal(video.ResultSize, range.Length);
            Assert.Equal(bytes[(int)range.From!..((int)range.To! + 1)], await partial.Content.ReadAsByteArrayAsync());
        }

        var download = await user.Client.GetAsync(video.DownloadUrl);
        Assert.Equal("clip-compressed.mp4", download.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(original, await user.Client.GetByteArrayAsync(video.OriginalDownloadUrl));
        Assert.Equal(video.Id, Assert.Single(
            (await user.Client.GetFromJsonAsync<List<ProcessedVideoResponseData>>("/api/video", ApiTestHelpers.Json))!).Id);
    }

    [FfmpegFact]
    public async Task DamagedVideo_Fails_WithAReason()
    {
        var user = await fixture.CreateUserAsync();
        var video = await WaitAsync(user.Client, (await UploadAsync(user.Client, FakeMp4)).Id);
        Assert.Equal(("Failed", "File is not a supported video"), (video.Status, video.ErrorMessage));
        Assert.Equal(HttpStatusCode.Conflict, (await user.Client.GetAsync($"/api/video/{video.Id}/content")).StatusCode);
    }

    [FfmpegFact]
    public async Task Owner_ReceivesUpdates()
    {
        var user = await fixture.CreateUserAsync();
        var server = fixture.Factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, ProcessingHub.Path.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = user.Cookie;
            })
            .Build();
        var completed = new TaskCompletionSource<ProcessedVideoResponseData>();
        connection.On<ProcessedVideoResponseData>(ProcessingHub.VideoUpdatedMethod, video =>
        {
            if (video.Status == "Completed")
                completed.TrySetResult(video);
        });
        await connection.StartAsync();

        var accepted = await UploadAsync(user.Client, await CreateClipAsync());

        Assert.Equal(accepted.Id, (await completed.Task.WaitAsync(ProcessingTimeout)).Id);
    }

    [FfmpegFact]
    public async Task Delete_DuringProcessing_StopsIt_AndTheNextVideoIsProcessed()
    {
        // Its own API with a slow encoder, so that the video is certainly still in processing.
        await using var api = await fixture.StartApiAsync(new Dictionary<string, string?>
        {
            ["Ffmpeg:EncoderSpeed"] = "veryslow",
            ["Ffmpeg:Threads"] = "1",
            ["Worker:VideoProgressInterval"] = "00:00:00.2",
            // Its own queues too: the main instance would take the messages otherwise.
            ["RabbitMq:VirtualHost"] = await fixture.CreateVirtualHostAsync()
        }, database: "video_delete");
        var user = await fixture.CreateUserAsync(api);

        var slow = await UploadAsync(user.Client, await CreateClipAsync("1920x1080", 40));
        await WaitAsync(user.Client, slow.Id, video => video.Progress is not null);
        var keys = await fixture.QueryDbAsync(db => db.ProcessedVideos.Select(v => v.OriginalStorageKey).ToListAsync(), api);
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/video/{slow.Id}")).StatusCode);

        // Only one video is processed at a time, so this one waits until the first is really stopped.
        var next = await UploadAsync(user.Client, await CreateClipAsync("320x180", 0.4));
        Assert.Equal("Completed", (await WaitAsync(user.Client, next.Id)).Status);

        Assert.Equal(HttpStatusCode.NotFound, (await user.Client.GetAsync($"/api/video/{slow.Id}")).StatusCode);
        Assert.False(await fixture.ObjectExistsAsync(Assert.Single(keys)));
    }

    [Fact]
    public async Task Compress_RejectsBadRequests()
    {
        var user = await fixture.CreateUserAsync();

        await AssertBadRequest(await PostAsync(user.Client, ApiTestHelpers.CreateImage()), "File is not a supported video");
        await AssertBadRequest(await PostAsync(user.Client, []), "File is empty");
        await AssertBadRequest(await PostAsync(user.Client, FakeMp4, ("preset", "best")), "Unsupported preset");
        await AssertBadRequest(await PostAsync(user.Client, FakeMp4, ("maxResolution", "480")), "Unsupported resolution");
        Assert.Equal("[]", await user.Client.GetStringAsync("/api/video"));

        static async Task AssertBadRequest(HttpResponseMessage response, string message)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.StartsWith(message, await response.ReadErrorMessageAsync());
        }
    }

    [Fact]
    public async Task OtherUsers_CannotAccessAVideo()
    {
        var owner = await fixture.CreateUserAsync();
        var stranger = await fixture.CreateUserAsync();
        var video = await UploadAsync(owner.Client, FakeMp4);

        foreach (var path in new[] { "", "/content", "/original" })
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/video/{video.Id}{path}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.DeleteAsync($"/api/video/{video.Id}")).StatusCode);
        Assert.Equal("[]", await stranger.Client.GetStringAsync("/api/video"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/video")).StatusCode);
    }
}
