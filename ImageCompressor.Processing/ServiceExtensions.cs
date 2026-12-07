using ImageCompressor.Core;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Processing.Options;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ImageCompressor.Processing;

public static class ServiceExtensions
{
    /// <summary>Whether this host should run the image processing consumers (<c>Worker:Enabled</c>, default <c>true</c>).</summary>
    public static bool IsImageProcessingEnabled(this IConfiguration configuration) =>
        configuration.GetSection(WorkerOptions.SectionName).GetValue(nameof(WorkerOptions.Enabled), true);

    /// <summary>
    /// Registers what the image processing consumers need. Storage (<c>AddAwsStorage</c>) and the database
    /// (<c>AddDatabase</c>) must be registered by the host.
    /// </summary>
    public static IServiceCollection AddImageProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WorkerOptions>(configuration.GetSection(WorkerOptions.SectionName));
        services.AddCompressionService();
        return services;
    }

    /// <summary>
    /// Adds the image processing pipeline (see <see cref="ImageCompressor.Messaging.Contracts.QueueNames"/>) to the
    /// bus; use inside <c>AddMessaging</c> together with <c>AddImageOutbox</c>, which its status steps need.
    /// </summary>
    public static IBusRegistrationConfigurator AddImageProcessingConsumers(this IBusRegistrationConfigurator x)
    {
        x.AddConsumer<StartImageProcessingConsumer>(typeof(StartImageProcessingConsumerDefinition));
        x.AddConsumer<ProcessImageConsumer>(typeof(ProcessImageConsumerDefinition));
        x.AddConsumer<FinishImageProcessingConsumer>(typeof(FinishImageProcessingConsumerDefinition));
        x.AddConsumer<ProcessImageFaultConsumer>(typeof(ProcessImageFaultConsumerDefinition));
        return x;
    }
}
