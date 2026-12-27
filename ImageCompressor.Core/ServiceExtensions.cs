using ImageCompressor.Core.Images;
using ImageCompressor.Core.Video;
using Microsoft.Extensions.Configuration;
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

    /// <summary>Needs the ffmpeg and ffprobe executables (section <see cref="FfmpegOptions.SectionName"/>).</summary>
    public static IServiceCollection AddVideoCompressionService(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<FfmpegOptions>(configuration.GetSection(FfmpegOptions.SectionName));
        services.TryAddScoped<IVideoCompressionService, VideoCompressionService>();
        return services;
    }
}