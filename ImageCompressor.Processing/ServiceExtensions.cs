using ImageCompressor.Core;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Processing.Options;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ImageCompressor.Processing;

public static class ServiceExtensions
{
    /// <summary>Whether this host should run the compression consumers (<c>Worker:Enabled</c>, default <c>true</c>).</summary>
    public static bool IsImageProcessingEnabled(this IConfiguration configuration) =>
        configuration.GetSection(WorkerOptions.SectionName).GetValue(nameof(WorkerOptions.Enabled), true);

    /// <summary>
    /// Registers what the compression consumers need. Storage (<c>AddAwsStorage</c>) and the database
    /// (<c>AddDatabase</c>) must be registered by the host.
    /// </summary>
    public static IServiceCollection AddImageProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WorkerOptions>(configuration.GetSection(WorkerOptions.SectionName));
        services.AddCompressionService();
        return services;
    }

    /// <summary>Adds the compression consumers to the bus; use inside <c>AddMessaging</c>.</summary>
    public static IBusRegistrationConfigurator AddImageProcessingConsumers(this IBusRegistrationConfigurator x)
    {
        x.AddConsumer<CompressImageConsumer>(typeof(CompressImageConsumerDefinition));
        x.AddConsumer<CompressImageFaultConsumer>();
        return x;
    }
}
