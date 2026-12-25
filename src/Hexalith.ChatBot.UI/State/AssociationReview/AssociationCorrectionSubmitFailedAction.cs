using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationCorrectionSubmitFailedAction(string ErrorCode)
{
    /// <summary>Gets the review load that was active when the submission started.</summary>
    internal LoadAssociationReviewAction? OriginatingLoad { get; init; }

    /// <summary>An HTTP conflict requires a new read even if the body could not be decoded.</summary>
    internal bool IsConflict { get; init; }

    /// <summary>A pending competitor may release the slot. Its outcome is unknown until a fresh read.</summary>
    internal bool RequiresCurrentRead => IsConflict || ErrorCode == ChatBotMessageCodes.CanonicalExecutionUnavailable;

    /// <summary>An uncertain active-route transport or timeout failure requires Refresh reconciliation before retry (F4).</summary>
    internal bool IsUncertainActiveOutcome => ErrorCode is ChatBotMessageCodes.DependencyDegraded
        or "dependency-degraded"
        or "dispatch-unavailable"
        or "timeout";

    /// <summary>Whether the failure is an authority denial that must immediately clear private review state (F1).</summary>
    internal bool IsAuthorityDenial => ErrorCode is ChatBotMessageCodes.AuthorizationDenied
        or ChatBotMessageCodes.AuthenticationDenied
        or "authorization_denied"
        or "authorization-denied"
        or "not-authorized"
        or "target-unauthorized"
        or "tenant-mismatch"
        or "forbidden";

    /// <summary>Whether the gateway definitively refused the correction before submission.</summary>
    internal bool IsDefinitiveRefusal => IsAuthorityDenial
        || ErrorCode is ChatBotMessageCodes.CommandContractInvalid or ChatBotMessageCodes.AuditUnavailable;
}
