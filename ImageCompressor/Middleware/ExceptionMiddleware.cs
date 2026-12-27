using ImageCompressor.Exceptions;

namespace ImageCompressor.Middleware;

public class ExceptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
        try
        {
            await next(httpContext);
        }

        catch (ApiException ex)
        {
            await HandleExceptionAsync(httpContext, ex.Message, ex.StatusCode);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, string message, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(new { message });
    }
}