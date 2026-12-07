using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ImageCompressor.Models.Response;
using ImageMagick;

namespace ImageCompressor.Tests.Integration;

internal static class ApiTestHelpers
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly TimeSpan ProcessingTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The <c>name=value</c> part of the auth cookie set by the response, if any.</summary>
    public static string? GetAuthCookie(HttpResponseMessage response) =>
        GetSetCookieHeaders(response)
            .Where(header => header.StartsWith(IntegrationTestFixture.CookieName + "=", StringComparison.Ordinal))
            .Select(header => header.Split(';')[0])
            .FirstOrDefault();

    public static IEnumerable<string> GetSetCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];

    /// <summary>A small PNG with a gradient, so compression has real pixels to work with.</summary>
    public static byte[] CreateImage(MagickFormat format = MagickFormat.Png, uint size = 64)
    {
        using var image = new MagickImage("gradient:red-blue", new MagickReadSettings { Width = size, Height = size });
        image.Format = format;
        return image.ToByteArray();
    }

    public static MultipartFormDataContent ImageForm(
        byte[] content,
        string fileName = "photo.png",
        string contentType = "image/png",
        params (string Name, string Value)[] fields)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        var form = new MultipartFormDataContent { { file, "file", fileName } };
        foreach (var (name, value) in fields)
            form.Add(new StringContent(value), name);
        return form;
    }

    public static async Task<ProcessedImageResponseData> ReadImageAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<ProcessedImageResponseData>(Json)
        ?? throw new InvalidOperationException("Empty response body");

    public static async Task<string?> ReadErrorMessageAsync(this HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
    }

    /// <summary>Uploads an image to compress or convert and checks it was accepted.</summary>
    public static async Task<ProcessedImageResponseData> UploadAsync(
        this HttpClient client,
        string operation,
        byte[]? content = null,
        params (string Name, string Value)[] fields)
    {
        var response = await client.PostAsync($"/api/image/{operation}", ImageForm(content ?? CreateImage(), fields: fields));
        if (response.StatusCode != System.Net.HttpStatusCode.Accepted)
            throw new InvalidOperationException(
                $"Upload returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.ReadImageAsync();
    }

    /// <summary>Polls the image until the background consumer finishes it (Completed or Failed).</summary>
    public static async Task<ProcessedImageResponseData> WaitForProcessingAsync(this HttpClient client, uint id)
    {
        using var timeout = new CancellationTokenSource(ProcessingTimeout);
        while (true)
        {
            var image = await client.GetFromJsonAsync<ProcessedImageResponseData>($"/api/image/{id}", Json, timeout.Token)
                        ?? throw new InvalidOperationException("Empty response body");
            if (image.Status is "Completed" or "Failed")
                return image;

            await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
        }
    }
}
