namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Minimal identity retained until an authorized read advances the review round.</summary>
/// <param name="AssociationId">Association route.</param>
/// <param name="IntakeId">Immutable intake on that route.</param>
/// <param name="Revision">Submitted revision.</param>
/// <param name="Code">Refusal code, or null while the submission or projection is pending.</param>
/// <param name="CanDismissAfterRefresh">Whether current authority can permit rejection after stale evidence.</param>
/// <param name="OriginatingLoad">Route identity to match a late refusal after navigation.</param>
/// <param name="RejectOnly">Whether a pending rejection was already restricted by stale evidence.</param>
/// <param name="CanResumeAfterRefresh">Whether a stale-evidence refusal on resume can recover on a fresh eligible deferred reload.</param>
/// <param name="CorrectionCommandId">Stable correction operation guarded until an authorized successor or definitive refusal.</param>
/// <param name="IsReprocess">Whether the submitted or refused decision is a terminal reprocess action that supersedes the current stream without advancing its revision.</param>
internal sealed record AssociationReviewRound(
    string AssociationId, string IntakeId, long Revision, string? Code = null, bool CanDismissAfterRefresh = false,
    LoadAssociationReviewAction? OriginatingLoad = null, bool RejectOnly = false, bool CanResumeAfterRefresh = false,
    string? CorrectionCommandId = null, bool IsReprocess = false)
{
    /// <summary>A pending read to resume only when local validation prevented a submission.</summary>
    internal LoadAssociationReviewAction? InterruptedRefresh { get; init; }

    /// <summary>A failure from <see cref="InterruptedRefresh"/> observed while local validation was pending.</summary>
    internal AssociationReviewFailedAction? InterruptedRefreshFailure { get; init; }

    /// <summary>A result from <see cref="InterruptedRefresh"/> observed while local validation was pending.</summary>
    internal AssociationReviewLoadedAction? InterruptedRefreshResult { get; init; }
}
