using System.Collections.Immutable;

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
    /// <summary>Gets a value indicating whether a background refresh is in flight while keeping the current review mounted.</summary>
    public bool IsRefreshing { get; init; }

    /// <summary>Guards on other routes in this circuit. Only the correction command ID survives alongside its round, never review data or drafts.</summary>
    internal ImmutableDictionary<string, AssociationReviewRound> OtherRounds { get; init; } =
        ImmutableDictionary<string, AssociationReviewRound>.Empty;

    /// <summary>Submitted round on the active route, if still awaiting an authorized successor.</summary>
    internal AssociationReviewRound? CurrentRound { get; init; }

    /// <summary>Identifies a refused round without retaining any competing receipt.</summary>
    internal AssociationReviewRound? RefusedDecision => CurrentRound is { Code: not null } ? CurrentRound : null;

    /// <summary>Identifies the consumed round until its successor is visible on the current route.</summary>
    internal AssociationReviewRound? AwaitingProjection => CurrentRound is { Code: null } ? CurrentRound : null;

    /// <summary>Indicates that a newer authorized read replaced a conflicting decision round.</summary>
    internal bool RefreshedAfterConflict { get; init; }

    /// <summary>Gets the exact load action that established the current route.</summary>
    internal LoadAssociationReviewAction? CurrentLoad { get; init; }

    /// <summary>
    /// Gets the circuit's failure number. Every recorded load, decision or correction failure advances it, so a
    /// failure that repeats the previous code after a retry is still announced and focused as a new attempt.
    /// </summary>
    public long FailureActivation { get; init; }

    /// <summary>The selected destination must remain authorized on the current revision.</summary>
    public string? SelectedCorrectionTargetId => SelectedCandidateId is { } target &&
        Review?.CorrectionTargetProjectIds.Contains(target, StringComparer.Ordinal) == true ? target : null;

    public AssociationCandidateModel? SelectedCandidate
        => Review?.Candidates.FirstOrDefault(candidate => string.Equals(candidate.ProjectId, SelectedCandidateId, StringComparison.Ordinal));

    /// <summary>Gets a value indicating whether a decision is awaiting explicit confirmation.</summary>
    public bool HasPendingDecision => !string.IsNullOrWhiteSpace(PendingDecisionCode);
}
