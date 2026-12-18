using Fluxor;

using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public static class AssociationReviewReducers
{
    [ReducerMethod]
    public static AssociationReviewState ReduceLoad(AssociationReviewState state, LoadAssociationReviewAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        // Clear everything that belonged to the association we are leaving. Keeping Review/SelectedCandidateId
        // would render the previous association's candidates, evidence, and lifecycle under the new id until
        // the fetch lands; keeping DecisionNote would submit a note authored for the previous association.
        bool sameAssociation = string.Equals(
            state.Review?.AssociationId ?? state.RefusedDecision?.AssociationId, action.AssociationId, StringComparison.Ordinal);

        return state with
        {
            IsLoading = true,
            IsSubmitting = false,
            CurrentLoad = action,
            RefusedDecision = sameAssociation ? state.RefusedDecision : null,
            RefreshedAfterConflict = false,
            Review = sameAssociation && state.RefusedDecision is null ? state.Review : null,
            SelectedCandidateId = sameAssociation ? state.SelectedCandidateId : null,
            DecisionNote = sameAssociation ? state.DecisionNote : string.Empty,
            CorrectionRationale = sameAssociation ? state.CorrectionRationale : string.Empty,
            PendingDecisionCode = null,
            LastAcceptedOperation = sameAssociation ? state.LastAcceptedOperation : null,
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
            ValidationErrorCode = null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceLoaded(AssociationReviewState state, AssociationReviewLoadedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        // A conflict can refer to an uncommitted reservation. Only a newer, authorized
        // read of this intake can replace a refused round, even after a manual refresh.
        if (state.RefusedDecision is { } refused &&
            (action.Review.AssociationId != refused.AssociationId || action.Review.IntakeId != refused.IntakeId ||
             action.Review.ExpectedRevision <= refused.Revision || action.Review.IsMailboxContextBlocked ||
             action.Review.ScoringPending))
        {
            // Rejecting all candidates does not rely on the stale selection. Keep the refusal
            // until a newer round arrives, including across repeated refreshes.
            bool canReject = state.IsLoading && refused.WasConfirmation && refused.Code == ChatBotMessageCodes.AssociationStaleEvidence &&
                action.Review.AssociationId == refused.AssociationId && action.Review.IntakeId == refused.IntakeId &&
                action.Review.ExpectedRevision == refused.Revision &&
                action.Review.MailboxAssociationContext?.State == Client.Generated.MailboxAssociationContextState.Current &&
                AssociationReviewActionPolicy.DisabledReason(action.Review, "reject-all", false, null).Length == 0;
            return state with
            {
                IsLoading = false,
                Review = canReject ? action.Review with { RejectOnly = true } : null,
                SelectedCandidateId = null,
                DecisionNote = string.Empty,
                ErrorCode = refused.Code,
                ErrorScope = AssociationReviewErrorScope.Submit,
                FailureActivation = state.FailureActivation + 1,
            };
        }

        return state with
        {
            IsLoading = false,
            Review = action.Review,
            RefreshedAfterConflict = state.RefusedDecision?.Code == ChatBotMessageCodes.IdempotencyConflictAssociationDecision,
            RefusedDecision = null,
            DecisionNote = action.Review.DecisionSlotId == state.Review?.DecisionSlotId ? state.DecisionNote : string.Empty,
            PendingDecisionCode = null,
            SelectedCandidateId = ReconcileSelection(action.Review, state.SelectedCandidateId),
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
            ValidationErrorCode = null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceFailed(AssociationReviewState state, AssociationReviewFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        return state with
        {
            IsLoading = false,
            ErrorCode = action.ErrorCode,
            ErrorScope = AssociationReviewErrorScope.Load,
            FailureActivation = state.FailureActivation + 1,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceSelected(AssociationReviewState state, SelectAssociationCandidateAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with { SelectedCandidateId = action.CandidateId, PendingDecisionCode = null, ValidationErrorCode = null };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceDecisionNote(AssociationReviewState state, UpdateAssociationDecisionNoteAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with
        {
            DecisionNote = action.DecisionNote,
            ValidationErrorCode = state.ValidationErrorCode == "decision-input-required" ? state.ValidationErrorCode : null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceCorrectionRationale(AssociationReviewState state, UpdateAssociationCorrectionRationaleAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with { CorrectionRationale = action.CorrectionRationale, ValidationErrorCode = null };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceDecisionRequested(AssociationReviewState state, RequestAssociationDecisionAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        if (state.IsLoading || state.IsSubmitting || state.RefusedDecision is not null &&
            (state.Review?.RejectOnly != true || action.DecisionCode != "reject-all"))
        {
            return state;
        }

        // Opening the confirmation must not start a submission. IsSubmitting stays false until the reviewer
        // confirms, so nothing durable is in flight while the confirmation is on screen.
        return state with
        {
            PendingDecisionCode = action.DecisionCode,
            RefreshedAfterConflict = false,
            ValidationErrorCode = null,
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
        };
    }

    [ReducerMethod(typeof(CancelAssociationDecisionAction))]
    public static AssociationReviewState ReduceDecisionCancelled(AssociationReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with { PendingDecisionCode = null, ValidationErrorCode = null };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceDecisionRejected(AssociationReviewState state, AssociationDecisionValidationRejectedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            PendingDecisionCode = action.ValidationErrorCode is "decision-input-required" or "association-review-note-too-long"
                ? state.PendingDecisionCode : null,
            ValidationErrorCode = action.ValidationErrorCode,
            FailureActivation = action.ValidationErrorCode == "decision-input-required"
                ? state.FailureActivation + 1 : state.FailureActivation,
        };
    }

    [ReducerMethod(typeof(ConfirmAssociationDecisionAction))]
    public static AssociationReviewState ReduceSubmitStarted(AssociationReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.RefusedDecision is not null && (state.Review?.RejectOnly != true || state.PendingDecisionCode != "reject-all"))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = true,
            ValidationErrorCode = null,
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
        };
    }

    [ReducerMethod(typeof(SubmitAssociationCorrectionAction))]
    public static AssociationReviewState ReduceCorrectionSubmitStarted(AssociationReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with
        {
            IsSubmitting = true,
            ValidationErrorCode = null,
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceSubmitted(AssociationReviewState state, AssociationDecisionSubmittedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        bool awaitingProjection = state.RefusedDecision is { } refused && action.Result.Review.ExpectedRevision <= refused.Revision;
        return state with
        {
            IsSubmitting = false,
            PendingDecisionCode = null,
            RefusedDecision = awaitingProjection ? state.RefusedDecision : null,
            Review = awaitingProjection ? null : action.Result.Review,
            SelectedCandidateId = awaitingProjection ? null : ReconcileSelection(action.Result.Review, state.SelectedCandidateId),

            // The note belonged to the decision that was just recorded. Carrying it forward would silently
            // reuse it on the next decision.
            DecisionNote = string.Empty,
            LastAcceptedOperation = new AssociationOperationIdentity(
                action.Result.CommandId,
                action.Result.CorrelationId,
                action.Result.TaskId,
                action.Result.LifecycleState),
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
            ValidationErrorCode = null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceSubmitFailed(AssociationReviewState state, AssociationDecisionSubmitFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        if (state.Review is { } review &&
            action.ErrorCode is ChatBotMessageCodes.AssociationStaleEvidence or ChatBotMessageCodes.IdempotencyConflictAssociationDecision)
        {
            state = state with
            {
                RefusedDecision = (review.AssociationId, review.IntakeId, review.ExpectedRevision, action.ErrorCode,
                    state.PendingDecisionCode == "choose-candidate"),
                Review = null,
                LastAcceptedOperation = null,
                RefreshedAfterConflict = false,
            };
        }

        return state with
        {
            IsSubmitting = false,
            PendingDecisionCode = null,
            ErrorCode = action.ErrorCode,
            ErrorScope = AssociationReviewErrorScope.Submit,
            FailureActivation = state.FailureActivation + 1,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceCorrectionRejected(AssociationReviewState state, AssociationCorrectionValidationRejectedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        return state with { IsSubmitting = false, ValidationErrorCode = action.ValidationErrorCode };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceCorrectionSubmitted(AssociationReviewState state, AssociationCorrectionSubmittedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            Review = action.Result.Review,
            SelectedCandidateId = ReconcileSelection(action.Result.Review, state.SelectedCandidateId),
            CorrectionRationale = string.Empty,
            LastAcceptedOperation = new AssociationOperationIdentity(
                action.Result.CommandId,
                action.Result.CorrelationId,
                action.Result.TaskId,
                action.Result.LifecycleState),
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
            ValidationErrorCode = null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceCorrectionFailed(AssociationReviewState state, AssociationCorrectionSubmitFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            ErrorCode = action.ErrorCode,
            ErrorScope = AssociationReviewErrorScope.Submit,
            FailureActivation = state.FailureActivation + 1,
        };
    }

    /// <summary>
    /// Keeps the reviewer's selection across a refresh when it is still offered, and drops it when it is not,
    /// so <see cref="AssociationReviewState.SelectedCandidate"/> can never resolve to null while
    /// <c>SelectedCandidateId</c> still names a candidate that disappeared. A single candidate is only
    /// auto-selected when it is actually decidable - auto-selecting an evidence-incomplete candidate would be
    /// the hidden auto-association the UX contract forbids.
    /// </summary>
    private static string? ReconcileSelection(AssociationReviewModel review, string? selectedCandidateId)
    {
        if (selectedCandidateId is { } existing
            && review.Candidates.Any(candidate => string.Equals(candidate.ProjectId, existing, StringComparison.Ordinal)))
        {
            return existing;
        }

        return review.Candidates is [{ RequiredEvidenceComplete: true } only]
            && review.DisabledActionReasonCodes.Count == 0
                ? only.ProjectId
                : null;
    }
}
