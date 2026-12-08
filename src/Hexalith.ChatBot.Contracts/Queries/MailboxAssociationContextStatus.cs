using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Safe status of a rebuildable projection for an authorized immutable mailbox source.</summary>
/// <param name="State">The current projection freshness state.</param>
/// <param name="SourceVersion">The authoritative capture version, or null when it cannot be verified.</param>
/// <param name="CorrelationId">The correlation identifier for this status read.</param>
/// <param name="NextSafeAction">The permitted next action for this state.</param>
public sealed record MailboxAssociationContextStatus(
    MailboxAssociationContextState State,
    long? SourceVersion,
    string CorrelationId,
    MailboxAssociationContextNextAction NextSafeAction)
{
    /// <summary>The routing reason used when source authority or freshness could not be verified.</summary>
    public const string UnavailableRoutingReason = "mailbox-association-context-unavailable";
}
