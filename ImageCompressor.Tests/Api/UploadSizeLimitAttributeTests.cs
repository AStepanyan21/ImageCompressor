using ImageCompressor.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace ImageCompressor.Tests.Api;

public class UploadSizeLimitAttributeTests
{
    private static ResourceExecutingContext Context(long? contentLength)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentLength = contentLength;
        return new ResourceExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), [], []);
    }

    [Fact]
    public void RejectsTooLargeRequestWith413()
    {
        var context = Context(101);

        new UploadSizeLimitAttribute(100, "too big").OnResourceExecuting(context);

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(413, result.StatusCode);
        Assert.Equal("too big", result.Value!.GetType().GetProperty("message")!.GetValue(result.Value));
    }

    [Theory]
    [InlineData(100L)]
    [InlineData(null)]
    public void AllowsRequestsWithinLimitOrWithoutLength(long? length)
    {
        var context = Context(length);

        new UploadSizeLimitAttribute(100, "too big").OnResourceExecuting(context);

        Assert.Null(context.Result);
    }
}
