using Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>Maps the trusted routing response, never a SignalR payload, into human-safe mailbox status.</summary>
internal static class MailboxAssociationReviewStatus
{
    /// <summary>Uses the authoritative point status or the routing response's content-free degraded marker.</summary>
    public static MailboxAssociationContextStatus? FromRouting(AssociationRoutingStatus routing)
    {
        ArgumentNullException.ThrowIfNull(routing);
        if (routing.MailboxAssociationContext is { } status) { return status; }
        return routing.RoutingReason == Contracts.Queries.MailboxAssociationContextStatus.UnavailableRoutingReason
            ? new MailboxAssociationContextStatus
            {
                State = MailboxAssociationContextState.Unavailable,
                CorrelationId = routing.CorrelationId,
                NextSafeAction = MailboxAssociationContextNextAction.RetryStatus,
            } : null;
    }
}
