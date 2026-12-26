using Fluxor;

using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public static class AssociationReviewReducers
{
    [ReducerMethod]
    public static AssociationReviewState ReduceLeave(AssociationReviewState state, LeaveAssociationReviewAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        var rounds = state.OtherRounds;
        if (state.IsSubmitting && state.CurrentRound?.CorrectionCommandId is null && state.PendingDecisionCode is { } pending && state.Review is { } submitted)
        {
            rounds = rounds.SetItem(submitted.AssociationId, new(submitted.AssociationId, submitted.IntakeId,
                submitted.ExpectedRevision, CanDismissAfterRefresh: pending is "choose-candidate" or "defer",
                OriginatingLoad: state.CurrentLoad, RejectOnly: submitted.RejectOnly,
                CanResumeAfterRefresh: pending == "resume", IsReprocess: pending == "reprocess"));
        }
        else if (state.CurrentRound is { } leaving)
        {
            rounds = rounds.SetItem(leaving.AssociationId, leaving);
        }

        return state with
        {
            IsLoading = false,
            IsRefreshing = false,
            IsSubmitting = false,
            CurrentLoad = null,
            CurrentRound = null,
            OtherRounds = rounds,
            RefreshedAfterConflict = false,
            Review = null,
            SelectedCandidateId = null,
            DecisionNote = string.Empty,
            CorrectionRationale = string.Empty,
            PendingDecisionCode = null,
            LastAcceptedOperation = null,
            ErrorCode = null,
            ErrorScope = AssociationReviewErrorScope.None,
            ValidationErrorCode = null,
        };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceLoad(AssociationReviewState state, LoadAssociationReviewAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        // Clear everything that belonged to the association we are leaving. Keeping Review/SelectedCandidateId
        // would render the previous association's candidates, evidence, and lifecycle under the new id until
        // the fetch lands; keeping DecisionNote would submit a note authored for the previous association.
        string route = action.AssociationId ?? string.Empty;
        bool sameIntake = string.Equals(state.CurrentLoad?.IntakeId, action.IntakeId, StringComparison.Ordinal);
        bool sameAssociation = (state.Review?.AssociationId ?? state.CurrentRound?.AssociationId) == route && sameIntake;

        if (action.PreserveContentWhileRefreshing && sameAssociation && !state.IsSubmitting &&
            state.RefusedDecision is null && state.Review is not null)
        {
            return state with
            {
                IsLoading = false,
                IsRefreshing = true,
                CurrentLoad = action,
                RefreshedAfterConflict = false,
                ErrorCode = null,
                ErrorScope = AssociationReviewErrorScope.None,
            };
        }

        var rounds = state.OtherRounds;
        if (state.IsSubmitting && state.CurrentRound?.CorrectionCommandId is null && state.PendingDecisionCode is { } pending && state.Review is { } submitted)
        {
            // The response belongs to the old load. Block the submitted round even if the
            // reviewer returns before that response, without carrying its form or receipt.
            rounds = rounds.SetItem(submitted.AssociationId, new(submitted.AssociationId, submitted.IntakeId,
                submitted.ExpectedRevision, CanDismissAfterRefresh: pending is "choose-candidate" or "defer",
                OriginatingLoad: state.CurrentLoad, RejectOnly: submitted.RejectOnly,
                CanResumeAfterRefresh: pending == "resume", IsReprocess: pending == "reprocess"));
            sameAssociation = false;
        }
        else if (!sameAssociation && state.CurrentRound is { } leaving)
        {
            rounds = rounds.SetItem(leaving.AssociationId, leaving);
        }

        return state with
        {
            IsLoading = true,
            IsRefreshing = false,
            IsSubmitting = false,
            CurrentLoad = action,
            CurrentRound = sameAssociation ? state.CurrentRound : rounds.GetValueOrDefault(route),
            OtherRounds = rounds.Remove(route),
            RefreshedAfterConflict = false,
            Review = sameAssociation && state.CurrentRound is null ? state.Review : null,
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
            if (state.IsSubmitting && state.CurrentRound is { InterruptedRefresh: { } interrupted } active &&
                ReferenceEquals(interrupted, load))
            {
                return state with
                {
                    CurrentRound = active with
                    {
                        InterruptedRefresh = null,
                        InterruptedRefreshResult = action,
                    },
                };
            }

            return state;
        }

        if (state.AwaitingProjection is { } consumed && !HasAdvanced(action.Review, consumed))
        {
            return state with { IsLoading = false, IsRefreshing = false };
        }

        // An unchanged projection cannot settle an uncertain correction. Only a fresh
        // authorized successor or a definitive refusal releases its operation identity.
        bool sameRoundRead = (state.IsLoading || state.IsRefreshing) && state.RefusedDecision is { } round &&
            action.Review.AssociationId == round.AssociationId && action.Review.IntakeId == round.IntakeId &&
            action.Review.ExpectedRevision == round.Revision &&
            action.Review.MailboxAssociationContext?.State == Client.Generated.MailboxAssociationContextState.Current &&
            !action.Review.ScoringPending && !action.Review.DisabledActionReasonCodes.Contains("not-authorized");
        bool canRecoverUncertainOutcome = sameRoundRead && state.RefusedDecision?.CorrectionCommandId is null &&
            IsUncertainOutcomeCode(state.RefusedDecision?.Code);
        bool canRecoverResume = sameRoundRead &&
            state.RefusedDecision is { CanResumeAfterRefresh: true, Code: ChatBotMessageCodes.AssociationStaleEvidence } &&
            action.Review.IsDeferred && action.Review.CanResume &&
            AssociationReviewActionPolicy.DisabledReason(action.Review, "resume", false, null).Length == 0;
        if (state.RefusedDecision is { } refused && !HasAdvanced(action.Review, refused) &&
            !canRecoverUncertainOutcome && !canRecoverResume)
        {
            // Rejecting all candidates does not rely on the stale selection. Keep the refusal
            // until a newer round arrives, including across repeated refreshes.
            bool canReject = sameRoundRead && refused.CanDismissAfterRefresh && refused.Code == ChatBotMessageCodes.AssociationStaleEvidence &&
                AssociationReviewActionPolicy.DisabledReason(action.Review, "reject-all", false, null).Length == 0;
            bool lockedCorrection = sameRoundRead && refused.CorrectionCommandId is not null &&
                IsUncertainOutcomeCode(refused.Code) && action.Review.CanCorrect;
            return state with
            {
                IsLoading = false,
                IsRefreshing = false,
                Review = canReject ? action.Review with { RejectOnly = true } : lockedCorrection ? action.Review : null,
                SelectedCandidateId = lockedCorrection ? ReconcileSelection(action.Review, state.SelectedCandidateId) : null,
                CorrectionRationale = lockedCorrection ? state.CorrectionRationale : string.Empty,
                DecisionNote = string.Empty,
                ErrorCode = refused.Code,
                ErrorScope = AssociationReviewErrorScope.Submit,
                FailureActivation = state.FailureActivation + 1,
            };
        }

        bool keepDraft = canRecoverUncertainOutcome ||
            action.Review.IntakeId == state.Review?.IntakeId &&
            action.Review.DecisionSlotId == state.Review?.DecisionSlotId;
        string? reconciledCandidateId = ReconcileSelection(action.Review, keepDraft ? state.SelectedCandidateId : null);
        AssociationCandidateModel? reconciledCandidate = action.Review.Candidates
            .FirstOrDefault(candidate => string.Equals(candidate.ProjectId, reconciledCandidateId, StringComparison.Ordinal));
        string? pendingDecision = state.IsRefreshing && keepDraft && state.PendingDecisionCode is { } existingPending &&
            AssociationReviewActionPolicy.DisabledReason(action.Review, existingPending, false, reconciledCandidate).Length == 0
                ? existingPending
                : null;
        return state with
        {
            IsLoading = false,
            IsRefreshing = false,
            Review = action.Review,
            CurrentRound = null,
            RefreshedAfterConflict = state.RefusedDecision?.Code is ChatBotMessageCodes.IdempotencyConflictAssociationDecision or ChatBotMessageCodes.IdempotencyConflictCorrection or ChatBotMessageCodes.IdempotencyConflictRetry ||
                state.RefusedDecision is { CorrectionCommandId: not null, Code: ChatBotMessageCodes.AssociationStaleEvidence or ChatBotMessageCodes.AssociationCorrectionStaleEvidence },
            DecisionNote = keepDraft ? state.DecisionNote : string.Empty,
            CorrectionRationale = keepDraft ? state.CorrectionRationale : string.Empty,
            PendingDecisionCode = pendingDecision,
            SelectedCandidateId = reconciledCandidateId,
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
            if (state.IsSubmitting && state.CurrentRound is { InterruptedRefresh: { } interrupted } active &&
                ReferenceEquals(interrupted, load))
            {
                return state with
                {
                    CurrentRound = active with
                    {
                        InterruptedRefresh = null,
                        InterruptedRefreshFailure = action,
                    },
                };
            }

            return state;
        }

        bool isAuthorityDenial = IsAuthorityDenialCode(action.ErrorCode);
        bool preserveAcceptedReceipt = state.AwaitingProjection is not null && !isAuthorityDenial;
        bool keepCorrectionDraft = IsUncertainOutcomeCode(action.ErrorCode) &&
            state.RefusedDecision is { CorrectionCommandId: not null } guard && IsUncertainOutcomeCode(guard.Code);
        return state with
        {
            IsLoading = false,
            IsRefreshing = false,
            Review = null,
            SelectedCandidateId = keepCorrectionDraft ? state.SelectedCandidateId : null,
            DecisionNote = string.Empty,
            CorrectionRationale = keepCorrectionDraft ? state.CorrectionRationale : string.Empty,
            PendingDecisionCode = null,
            LastAcceptedOperation = preserveAcceptedReceipt ? state.LastAcceptedOperation : null,
            CurrentRound = isAuthorityDenial ? null : state.CurrentRound,
            RefreshedAfterConflict = !isAuthorityDenial && state.RefreshedAfterConflict,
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
        return state.IsSubmitting ? state
            : state with { SelectedCandidateId = action.CandidateId, PendingDecisionCode = null, ValidationErrorCode = null };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceDecisionNote(AssociationReviewState state, UpdateAssociationDecisionNoteAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state.IsSubmitting ? state : state with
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
        return state.IsSubmitting ? state : state with { CorrectionRationale = action.CorrectionRationale, ValidationErrorCode = null };
    }

    [ReducerMethod]
    public static AssociationReviewState ReduceDecisionRequested(AssociationReviewState state, RequestAssociationDecisionAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);

        if (state.IsLoading || state.IsSubmitting || state.Review is null || state.RefusedDecision is not null &&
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
        return state.IsSubmitting ? state : state with { PendingDecisionCode = null, ValidationErrorCode = null };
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

        bool invalidField = action.ValidationErrorCode is "decision-input-required"
            or "candidate-required"
            or "association-review-note-invalid"
            or "association-review-note-too-long";
        return state with
        {
            IsSubmitting = false,
            PendingDecisionCode = invalidField ? state.PendingDecisionCode : null,
            ValidationErrorCode = action.ValidationErrorCode,
            FailureActivation = invalidField || action.FocusSummary ? state.FailureActivation + 1 : state.FailureActivation,
        };
    }

    [ReducerMethod(typeof(ConfirmAssociationDecisionAction))]
    public static AssociationReviewState ReduceSubmitStarted(AssociationReviewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsSubmitting || state.Review is null ||
            state.RefusedDecision is not null && (state.Review.RejectOnly != true || state.PendingDecisionCode != "reject-all"))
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

    [ReducerMethod]
    public static AssociationReviewState ReduceCorrectionSubmitStarted(AssociationReviewState state, SubmitAssociationCorrectionAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (state.IsSubmitting || state.IsLoading || state.CurrentRound is not null || state.Review is not { } review)
        {
            return state;
        }

        // A preserved GET predates this submission. Give the submit response a distinct
        // identity on this route so that the late GET cannot restore a superseded review.
        var load = state.IsRefreshing && state.CurrentLoad is { } refresh
            ? refresh with { PreserveContentWhileRefreshing = false } : state.CurrentLoad;
        return state with
        {
            IsRefreshing = false,
            CurrentLoad = load,
            CurrentRound = new(review.AssociationId, review.IntakeId, review.ExpectedRevision,
                OriginatingLoad: load, CorrectionCommandId: action.CommandId)
            {
                InterruptedRefresh = state.IsRefreshing ? state.CurrentLoad : null,
            },
            PendingDecisionCode = null,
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

        if (state.Review is not { } submitted)
        {
            return state;
        }

        var consumed = new AssociationReviewRound(submitted.AssociationId, submitted.IntakeId, submitted.ExpectedRevision,
            IsReprocess: state.PendingDecisionCode == "reprocess");
        bool awaitingProjection = !HasAdvanced(action.Result.Review, consumed);
        return state with
        {
            IsSubmitting = false,
            PendingDecisionCode = null,
            CurrentRound = awaitingProjection ? consumed : null,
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
        bool refused = action.RequiresCurrentRead
            || action.IsUncertainActiveOutcome
            || action.ErrorCode is ChatBotMessageCodes.AssociationStaleEvidence
                or ChatBotMessageCodes.IdempotencyConflictAssociationDecision
                or ChatBotMessageCodes.IdempotencyConflictRetry;
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            // A late refusal can refine only its own pending guard. Never move a receipt,
            // error banner or actionable candidates to the new route.
            if (!refused && !action.IsDefinitiveRefusal) { return state; }
            AssociationReviewRound? AfterRefusal(AssociationReviewRound pending)
            {
                if (pending.RejectOnly && action.ErrorCode is not (ChatBotMessageCodes.IdempotencyConflictAssociationDecision or ChatBotMessageCodes.IdempotencyConflictRetry))
                {
                    return pending with
                    {
                        Code = ChatBotMessageCodes.AssociationStaleEvidence,
                        CanDismissAfterRefresh = true,
                        OriginatingLoad = null,
                    };
                }

                return refused ? pending with { Code = action.ErrorCode, OriginatingLoad = null } : null;
            }

            if (state.CurrentRound is { } active && ReferenceEquals(active.OriginatingLoad, load))
            {
                return state with { CurrentRound = AfterRefusal(active) };
            }
            if (!string.IsNullOrWhiteSpace(load.AssociationId) &&
                state.OtherRounds.TryGetValue(load.AssociationId, out var other) && ReferenceEquals(other.OriginatingLoad, load))
            {
                return state with
                {
                    OtherRounds = AfterRefusal(other) is { } guard
                        ? state.OtherRounds.SetItem(load.AssociationId, guard)
                        : state.OtherRounds.Remove(load.AssociationId),
                };
            }
            return state;
        }

        if (action.IsAuthorityDenial)
        {
            return state with
            {
                IsSubmitting = false,
                IsRefreshing = false,
                Review = null,
                SelectedCandidateId = null,
                DecisionNote = string.Empty,
                CorrectionRationale = string.Empty,
                PendingDecisionCode = null,
                LastAcceptedOperation = null,
                CurrentRound = null,
                RefreshedAfterConflict = false,
                ErrorCode = action.ErrorCode,
                ErrorScope = AssociationReviewErrorScope.Submit,
                FailureActivation = state.FailureActivation + 1,
            };
        }

        bool lockActiveRound = refused || action.IsUncertainActiveOutcome;
        if (state.Review is { } review && lockActiveRound)
        {
            state = state with
            {
                CurrentRound = review.RejectOnly && action.ErrorCode is not (ChatBotMessageCodes.IdempotencyConflictAssociationDecision or ChatBotMessageCodes.IdempotencyConflictRetry)
                    ? state.CurrentRound
                    : new(review.AssociationId, review.IntakeId, review.ExpectedRevision, action.ErrorCode,
                        state.PendingDecisionCode is "choose-candidate" or "defer",
                        CanResumeAfterRefresh: state.PendingDecisionCode == "resume",
                        IsReprocess: state.PendingDecisionCode == "reprocess"),
                Review = null,
                SelectedCandidateId = null,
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

        bool focusableValidation = action.FocusSummary || action.ValidationErrorCode is
            "correction-target-required"
            or "correction-target-unchanged"
            or "correction-source-required"
            or "evidence-expired"
            or "stale-evidence"
            or "association-review-note-invalid"
            or "association-review-note-too-long";
        // No POST took place. Its earlier background read still governs access to the draft.
        AssociationReviewRound? activeRound = state.IsSubmitting && ReferenceEquals(state.CurrentRound?.OriginatingLoad, state.CurrentLoad)
            ? state.CurrentRound
            : null;
        if (activeRound?.InterruptedRefreshFailure is { } failedRefresh)
        {
            return ReduceFailed(state with
            {
                CurrentLoad = failedRefresh.OriginatingLoad ?? state.CurrentLoad,
                IsRefreshing = false,
                CurrentRound = null,
                IsSubmitting = false,
            }, failedRefresh);
        }

        if (activeRound?.InterruptedRefreshResult is { } loadedRefresh)
        {
            AssociationReviewState refreshed = ReduceLoaded(state with
            {
                CurrentLoad = loadedRefresh.OriginatingLoad ?? state.CurrentLoad,
                IsRefreshing = true,
                CurrentRound = null,
                IsSubmitting = false,
            }, loadedRefresh);
            return refreshed.Review is { CanCorrect: true }
                ? refreshed with
                {
                    ValidationErrorCode = action.ValidationErrorCode,
                    FailureActivation = focusableValidation ? refreshed.FailureActivation + 1 : refreshed.FailureActivation,
                }
                : refreshed;
        }

        var refresh = activeRound?.InterruptedRefresh;
        return state with
        {
            CurrentLoad = refresh ?? state.CurrentLoad,
            IsRefreshing = refresh is not null || state.IsRefreshing,
            CurrentRound = null,
            IsSubmitting = false,
            ValidationErrorCode = action.ValidationErrorCode,
            FailureActivation = focusableValidation ? state.FailureActivation + 1 : state.FailureActivation,
        };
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

        if (state.Review is not { } submitted)
        {
            return state;
        }

        AssociationReviewRound consumed = state.CurrentRound ?? new(
            submitted.AssociationId, submitted.IntakeId, submitted.ExpectedRevision, CorrectionCommandId: action.Result.CommandId);
        bool awaitingProjection = !HasAdvanced(action.Result.Review, consumed);
        return state with
        {
            IsSubmitting = false,
            CurrentRound = awaitingProjection ? consumed with { InterruptedRefresh = null } : null,
            Review = awaitingProjection ? null : action.Result.Review,
            SelectedCandidateId = awaitingProjection ? null : ReconcileSelection(action.Result.Review, state.SelectedCandidateId),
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
        bool lockActiveRound = action.RequiresCurrentRead
            || action.IsUncertainActiveOutcome
            || action.ErrorCode is ChatBotMessageCodes.AssociationStaleEvidence
                or ChatBotMessageCodes.AssociationCorrectionStaleEvidence
                or ChatBotMessageCodes.IdempotencyConflictCorrection
                or ChatBotMessageCodes.IdempotencyConflictAssociationDecision;
        if (action.OriginatingLoad is { } load && !ReferenceEquals(state.CurrentLoad, load))
        {
            // A late response can refine only its own guard. Never move a draft or
            // receipt into a different route, even when its association ID matches.
            if (state.CurrentRound is { CorrectionCommandId: not null } active && ReferenceEquals(active.OriginatingLoad, load))
            {
                return state with { CurrentRound = lockActiveRound ? active with { Code = action.ErrorCode } : null };
            }
            if (load.AssociationId is { } route && state.OtherRounds.TryGetValue(route, out var other) &&
                other.CorrectionCommandId is not null && ReferenceEquals(other.OriginatingLoad, load))
            {
                return state with
                {
                    OtherRounds = lockActiveRound
                        ? state.OtherRounds.SetItem(route, other with { Code = action.ErrorCode })
                        : state.OtherRounds.Remove(route),
                };
            }
            return state;
        }

        if (action.IsAuthorityDenial)
        {
            return state with
            {
                IsSubmitting = false,
                IsRefreshing = false,
                Review = null,
                SelectedCandidateId = null,
                DecisionNote = string.Empty,
                CorrectionRationale = string.Empty,
                PendingDecisionCode = null,
                LastAcceptedOperation = null,
                CurrentRound = null,
                RefreshedAfterConflict = false,
                ErrorCode = action.ErrorCode,
                ErrorScope = AssociationReviewErrorScope.Submit,
                FailureActivation = state.FailureActivation + 1,
            };
        }

        if (state.Review is { } review && lockActiveRound)
        {
            state = state with
            {
                CurrentRound = new(review.AssociationId, review.IntakeId, review.ExpectedRevision, action.ErrorCode,
                    CorrectionCommandId: state.CurrentRound?.CorrectionCommandId),
                Review = null,
                SelectedCandidateId = action.IsUncertainActiveOutcome ? state.SelectedCandidateId : null,
                LastAcceptedOperation = null,
                RefreshedAfterConflict = false,
            };
        }

        return state with
        {
            CurrentRound = lockActiveRound ? state.CurrentRound : null,
            IsSubmitting = false,
            ErrorCode = action.ErrorCode,
            ErrorScope = AssociationReviewErrorScope.Submit,
            FailureActivation = state.FailureActivation + 1,
        };
    }

    private static bool IsUncertainOutcomeCode(string? code)
        => code is ChatBotMessageCodes.CanonicalExecutionUnavailable
            or ChatBotMessageCodes.DependencyDegraded
            or "dependency-degraded"
            or "dispatch-unavailable"
            or "timeout";

    private static bool IsAuthorityDenialCode(string? code)
        => code is ChatBotMessageCodes.AuthorizationDenied
            or ChatBotMessageCodes.AuthenticationDenied
            or "authorization_denied"
            or "authorization-denied"
            or "not-authorized"
            or "target-unauthorized"
            or "tenant-mismatch"
            or "forbidden";

    private static bool HasAdvanced(AssociationReviewModel review, AssociationReviewRound consumed)
        => review.AssociationId == consumed.AssociationId && review.IntakeId == consumed.IntakeId &&
            (consumed.IsReprocess
                ? !string.IsNullOrWhiteSpace(review.SupersededByAssociationId) || !review.CanReprocess || review.ExpectedRevision > consumed.Revision
                : review.ExpectedRevision > consumed.Revision) &&
            !review.IsMailboxContextBlocked && !review.ScoringPending &&
            !review.DisabledActionReasonCodes.Contains("not-authorized");

    /// <summary>
    /// Keeps the reviewer's selection across a refresh when it is still offered, and drops it when it is not,
    /// so <see cref="AssociationReviewState.SelectedCandidate"/> can never resolve to null while
    /// <c>SelectedCandidateId</c> still names a candidate that disappeared. A single candidate is only
    /// auto-selected when it is actually decidable - auto-selecting an evidence-incomplete candidate would be
    /// the hidden auto-association the UX contract forbids.
    /// </summary>
    private static string? ReconcileSelection(AssociationReviewModel review, string? selectedCandidateId)
    {
        if (review.CanCorrect)
        {
            return selectedCandidateId is { } target && review.CorrectionTargetProjectIds.Contains(target, StringComparer.Ordinal)
                ? target : null;
        }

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
