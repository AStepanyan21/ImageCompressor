using ImageCompressor.Services;
using Microsoft.AspNetCore.Mvc;

namespace ImageCompressor.Extensions;

internal static class ApiExtensions
{
    /// <summary>
    /// Controllers and their services. Validation errors have the same <c>{ message }</c> shape as
    /// <see cref="Middleware.ExceptionMiddleware"/>, so the client has one error format.
    /// </summary>
    public static IServiceCollection AddApi(this IServiceCollection services)
    {
        services.AddMvc();
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var message = context.ModelState.Values
                    .SelectMany(entry => entry.Errors)
                    .Select(error => error.ErrorMessage)
                    .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error)) ?? "Invalid request";

                return new BadRequestObjectResult(new { message });
            };
        });
        services.AddScoped<IImageService, ImageService>();
        services.AddScoped<IVideoService, VideoService>();

        return services;
    }
}
