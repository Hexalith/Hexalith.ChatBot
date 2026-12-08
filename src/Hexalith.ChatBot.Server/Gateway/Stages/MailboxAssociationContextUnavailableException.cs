using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

/// <summary>Stops scoring before any effect and carries a typed status only when its disclosure was separately authorized.</summary>
internal sealed class MailboxAssociationContextUnavailableException(MailboxAssociationContextStatus? authorizedStatus)
    : InvalidOperationException(MailboxAssociationContextStatus.UnavailableRoutingReason)
{
    /// <summary>The independently authorized point result, never present for a machine or an unverified intake.</summary>
    public MailboxAssociationContextStatus? AuthorizedStatus { get; } = authorizedStatus;
}
