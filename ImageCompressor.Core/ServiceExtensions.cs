using ImageCompressor.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ImageCompressor.Core;

public static class ServiceExtensions
{
    public static IServiceCollection AddCompressionService(this IServiceCollection services)
    {
        services.TryAddScoped<IImageCompressionService, ImageCompressionService>();
        return services;
    }
}