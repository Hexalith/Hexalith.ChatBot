using System.Collections.Concurrent;

using Fluxor;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.UI.Services;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>
/// Governed decision and correction effects. <see cref="IState{TState}"/> is required, not optional: a DI
/// misconfiguration must fail at startup rather than degrade every decision into a silent
/// "association-review-unavailable" rejection at runtime.
/// </summary>
public sealed class AssociationReviewEffects(AssociationReviewService service, IState<AssociationReviewState> state)
{
    public const string GenericFailureCode = AssociationReviewFailureCatalog.GenericFailureCode;

    private readonly AssociationReviewService _service = service ?? throw new ArgumentNullException(nameof(service));
    private readonly IState<AssociationReviewState> _state = state ?? throw new ArgumentNullException(nameof(state));

    private static readonly object FallbackLoadKey = new();

    private long _loadGeneration;
    private readonly ConcurrentDictionary<object, byte> _decisionSubmitsInFlight = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<string, byte> _correctionSubmitsInFlight = new(StringComparer.Ordinal);

    [EffectMethod]
    public async Task HandleLoadAsync(LoadAssociationReviewAction action, IDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(dispatcher);

        LoadAssociationReviewAction? currentLoad = _state.Value.CurrentLoad;
        if (currentLoad is not null && !ReferenceEquals(currentLoad, action))
        {
            return;
        }

        long generation = Interlocked.Increment(ref _loadGeneration);
        if (string.IsNullOrWhiteSpace(action.AssociationId))
        {
            DispatchLoadFailure(generation, "association-id-required", dispatcher, action);
            return;
        }

        try
        {
            AssociationReviewModel review = await _service
                .GetAssociationReviewAsync(action.AssociationId, action.IntakeId)
                .ConfigureAwait(false);

            // A slower earlier load must not overwrite the association the reviewer is now looking at.
            if (generation != Volatile.Read(ref _loadGeneration)
                || !string.Equals(review.AssociationId, action.AssociationId, StringComparison.Ordinal))
            {
                return;
            }

            dispatcher.Dispatch(new AssociationReviewLoadedAction(review) { OriginatingLoad = action });
        }
        catch (OperationCanceledException cancellation) when (!ChatBotUiFailureCatalog.IsTimeout(cancellation))
        {
            throw;
        }
        catch (HexalithChatBotApiException<ProblemDetails> problem)
        {
            string code = problem.StatusCode switch
            {
                401 => ChatBotMessageCodes.AuthenticationDenied,
                403 => ChatBotMessageCodes.AuthorizationDenied,
                _ => SafeFailureCode(ChatBotUiFailureCatalog.Resolve(problem)),
            };
            DispatchLoadFailure(generation, code, dispatcher, action);
        }
        catch (Exception exception)
        {
            DispatchLoadFailure(generation, ChatBotUiFailureCatalog.Resolve(exception), dispatcher, action);
        }
    }

    private void DispatchLoadFailure(
        long generation, string code, IDispatcher dispatcher, LoadAssociationReviewAction originatingLoad)
    {
        if (generation == Volatile.Read(ref _loadGeneration))
        {
            dispatcher.Dispatch(new AssociationReviewFailedAction(code) { OriginatingLoad = originatingLoad });
        }
    }

