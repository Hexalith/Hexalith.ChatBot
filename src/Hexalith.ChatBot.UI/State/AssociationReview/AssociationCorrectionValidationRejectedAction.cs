namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationCorrectionValidationRejectedAction(string ValidationErrorCode)
{
    /// <summary>Gets the review load that was active when the submission started.</summary>
    internal LoadAssociationReviewAction? OriginatingLoad { get; init; }

    /// <summary>Requests deterministic focus on the linked validation summary when the rejection is displayed.</summary>
    internal bool FocusSummary { get; init; }
}
