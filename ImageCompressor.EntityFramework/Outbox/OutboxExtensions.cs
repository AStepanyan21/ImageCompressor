using MassTransit;
using Microsoft.Extensions.DependencyInjection;

namespace ImageCompressor.EntityFramework.Outbox;

public static class OutboxExtensions
{
    /// <summary>
    /// Registers the MassTransit transactional outbox on <see cref="ApplicationContext"/>.
    /// <para>
    /// Bus outbox (the API): outside consumers,
    /// <see cref="ISendEndpointProvider"/> and <see cref="IPublishEndpoint"/> resolved from a DI scope write
    /// messages to the <c>OutboxMessage</c> table of that scope's context, so they are committed together with
    /// the data by <c>SaveChanges</c>. A background delivery service then sends them to RabbitMQ (several hosts
    /// may run it; <c>OutboxState</c> rows are locked while delivering).
    /// </para>
    /// <para>
    /// Consumer outbox (the worker's status steps): enabled per endpoint with <c>UseEntityFrameworkOutbox</c>;
    /// messages are tied to the consumed message in <c>InboxState</c>, which also skips duplicates.
    /// </para>
    /// Use inside <c>AddMessaging</c>.
    /// </summary>
    public static IBusRegistrationConfigurator AddTransactionalOutbox(this IBusRegistrationConfigurator x)
    {
        x.AddEntityFrameworkOutbox<ApplicationContext>(outbox =>
        {
            outbox.UsePostgres();
            outbox.UseBusOutbox();
            // Messages saved by this process are delivered right away; the delay only matters for messages
            // left by another process (e.g. one that stopped before delivering). It is also the default
            // inbox cleanup delay, overridden below.
            outbox.QueryDelay = TimeSpan.FromSeconds(10);
        });
        // Inbox rows are kept for the duplicate detection window (30 min), so sweeping them every few
        // minutes is enough. Registered after the outbox so it overrides the value set there.
        x.Configure<InboxCleanupServiceOptions>(options => options.QueryDelay = TimeSpan.FromMinutes(5));
        return x;
    }
}
