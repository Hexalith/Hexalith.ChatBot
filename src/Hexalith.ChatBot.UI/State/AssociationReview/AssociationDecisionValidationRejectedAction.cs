namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationDecisionValidationRejectedAction(string ValidationErrorCode)
{
    /// <summary>Gets the review load that was active when the submission started.</summary>
    internal LoadAssociationReviewAction? OriginatingLoad { get; init; }

    /// <summary>Gets a value indicating whether the UI validation summary should receive focus for this rejection.</summary>
    internal bool FocusSummary { get; init; }
}
