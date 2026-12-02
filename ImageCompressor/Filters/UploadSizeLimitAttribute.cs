using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ImageCompressor.Filters;

/// <summary>
/// Rejects requests whose Content-Length exceeds the limit with 413 and the usual <c>{ message }</c> body
/// before the multipart body is read. Without it Kestrel's limit surfaces as a generic form-binding 400.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UploadSizeLimitAttribute(long maxRequestBytes, string message) : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.HttpContext.Request.ContentLength > maxRequestBytes)
        {
            context.Result = new ObjectResult(new { message })
            {
                StatusCode = StatusCodes.Status413PayloadTooLarge
            };
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
