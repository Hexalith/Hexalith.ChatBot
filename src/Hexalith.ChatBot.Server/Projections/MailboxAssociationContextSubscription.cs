using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.EventStore.Client.Registration;
using Hexalith.EventStore.Client.Subscriptions;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Enrolls one explicitly bound tenant in the EventStore SDK subscriber. The product composition enrolls none.</summary>
internal static class MailboxAssociationContextSubscription
{
    /// <summary>The SDK callback path used by a dedicated mailbox association consumer.</summary>
    public const string Route = "/chatbot/mailbox-association-events";

    /// <summary>Supplies the already-admitted native binding to the SDK; this is not a configuration enable switch.</summary>
    public static void Register(WebApplicationBuilder builder, MailboxAssociationProjectionBinding binding)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(binding);
        if (builder.Environment.IsDevelopment() || builder.Services.Any(static item =>
            item.ServiceType == typeof(EventStoreDomainEventProcessor) || item.ServiceType == typeof(MailboxAssociationProjectionBinding)))
        {
            // The SDK allows missing CloudEvent metadata during Development and owns one subscription per host.
            throw new InvalidOperationException("The mailbox association consumer requires a dedicated, strict SDK subscription.");
        }

        _ = builder.Services.AddSingleton(binding);
        _ = builder.Services.AddEventStoreDomainEvents(typeof(MailboxMessageIntakeCaptured).Assembly, options =>
        {
            options.PubSubName = binding.PubSubName;
            options.TopicName = binding.Topic;
            options.SubscriptionRoute = Route;
            options.MarkerStateStoreName = binding.StoreName;
            options.PayloadAggregateIdPropertyName = nameof(MailboxMessageIntakeCaptured.IntakeId);
        }).AddDaprEventStoreDomainEventMarkerStore()
            .AddEventStoreDomainEventHandler<MailboxMessageIntakeCaptured, MailboxAssociationContextSubscriptionHandler>();
    }
}
