using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Applies an SDK-administered tenant topic delivery using only independently verified source bytes.</summary>
internal sealed class MailboxAssociationContextSubscriptionHandler(
    MailboxAssociationProjectionBinding binding,
    IEnumerable<IAsyncDomainProjectionHandler> projections) : IEventStoreDomainEventHandler<MailboxMessageIntakeCaptured>
{
    /// <inheritdoc/>
    public async Task HandleAsync(MailboxMessageIntakeCaptured @event, EventStoreDomainEventContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentNullException.ThrowIfNull(context);
        if (context.TenantId != binding.TenantId || context.Domain != MailboxAssociationProjectionBinding.Domain ||
            context.AggregateId != @event.IntakeId || !MailboxAssociationProjectionBinding.IsIntakeId(context.AggregateId))
        {
            throw new MailboxAssociationDeliveryRefusedException();
        }

        // The SDK fingerprint represents the actual transmitted bytes, not a reconstruction of @event.
        MailboxAssociationContextProjection projection = projections.OfType<MailboxAssociationContextProjection>().Single();
        DomainProjectionHandlerResult outcome = await projection.ProjectSubscribedAsync(context, cancellationToken).ConfigureAwait(false);
        if (outcome.Status is ProjectionDispatchStatus.Completed or ProjectionDispatchStatus.AlreadyCompleted) { return; }
        if (outcome.Status == ProjectionDispatchStatus.Failed || outcome.ReasonCode is "source-unavailable" or "projection-concurrency" or "projection-store-read-unavailable")
        {
            throw new MailboxAssociationDeliveryRefusedException();
        }

        // An unavailable store may have acknowledged a write too late. Keep the SDK's delivery fence in that case.
        throw new InvalidOperationException("mailbox-association-delivery-indeterminate");
    }
}
