namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Minimal identity retained until an authorized read advances the review round.</summary>
/// <param name="AssociationId">Association route.</param>
/// <param name="IntakeId">Immutable intake on that route.</param>
/// <param name="Revision">Submitted revision.</param>
/// <param name="Code">Refusal code, or null while the submission or projection is pending.</param>
/// <param name="CanDismissAfterRefresh">Whether current authority can permit rejection after stale evidence.</param>
/// <param name="OriginatingLoad">Route identity to match a late refusal after navigation.</param>
/// <param name="RejectOnly">Whether a pending rejection was already restricted by stale evidence.</param>
internal sealed record AssociationReviewRound(
    string AssociationId, string IntakeId, long Revision, string? Code = null, bool CanDismissAfterRefresh = false,
    LoadAssociationReviewAction? OriginatingLoad = null, bool RejectOnly = false);
