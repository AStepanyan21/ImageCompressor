using ImageCompressor.Exceptions;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Options;
using MassTransit;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Processing.Consumers;

internal class CompressImageConsumerDefinition : ConsumerDefinition<CompressImageConsumer>
{
    public CompressImageConsumerDefinition(IOptions<WorkerOptions> options)
    {
        // Also bounds the RabbitMQ prefetch, so one worker does not grab messages it cannot process yet.
        EndpointName = QueueNames.CompressImage;
        ConcurrentMessageLimit = Math.Max(1, options.Value.ConcurrentMessageLimit);
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<CompressImageConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        // Transient failures (S3, DB, broker) are retried; after the last attempt the message goes to the
        // _error queue and CompressImageFaultConsumer marks the image as failed.
        endpointConfigurator.UseMessageRetry(retry =>
        {
            retry.Intervals(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2));
            retry.Ignore<BaseExceptions>();
        });
    }
}