    /// <summary>
    /// Submits the decision the reviewer confirmed. Nothing durable happens before this action - opening the
    /// confirmation dispatches <see cref="RequestAssociationDecisionAction"/>, which writes no command.
    /// </summary>
    [EffectMethod]
    public async Task HandleConfirmedDecisionAsync(ConfirmAssociationDecisionAction action, IDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(dispatcher);

        AssociationReviewState current = _state.Value;
        object loadKey = (object?)current.CurrentLoad ?? FallbackLoadKey;
        if (!_decisionSubmitsInFlight.TryAdd(loadKey, 0))
        {
            return;
        }

        try
        {
            if (current.Review is null || current.PendingDecisionCode is not { Length: > 0 } decisionCode)
            {
                dispatcher.Dispatch(new AssociationDecisionValidationRejectedAction(GenericFailureCode)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
                return;
            }

            // Re-validate against the state as it stands now. The review can refresh to a terminal or blocked
            // state between the render that enabled the action and the confirmation.
            if (AssociationReviewActionPolicy.DisabledReason(
                    current.Review, decisionCode,
                    isSubmitting: false,
                    current.SelectedCandidate) is { Length: > 0 } blocked)
            {
                dispatcher.Dispatch(new AssociationDecisionValidationRejectedAction(
                    IsSafeValidationCode(blocked) ? blocked : GenericFailureCode)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
                return;
            }

            try
            {
                AssociationDecisionSubmitResult result = await _service
                    .SubmitDecisionAsync(
                        current.Review,
                        decisionCode,
                        current.SelectedCandidateId,
                        current.DecisionNote,
                        action.Inputs)
                    .ConfigureAwait(false);
                dispatcher.Dispatch(new AssociationDecisionSubmittedAction(result) { OriginatingLoad = current.CurrentLoad });
            }
            catch (OperationCanceledException cancellation) when (!ChatBotUiFailureCatalog.IsTimeout(cancellation))
            {
                throw;
            }
            catch (HexalithChatBotApiException<ProblemDetails> problem)
            {
                string code = problem.StatusCode switch
                {
                    401 => ChatBotMessageCodes.AuthenticationDenied,
                    403 => ChatBotMessageCodes.AuthorizationDenied,
                    _ => SafeFailureCode(ChatBotUiFailureCatalog.Resolve(problem)),
                };
                // Dispatch outages can reuse the audit error code even when a write may have committed.
                if (code == ChatBotMessageCodes.AuditUnavailable && problem.Result?.Type != "https://hexalith.dev/errors/chatbot/audit-unavailable")
                {
                    code = ChatBotMessageCodes.DependencyDegraded;
                }
                DispatchDecisionFailure(current, code);
                if (problem is { StatusCode: 409, Result.Category: ProblemDetailsCategory.Conflict } &&
                    code is ChatBotMessageCodes.IdempotencyConflictAssociationDecision or ChatBotMessageCodes.IdempotencyConflictRetry &&
                    ReferenceEquals(current.CurrentLoad, _state.Value.CurrentLoad))
                {
                    dispatcher.Dispatch(new LoadAssociationReviewAction(current.Review.AssociationId, current.CurrentLoad?.IntakeId));
                }
            }
            catch (InvalidOperationException invalid) when (IsSafeValidationCode(invalid.Message))
            {
                dispatcher.Dispatch(new AssociationDecisionValidationRejectedAction(invalid.Message)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
            }
            catch (Exception exception)
            {
                DispatchDecisionFailure(current, ChatBotUiFailureCatalog.Resolve(exception));
            }
        }
        finally
        {
            _ = _decisionSubmitsInFlight.TryRemove(loadKey, out _);
        }

        void DispatchDecisionFailure(AssociationReviewState current, string code)
        {
            var failure = new AssociationDecisionSubmitFailedAction(code) { OriginatingLoad = current.CurrentLoad };
            bool returned = (failure.IsDefinitiveRefusal || failure.RequiresCurrentRead || failure.IsUncertainActiveOutcome) && current.CurrentLoad is not null &&
                ReferenceEquals(current.CurrentLoad, _state.Value.CurrentRound?.OriginatingLoad);
            dispatcher.Dispatch(failure);
            if (returned && current.Review is not null)
            {
                dispatcher.Dispatch(new LoadAssociationReviewAction(current.Review.AssociationId, current.CurrentLoad?.IntakeId));
            }
        }
    }

    [EffectMethod]
    public async Task HandleCorrectionAsync(SubmitAssociationCorrectionAction action, IDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(dispatcher);

        AssociationReviewState current = _state.Value;
        string roundKey = current.Review?.DecisionSlotId ?? action.CommandId;
        if (current.CurrentRound is { } guarded && (!current.IsSubmitting || guarded.CorrectionCommandId != action.CommandId) ||
            !_correctionSubmitsInFlight.TryAdd(roundKey, 0))
        {
            return;
        }

        try
        {
            if (current.Review is null)
            {
                dispatcher.Dispatch(new AssociationCorrectionValidationRejectedAction(GenericFailureCode)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
                return;
            }

            // Keep field-specific messages aligned with the form. The service also requires
            // current source evidence and membership in the independently authorized target list.
            if (AssociationReviewActionPolicy.ResolveCorrectionDisabledReasonCode(
                    AssociationReviewModelExtensions.CanCorrect(current.Review.LifecycleState),
                    isSubmitting: false,
                    current.SelectedCandidateId is not null,
                    current.Review.DisabledActionReasonCodes,
                    current.Review.CurrentProjectId,
                    current.SelectedCandidateId,
                    null,
                    current.Review.Evidence) is { Length: > 0 } blocked)
            {
                dispatcher.Dispatch(new AssociationCorrectionValidationRejectedAction(
                    IsSafeValidationCode(blocked) ? blocked : GenericFailureCode)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
                return;
            }

            try
            {
                AssociationCorrectionSubmitResult result = await _service
                    .SubmitCorrectionAsync(
                        current.Review,
                        current.SelectedCandidateId!,
                        current.CorrectionRationale,
                        commandId: action.CommandId)
                    .ConfigureAwait(false);
                bool returned = current.CurrentLoad is not null && !ReferenceEquals(current.CurrentLoad, _state.Value.CurrentLoad)
                    && _state.Value.CurrentRound?.CorrectionCommandId == action.CommandId;
                dispatcher.Dispatch(new AssociationCorrectionSubmittedAction(result) { OriginatingLoad = current.CurrentLoad });
                if (returned)
                {
                    dispatcher.Dispatch(new LoadAssociationReviewAction(current.Review.AssociationId, _state.Value.CurrentLoad?.IntakeId));
                }
            }
            catch (OperationCanceledException cancellation) when (!ChatBotUiFailureCatalog.IsTimeout(cancellation))
            {
                throw;
            }
            catch (HexalithChatBotApiException<ProblemDetails> problem)
            {
                string code = problem.StatusCode switch
                {
                    401 => ChatBotMessageCodes.AuthenticationDenied,
                    403 => ChatBotMessageCodes.AuthorizationDenied,
                    _ => SafeFailureCode(ChatBotUiFailureCatalog.Resolve(problem)),
                };
                // Dispatch outages can reuse the audit error code even when a write may have committed.
                if (code == ChatBotMessageCodes.AuditUnavailable && problem.Result?.Type != "https://hexalith.dev/errors/chatbot/audit-unavailable")
                {
                    code = ChatBotMessageCodes.DependencyDegraded;
                }

                DispatchCorrectionFailure(current, code, isConflict: problem.StatusCode == 409);
            }
            catch (HexalithChatBotApiException response)
            {
                // A missing or unreadable response body cannot prove that a write was refused.
                DispatchCorrectionFailure(current, response.StatusCode switch
                {
                    401 => ChatBotMessageCodes.AuthenticationDenied,
                    403 => ChatBotMessageCodes.AuthorizationDenied,
                    >= 200 and < 300 or 408 or 429 or >= 500 => ChatBotMessageCodes.DependencyDegraded,
                    _ => ChatBotUiFailureCatalog.Resolve(response),
                }, isConflict: response.StatusCode == 409);
            }
            catch (InvalidOperationException invalid) when (IsSafeValidationCode(invalid.Message))
            {
                dispatcher.Dispatch(new AssociationCorrectionValidationRejectedAction(invalid.Message)
                {
                    OriginatingLoad = current.CurrentLoad,
                    FocusSummary = true,
                });
            }
            catch (Exception exception)
            {
                DispatchCorrectionFailure(current, ChatBotUiFailureCatalog.Resolve(exception));
            }
        }
        finally
        {
            _ = _correctionSubmitsInFlight.TryRemove(roundKey, out _);
        }

        void DispatchCorrectionFailure(AssociationReviewState current, string code, bool isConflict = false)
        {
            var failure = new AssociationCorrectionSubmitFailedAction(code) { OriginatingLoad = current.CurrentLoad, IsConflict = isConflict };
            bool returned = current.CurrentLoad is not null && !ReferenceEquals(current.CurrentLoad, _state.Value.CurrentLoad)
                && _state.Value.CurrentRound?.CorrectionCommandId == action.CommandId;
            dispatcher.Dispatch(failure);
            if (current.Review is not null && (returned || isConflict && ReferenceEquals(current.CurrentLoad, _state.Value.CurrentLoad)))
            {
                dispatcher.Dispatch(new LoadAssociationReviewAction(current.Review.AssociationId, current.CurrentLoad?.IntakeId));
            }
        }
    }

    private static string SafeFailureCode(string? problemCode)
        => AssociationReviewFailureCatalog.SafeCode(problemCode);

    private static bool IsSafeValidationCode(string code)
        => code is "candidate-required"
            or "decision-input-required"
            or "correction-invalid-lifecycle"
            or "correction-target-required"
            or "correction-source-required"
            or "correction-target-unchanged"
            or "evidence-expired"
            or "stale-evidence"
            or "awaiting-other-actor"
            or "terminal-state"
            or "not-authorized"
            or "target-unauthorized"
            or "policy-blocked"
            or "already-decided"
            or "association-review-note-invalid"
            or "association-review-note-too-long";
}
