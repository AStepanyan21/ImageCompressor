using ImageCompressor.Consumers;
using ImageCompressor.EntityFramework.Outbox;
using ImageCompressor.Messaging;
using ImageCompressor.Processing;
using MassTransit;

namespace ImageCompressor.Extensions;

internal static class MessagingExtensions
{
    /// <summary>
    /// The API's side of the bus: commands through the outbox, status events for SignalR and, with
    /// <c>Worker:Enabled=true</c> (default), the processing itself. Set it to <c>false</c> when
    /// ImageCompressor.Worker runs as a separate process.
    /// </summary>
    public static IServiceCollection AddApiMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var processingEnabled = configuration.IsMediaProcessingEnabled();
        if (processingEnabled)
        {
            services.AddMediaProcessing(configuration);
        }

        return services.AddMessaging(
            configuration,
            x =>
            {
                // Commands from uploads go through the transactional outbox.
                x.AddTransactionalOutbox();
                x.AddConsumer<ImageStatusChangedConsumer>().ExcludeFromConfigureEndpoints();
                x.AddConsumer<VideoStatusChangedConsumer>().ExcludeFromConfigureEndpoints();
                if (processingEnabled)
                {
                    x.AddMediaProcessingConsumers();
                }
            },
            (context, cfg) =>
            {
                // Auto-deleted queue per API instance: every instance receives every status event and notifies
                // the SignalR connections it holds.
                cfg.ReceiveEndpoint(new TemporaryEndpointDefinition("image-status"), endpoint =>
                {
                    endpoint.ConfigureConsumer<ImageStatusChangedConsumer>(context);
                });
                cfg.ReceiveEndpoint(new TemporaryEndpointDefinition("video-status"), endpoint =>
                {
                    endpoint.ConfigureConsumer<VideoStatusChangedConsumer>(context);
                });
            });
    }
}
