using ImageCompressor.EntityFramework;
using MassTransit;

namespace ImageCompressor.Processing.Consumers;

/// <summary>
/// Endpoint of a short consumer that changes an image status: MassTransit's Entity Framework consumer outbox wraps
/// it in a transaction of <see cref="ApplicationContext"/>, so the status update (the repository uses the same
/// scoped context) and the messages it publishes or sends are committed together. Messages reach RabbitMQ only
/// after the commit; the inbox (<c>InboxState</c>) skips a message that was already consumed.
/// Keep these consumers fast: the transaction is open for the whole consumer.
/// </summary>
internal abstract class OutboxConsumerDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<TConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        // Database or broker hiccups; after the last attempt the message faults (see ProcessImageFaultConsumer).
        endpointConfigurator.UseMessageRetry(retry =>
            retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)));
        endpointConfigurator.UseEntityFrameworkOutbox<ApplicationContext>(context);
    }
}
