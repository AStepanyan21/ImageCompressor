using ImageCompressor.Core.Services;
using ImageCompressor.Core.Video;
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

    /// <summary>Needs the ffmpeg and ffprobe executables; the host binds <see cref="FfmpegOptions"/>.</summary>
    public static IServiceCollection AddVideoCompressionService(this IServiceCollection services)
    {
        services.AddOptions<FfmpegOptions>();
        services.TryAddScoped<IVideoCompressionService, VideoCompressionService>();
        return services;
    }
}