using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationDecisionSubmitFailedAction(string ErrorCode)
{
    /// <summary>Gets the review load that was active when the submission started.</summary>
    internal LoadAssociationReviewAction? OriginatingLoad { get; init; }

    /// <summary>A pending competitor may release the slot. Its outcome is unknown until a fresh read.</summary>
    internal bool RequiresCurrentRead => ErrorCode == ChatBotMessageCodes.CanonicalExecutionUnavailable;

    /// <summary>Whether the gateway definitively refused the decision before submission.</summary>
    internal bool IsDefinitiveRefusal => ErrorCode is ChatBotMessageCodes.AuthorizationDenied or ChatBotMessageCodes.AuthenticationDenied
        or ChatBotMessageCodes.CommandContractInvalid or ChatBotMessageCodes.AuditUnavailable;
}
