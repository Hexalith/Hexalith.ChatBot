namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationReviewState(
    bool IsLoading,
    bool IsSubmitting,
    AssociationReviewModel? Review,
    string? SelectedCandidateId,
    string DecisionNote,
    string CorrectionRationale,
    string? ErrorCode,
    string? ValidationErrorCode,
    AssociationReviewErrorScope ErrorScope = AssociationReviewErrorScope.None,
    string? PendingDecisionCode = null,
    AssociationOperationIdentity? LastAcceptedOperation = null)
{
    /// <summary>Identifies a refused round without retaining its actionable review or any competing receipt.</summary>
    internal (string AssociationId, string IntakeId, long Revision, string Code, bool WasConfirmation)? RefusedDecision { get; init; }

    /// <summary>Indicates that a newer authorized read replaced a conflicting decision round.</summary>
    internal bool RefreshedAfterConflict { get; init; }

    /// <summary>Gets the exact load action that established the current route.</summary>
    internal LoadAssociationReviewAction? CurrentLoad { get; init; }

    /// <summary>
    /// Gets the circuit's failure number. Every recorded load, decision or correction failure advances it, so a
    /// failure that repeats the previous code after a retry is still announced and focused as a new attempt.
    /// </summary>
    public long FailureActivation { get; init; }

    public AssociationCandidateModel? SelectedCandidate
        => Review?.Candidates.FirstOrDefault(candidate => string.Equals(candidate.ProjectId, SelectedCandidateId, StringComparison.Ordinal));

    /// <summary>Gets a value indicating whether a decision is awaiting explicit confirmation.</summary>
    public bool HasPendingDecision => !string.IsNullOrWhiteSpace(PendingDecisionCode);
}
