using System.Net;

using Fluxor;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.AssociationReview;

using Shouldly;

using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.UI.Tests;

public sealed class AssociationReviewEffectsTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public async Task BlankAssociationLoadShouldClearPriorRouteAndFailWithoutReadingClient(string associationId)
    {
        RecordingClient client = new();
        AssociationReviewState previous = StateOf(client, "choose-candidate", "candidate-001", "Prior note") with
        {
            CorrectionRationale = "Prior rationale",
            LastAcceptedOperation = new AssociationOperationIdentity("old-command", "old-correlation", null, "Proposed"),
        };
        LoadAssociationReviewAction action = new(associationId);
        AssociationReviewState loading = AssociationReviewReducers.ReduceLoad(previous, action);
        loading.Review.ShouldBeNull();
        loading.SelectedCandidateId.ShouldBeNull();
        loading.DecisionNote.ShouldBeEmpty();
        loading.PendingDecisionCode.ShouldBeNull();
        loading.CorrectionRationale.ShouldBeEmpty();
        loading.LastAcceptedOperation.ShouldBeNull();

        int reads = client.RoutingReadCount;
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, loading).HandleLoadAsync(action, dispatcher);
        client.RoutingReadCount.ShouldBe(reads);
        AssociationReviewFailedAction failure = dispatcher.Actions.ShouldHaveSingleItem().ShouldBeOfType<AssociationReviewFailedAction>();
        failure.ErrorCode.ShouldBe("association-id-required");
        AssociationReviewState failed = AssociationReviewReducers.ReduceFailed(loading, failure);
        failed.IsLoading.ShouldBeFalse();
        failed.Review.ShouldBeNull();
        AssociationReviewFailureCatalog.IsRetryable(failed.ErrorCode).ShouldBeFalse();
    }

    /// <summary>A blank-ID failure can reach the reducer after a newer route was selected.</summary>
    [Fact]
    public async Task StaleBlankAssociationFailureShouldNotOverwriteNewerRoute()
    {
        RecordingClient client = new();
        LoadAssociationReviewAction blankLoad = new(" ");
        AssociationReviewState current = AssociationReviewReducers.ReduceLoad(StateOf(client), blankLoad);
        AssociationReviewEffects effects = EffectsFor(client, current);
        RecordingDispatcher dispatcher = new();

        await effects.HandleLoadAsync(blankLoad, dispatcher);
        AssociationReviewFailedAction failure = dispatcher.Actions.ShouldHaveSingleItem().ShouldBeOfType<AssociationReviewFailedAction>();
        current = AssociationReviewReducers.ReduceLoad(current, new LoadAssociationReviewAction("new-association"));

        AssociationReviewState result = AssociationReviewReducers.ReduceFailed(current, failure);
        result.ShouldBeSameAs(current);
        result.IsLoading.ShouldBeTrue();
        result.ErrorCode.ShouldBeNull();
    }

    /// <summary>A stale blank-ID effect cannot supersede a route already selected by its load reducer.</summary>
    [Fact]
    public async Task SupersededBlankAssociationLoadShouldNotPublishFailure()
    {
        RecordingClient client = new();
        AssociationReviewState current = AssociationReviewReducers.ReduceLoad(StateOf(client), new LoadAssociationReviewAction("new-association"));
        RecordingDispatcher dispatcher = new();

        await EffectsFor(client, current).HandleLoadAsync(new LoadAssociationReviewAction(" "), dispatcher);

        dispatcher.Actions.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierLoadShouldNotReplaceBlankIdFailure(bool failEarlierLoad)
    {
        RecordingClient client = new();
        AssociationRoutingStatus oldStatus = await client.GetAssociationRoutingStatusAsync("old-association", cancellationToken: TestContext.Current.CancellationToken);
        AssociationReviewState state = StateOf(client);
        TaskCompletionSource<AssociationRoutingStatus> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingRoutingRead = pending;
        AssociationReviewEffects effects = EffectsFor(client, state);
        RecordingDispatcher dispatcher = new();
        Task earlier = effects.HandleLoadAsync(new LoadAssociationReviewAction("old-association"), dispatcher);
        earlier.IsCompleted.ShouldBeFalse();
        await effects.HandleLoadAsync(new LoadAssociationReviewAction(" "), dispatcher);
        if (failEarlierLoad)
        {
            pending.SetException(new TimeoutException("private delayed failure"));
        }
        else
        {
            pending.SetResult(oldStatus);
        }

        await earlier.ConfigureAwait(true);
        dispatcher.Actions.ShouldHaveSingleItem().ShouldBeOfType<AssociationReviewFailedAction>()
            .ErrorCode.ShouldBe("association-id-required");
    }

    /// <summary>A result dispatched by the previous load cannot overwrite the newer blank route at reduction.</summary>
    /// <param name="failPreviousLoad">Whether the prior request returns a failure instead of a review.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedPreviousResultShouldNotOverwriteBlankRoute(bool failPreviousLoad)
    {
        RecordingClient client = new();
        LoadAssociationReviewAction previous = new("old-association");
        AssociationReviewState current = AssociationReviewReducers.ReduceLoad(StateOf(client), previous);
        if (failPreviousLoad)
        {
            client.PendingRoutingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
            client.PendingRoutingRead.SetException(new TimeoutException("previous failure"));
        }

        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, current).HandleLoadAsync(previous, dispatcher);
        object previousResult = dispatcher.Actions.ShouldHaveSingleItem();
        LoadAssociationReviewAction blank = new(" ");
        current = AssociationReviewReducers.ReduceLoad(current, blank);
        dispatcher.Actions.Clear();
        await EffectsFor(client, current).HandleLoadAsync(blank, dispatcher);
        AssociationReviewFailedAction blankResult = dispatcher.Actions.ShouldHaveSingleItem().ShouldBeOfType<AssociationReviewFailedAction>();
        AssociationReviewState blankState = AssociationReviewReducers.ReduceFailed(current, blankResult);

        AssociationReviewState afterPrevious = failPreviousLoad
            ? AssociationReviewReducers.ReduceFailed(blankState, previousResult.ShouldBeOfType<AssociationReviewFailedAction>())
            : AssociationReviewReducers.ReduceLoaded(blankState, previousResult.ShouldBeOfType<AssociationReviewLoadedAction>());
        afterPrevious.ShouldBeSameAs(blankState);
        afterPrevious.ErrorCode.ShouldBe("association-id-required");
    }

    [Theory]
    [MemberData(nameof(UiTransportFailureCases.Cases), MemberType = typeof(UiTransportFailureCases))]
    public async Task TransportFailureShouldUseStatusCatalogWithoutRawText(string kind, int status, string expected)
    {
        AssociationReviewEffects effects = EffectsThatThrow(UiTransportFailureCases.Create(kind, status));
        RecordingDispatcher dispatcher = new();
        await effects.HandleLoadAsync(new LoadAssociationReviewAction("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), dispatcher);
        dispatcher.Actions.OfType<AssociationReviewFailedAction>().Single().ErrorCode.ShouldBe(expected);
    }


    [Theory]
    [InlineData("task-timeout", false)]
    [InlineData("canceled-token-timeout", false)]
    [InlineData("task-timeout", true)]
    [InlineData("canceled-token-timeout", true)]
    public async Task SubmissionTimeoutShouldProduceSafeFailure(string kind, bool correction)
    {
        RecordingClient client = new()
        {
            LifecycleState = correction ? LifecycleState.Associated : LifecycleState.NeedsReview,
            SubmitException = UiTransportFailureCases.Create(kind, 0),
        };
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(client, StateOf(client, "choose-candidate"));
        if (correction)
        {
            await effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher);
            dispatcher.Actions.OfType<AssociationCorrectionSubmitFailedAction>().Single().ErrorCode.ShouldBe("dependency_degraded");
            dispatcher.Actions.OfType<AssociationCorrectionSubmittedAction>().ShouldBeEmpty();
        }
        else
        {
            await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
            dispatcher.Actions.OfType<AssociationDecisionSubmitFailedAction>().Single().ErrorCode.ShouldBe("dependency_degraded");
            dispatcher.Actions.OfType<AssociationDecisionSubmittedAction>().ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task LoadEffectShouldPreserveServerProblemCodesAndNeverSurfaceRawExceptionText()
    {
        AssociationReviewEffects effects = EffectsThatThrow(new HexalithChatBotApiException<ProblemDetails>(
            "Metadata-only authorization denial.",
            403,
            response: null,
            headers: new Dictionary<string, IEnumerable<string>>(),
            result: new ProblemDetails { Code = "authorization_denied" },
            innerException: null));
        RecordingDispatcher dispatcher = new();

        await effects.HandleLoadAsync(new LoadAssociationReviewAction("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), dispatcher);

        AssociationReviewFailedAction failure = dispatcher.Actions.OfType<AssociationReviewFailedAction>().Single();
        failure.ErrorCode.ShouldBe("authorization_denied");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadEffectShouldRethrowCancellation(bool taskCancellation)
    {
        AssociationReviewEffects effects = EffectsThatThrow(taskCancellation ? new TaskCanceledException("explicit cancellation", null, new CancellationToken(canceled: true)) : new OperationCanceledException());
        RecordingDispatcher dispatcher = new();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            effects.HandleLoadAsync(new LoadAssociationReviewAction("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), dispatcher));

        dispatcher.Actions.OfType<AssociationReviewFailedAction>().ShouldBeEmpty();
    }

    [Fact]
    public async Task DecisionEffectShouldRejectSubmitWhenReviewStateIsUnavailable()
    {
        AssociationReviewEffects effects = EffectsThatThrow(new NotSupportedException());
        RecordingDispatcher dispatcher = new();

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        dispatcher.Actions.OfType<AssociationDecisionValidationRejectedAction>()
            .Single()
            .ValidationErrorCode.ShouldBe("generic_denial");
    }

    /// <summary>
    /// Confirming with no pending decision must not submit. The confirmation is the only thing standing
    /// between a click and a durable command.
    /// </summary>
    [Fact]
    public async Task DecisionEffectShouldNotSubmitWithoutAPendingDecision()
    {
        RecordingClient client = new();
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(client, StateOf(client, pendingDecisionCode: null));

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        client.SubmitCount.ShouldBe(0);
        dispatcher.Actions.OfType<AssociationDecisionValidationRejectedAction>().ShouldHaveSingleItem();
    }

    /// <summary>Only a typed decision conflict triggers an automatic read. No foreign operation is consulted.</summary>
    [Theory]
    [InlineData("idempotency_conflict_association_decision", true)]
    [InlineData("association_stale_evidence", false)]
    [InlineData("authorization_denied", false)]
    public async Task DecisionFailureReloadsOnlyTheCurrentConflictingReview(string reason, bool reload)
    {
        RecordingClient client = new()
        {
            SubmitException = new HexalithChatBotApiException<ProblemDetails>(
                "foreign receipt", 409, null, new Dictionary<string, IEnumerable<string>>(),
                new ProblemDetails { Code = reason, Category = ProblemDetailsCategory.Conflict }, null),
        };
        AssociationReviewState state = StateOf(client, "choose-candidate");
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, state).HandleConfirmedDecisionAsync(new(), dispatcher);
        dispatcher.Actions.OfType<AssociationDecisionSubmitFailedAction>().Single().ErrorCode.ShouldBe(reason);
        dispatcher.Actions.OfType<LoadAssociationReviewAction>().SingleOrDefault()?.AssociationId
            .ShouldBe(reload ? state.Review!.AssociationId : null);
        dispatcher.Actions.OfType<AssociationDecisionSubmittedAction>().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("authorization_denied", "authorization-denied", false, true)]
    [InlineData("authorization_denied", "authorization-denied", true, true)]
    [InlineData("audit_unavailable", "audit-unavailable", false, true)]
    [InlineData("audit_unavailable", "audit-unavailable", true, true)]
    [InlineData("audit_unavailable", "dispatch-unavailable", false, true)]
    [InlineData("audit_unavailable", "dispatch-unavailable", true, true)]
    [InlineData("dependency_degraded", "dependency-unavailable", false, true)]
    [InlineData("canonical_execution_unavailable", "canonical-execution-unavailable", false, true)]
    [InlineData("canonical_execution_unavailable", "canonical-execution-unavailable", true, true)]
    [InlineData("idempotency_conflict_association_decision", "conflict", true, false)]
    [InlineData("idempotency_conflict_association_decision", "conflict", false, false)]
    public async Task OnlyDefinitiveLateRefusalsReleaseTheSubmittedRound(string code, string type, bool returned, bool release)
    {
        RecordingClient client = new();
        var initial = StateOf(client, "choose-candidate");
        var first = initial.Review.ShouldNotBeNull() with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        initial = initial with { Review = first };
        var load = new LoadAssociationReviewAction(first.AssociationId);
        FakeState state = new(initial with { CurrentLoad = load, IsSubmitting = true });
        AssociationReviewEffects effects = new(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        TaskCompletionSource<CommandSubmissionResponse> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingSubmit = pending;
        Task submit = effects.HandleConfirmedDecisionAsync(new(), dispatcher);

        void Navigate(AssociationReviewModel review)
        {
            state.Value = AssociationReviewReducers.ReduceLoad(state.Value, new(review.AssociationId));
            state.Value = AssociationReviewReducers.ReduceLoaded(state.Value, new(review) { OriginatingLoad = state.Value.CurrentLoad });
        }

        var other = first with { AssociationId = "other" };
        Navigate(other);
        if (returned) { Navigate(first); }
        bool conflict = type == "conflict";
        pending.SetException(new HexalithChatBotApiException<ProblemDetails>("blocked", conflict ? 409 : code == "authorization_denied" ? 403 : 503,
            null, new Dictionary<string, IEnumerable<string>>(),
            new()
            {
                Code = code,
                Type = $"https://hexalith.dev/errors/chatbot/{type}",
                Category = conflict ? ProblemDetailsCategory.Conflict : ProblemDetailsCategory.Internal_error,
            }, null));
        await submit.ConfigureAwait(true);
        var failure = dispatcher.Actions.OfType<AssociationDecisionSubmitFailedAction>().Single();
        AssociationReviewReducers.ReduceSubmitFailed(state.Value, failure with { OriginatingLoad = new(first.AssociationId) })
            .ShouldBeSameAs(state.Value);
        state.Value = AssociationReviewReducers.ReduceSubmitFailed(state.Value, failure);
        if (code == "canonical_execution_unavailable" && returned)
        {
            state.Value.RefusedDecision.ShouldNotBeNull().Code.ShouldBe(code);
            state.Value.Review.ShouldBeNull();
        }
        if (!returned) { state.Value.Review.ShouldBeSameAs(other); }
        dispatcher.Actions.OfType<LoadAssociationReviewAction>().SingleOrDefault()?.AssociationId
            .ShouldBe(returned && release ? first.AssociationId : null);
        Navigate(first);
        if (release) { state.Value.Review.ShouldBeSameAs(first); }
        else { state.Value.Review.ShouldBeNull(); }
    }

    [Fact]
    public async Task DecisionEffectShouldSubmitTheSelectedCandidateAndItsNoteInTheRightRoles()
    {
        RecordingClient client = new();
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(
            client,
            StateOf(client, "choose-candidate", selectedCandidateId: "01ARZ3NDEKTSV4RRFFQ69G5FBB", decisionNote: "Reviewed the thread."));

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        client.SubmitCount.ShouldBe(1);
        Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject command = client.SubmittedCommand
            .ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject>();
        command.ProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FBB");
        command.DecisionNote.ShouldBe("Reviewed the thread.");
        dispatcher.Actions.OfType<AssociationDecisionSubmittedAction>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task DecisionEffectShouldRefuseToDecideAnAssociationThatWentTerminalBeforeConfirmation()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(client, StateOf(client, "defer"));

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        client.SubmitCount.ShouldBe(0);
        dispatcher.Actions.OfType<AssociationDecisionValidationRejectedAction>()
            .Single()
            .ValidationErrorCode.ShouldBe("terminal-state");
    }

    [Theory]
    [InlineData(LifecycleState.Associated, true)]
    [InlineData(LifecycleState.Corrected, true)]
    [InlineData(LifecycleState.Correcting, false)]
    [InlineData(LifecycleState.CorrectionDelayed, false)]
    [InlineData(LifecycleState.NeedsReview, false)]
    public async Task CorrectionEffectShouldSubmitOnlyForLifecyclesTheSurfaceOffers(
        LifecycleState lifecycleState,
        bool expectSubmit)
    {
        RecordingClient client = new() { LifecycleState = lifecycleState };
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(
            client,
            StateOf(client, selectedCandidateId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"));

        await effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher);

        client.SubmitCount.ShouldBe(expectSubmit ? 1 : 0);
        if (!expectSubmit)
        {
            dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>()
                .Single()
                .ValidationErrorCode.ShouldBe("correction-invalid-lifecycle");
        }
    }

    [Fact]
    public async Task CorrectionEffectShouldSendDecisionSlotIdAndExpectedRevisionAndBlockExpiredEvidence()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        RecordingDispatcher dispatcher = new();
        AssociationReviewState state = StateOf(client, selectedCandidateId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        AssociationReviewEffects effects = EffectsFor(client, state);

        await effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher);

        client.SubmitCount.ShouldBe(1);
        var submitted = client.SubmittedCommand.ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation>();
        submitted.ExpectedRevision.ShouldBe(1);
        submitted.DecisionSlotId.ShouldBe(
            Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(submitted.AssociationId, 1));
        submitted.PriorProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FB9");
        submitted.TargetProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FBB");

        // Expired evidence must fail closed before calling the client.
        RecordingClient expiredClient = new() { LifecycleState = LifecycleState.Associated };
        RecordingDispatcher expiredDispatcher = new();
        AssociationReviewState expiredState = state with
        {
            Review = state.Review! with
            {
                Evidence = [.. state.Review!.Evidence.Select(static e => e with { FreshnessState = "expired" })],
            },
        };
        await EffectsFor(expiredClient, expiredState).HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), expiredDispatcher);
        expiredClient.SubmitCount.ShouldBe(0);
        expiredDispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>()
            .Single().ValidationErrorCode.ShouldBe("evidence-expired");
    }

    [Fact]
    public void CorrectionStatusPolicyShouldKeepCorrectingPendingAndNeverClaimSuccess()
    {
        AssociationReviewActionPolicy.ResolveCorrectionStatus(
            [],
            "complete",
            "complete",
            "project-beta",
            isCorrectedContextStale: false,
            lifecycleState: "Correcting").ShouldBe(AssociationCorrectionStatus.Pending);

        AssociationReviewActionPolicy.ResolveCorrectionStatus(
            [],
            "delayed",
            "delayed",
            "project-beta",
            isCorrectedContextStale: true,
            lifecycleState: "CorrectionDelayed").ShouldBe(AssociationCorrectionStatus.Delayed);

        AssociationReviewActionPolicy.ResolveCorrectionStatus(
            [],
            "complete",
            "complete",
            "project-beta",
            isCorrectedContextStale: false,
            lifecycleState: "Corrected").ShouldBe(AssociationCorrectionStatus.Success);
    }

    /// <summary>Only the load that started a submission can apply its eventual outcome.</summary>
    [Theory]
    [InlineData(false, "accepted", "current")]
    [InlineData(false, "failed", "current")]
    [InlineData(false, "validation", "current")]
    [InlineData(false, "accepted", "away")]
    [InlineData(false, "failed", "away")]
    [InlineData(false, "accepted", "returned")]
    [InlineData(false, "failed", "returned")]
    [InlineData(false, "validation", "returned")]
    [InlineData(true, "accepted", "current")]
    [InlineData(true, "failed", "current")]
    [InlineData(true, "validation", "current")]
    [InlineData(true, "accepted", "away")]
    [InlineData(true, "failed", "away")]
    [InlineData(true, "accepted", "returned")]
    [InlineData(true, "failed", "returned")]
    [InlineData(true, "validation", "returned")]
    public async Task SubmissionResultCanOnlyChangeTheReviewThatStartedIt(bool correction, string outcome, string destination)
    {
        RecordingClient client = new() { LifecycleState = correction ? LifecycleState.Associated : LifecycleState.NeedsReview };
        AssociationReviewState initial = StateOf(client, pendingDecisionCode: correction ? null : "choose-candidate");
        AssociationReviewModel originalReview = initial.Review.ShouldNotBeNull();
        var originalLoad = new LoadAssociationReviewAction(originalReview.AssociationId);
        FakeState state = new(initial with { CurrentLoad = originalLoad, IsSubmitting = true });
        AssociationReviewEffects effects = new(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        TaskCompletionSource<CommandSubmissionResponse> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingSubmit = pending;

        Task submit = correction
            ? effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher)
            : effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
        client.SubmitCount.ShouldBe(1);
        submit.IsCompleted.ShouldBeFalse();

        void NavigateTo(AssociationReviewModel review)
        {
            LoadAssociationReviewAction load = new(review.AssociationId);
            state.Value = AssociationReviewReducers.ReduceLoad(state.Value, load);
            state.Value.IsSubmitting.ShouldBeFalse();
            state.Value = AssociationReviewReducers.ReduceLoaded(state.Value, new(review) { OriginatingLoad = load });
        }

        if (destination != "current")
        {
            NavigateTo(originalReview with { AssociationId = "different-association" });
            if (destination == "returned")
            {
                NavigateTo(originalReview with { SourceVersion = originalReview.SourceVersion + 1 });
            }
        }

        AssociationReviewState current = state.Value;
        if (outcome == "accepted")
        {
            pending.SetResult(client.SubmitResponse());
        }
        else
        {
            pending.SetException(outcome == "validation"
                ? new InvalidOperationException("stale-evidence")
                : new TimeoutException("delayed submission failure"));
        }

        await submit.ConfigureAwait(true);
        AssociationReviewState updated = dispatcher.Actions.ShouldHaveSingleItem() switch
        {
            AssociationDecisionSubmittedAction action => AssociationReviewReducers.ReduceSubmitted(current, action),
            AssociationDecisionSubmitFailedAction action => AssociationReviewReducers.ReduceSubmitFailed(current, action),
            AssociationDecisionValidationRejectedAction action => AssociationReviewReducers.ReduceDecisionRejected(current, action),
            AssociationCorrectionSubmittedAction action => AssociationReviewReducers.ReduceCorrectionSubmitted(current, action),
            AssociationCorrectionSubmitFailedAction action => AssociationReviewReducers.ReduceCorrectionFailed(current, action),
            AssociationCorrectionValidationRejectedAction action => AssociationReviewReducers.ReduceCorrectionRejected(current, action),
            _ => throw new InvalidOperationException("Unexpected submission result."),
        };

        if (destination != "current")
        {
            if (!correction && outcome == "failed" && destination == "away")
            {
                // Q5: Late uncertain timeout off-route stamps OtherRounds for Refresh recovery without affecting the active route.
                updated.Review.ShouldBeSameAs(current.Review);
                updated.ErrorCode.ShouldBeNull();
                updated.LastAcceptedOperation.ShouldBeNull();
                updated.IsSubmitting.ShouldBeFalse();
                updated.OtherRounds[originalReview.AssociationId].Code.ShouldBe("dependency_degraded");
            }
            else
            {
                updated.ShouldBeSameAs(current);
            }
        }
        else if (outcome == "accepted")
        {
            updated.IsSubmitting.ShouldBeFalse();
            updated.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe(client.SubmitResponse().CommandId);
        }
        else if (outcome == "validation")
        {
            updated.IsSubmitting.ShouldBeFalse();
            updated.ValidationErrorCode.ShouldBe("stale-evidence");
            updated.ErrorCode.ShouldBeNull();
            updated.FailureActivation.ShouldBe(current.FailureActivation + 1);
            updated.Review.ShouldBeSameAs(originalReview);
        }
        else
        {
            updated.IsSubmitting.ShouldBeFalse();
            updated.ErrorScope.ShouldBe(AssociationReviewErrorScope.Submit);
            updated.FailureActivation.ShouldBe(current.FailureActivation + 1);
        }
    }

    /// <summary>A late timeout cannot unlock an unchanged revision after navigation or a current read.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectionGuardFollowsTheSubmittedRevisionAcrossNavigation(bool failWhileAway)
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var initial = StateOf(client);
        var review = initial.Review.ShouldNotBeNull();
        var originalLoad = new LoadAssociationReviewAction(review.AssociationId);
        var submit = new SubmitAssociationCorrectionAction();
        FakeState state = new(AssociationReviewReducers.ReduceCorrectionSubmitStarted(
            initial with { CurrentLoad = originalLoad, CorrectionRationale = "private draft" }, submit));
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        var pending = new TaskCompletionSource<CommandSubmissionResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingSubmit = pending;
        Task completing = effects.HandleCorrectionAsync(submit, dispatcher);
        client.SubmittedCommandId.ShouldBe(submit.CommandId);
        state.Value = AssociationReviewReducers.ReduceLeave(state.Value, new LeaveAssociationReviewAction(review.AssociationId));
        state.Value.OtherRounds[review.AssociationId].CorrectionCommandId.ShouldBe(submit.CommandId);
        state.Value.CorrectionRationale.ShouldBeEmpty();
        state.Value.Review.ShouldBeNull();

        void Reload(AssociationReviewModel snapshot)
        {
            var load = new LoadAssociationReviewAction(snapshot.AssociationId);
            state.Value = AssociationReviewReducers.ReduceLoad(state.Value, load);
            state.Value = AssociationReviewReducers.ReduceLoaded(state.Value, new(snapshot) { OriginatingLoad = load });
        }

        if (!failWhileAway)
        {
            Reload(review);
            state.Value.Review.ShouldBeNull();
            state.Value.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(submit.CommandId);
        }

        pending.SetException(new TimeoutException());
        await completing.ConfigureAwait(true);
        var failure = dispatcher.Actions.OfType<AssociationCorrectionSubmitFailedAction>().Single();
        state.Value = AssociationReviewReducers.ReduceCorrectionFailed(state.Value, failure);
        Reload(review);
        state.Value.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(submit.CommandId);
        state.Value.ErrorCode.ShouldBe("dependency_degraded");
        var duplicate = new SubmitAssociationCorrectionAction();
        state.Value = AssociationReviewReducers.ReduceCorrectionSubmitStarted(state.Value, duplicate);
        await effects.HandleCorrectionAsync(duplicate, dispatcher);
        client.SubmitCount.ShouldBe(1);

        Reload(review with { SourceVersion = review.SourceVersion + 1, LifecycleState = "Correcting" });
        state.Value.CurrentRound.ShouldBeNull();
        state.Value.Review.ShouldNotBeNull().CanCorrect.ShouldBeFalse();
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task DeniedRefreshAfterCorrectionClearsPrivateDataAndReceipt(int status)
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var attempt = new SubmitAssociationCorrectionAction();
        var state = AssociationReviewReducers.ReduceCorrectionSubmitStarted(
            StateOf(client) with { CorrectionRationale = "private draft" }, attempt);
        client.PendingRoutingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingRoutingRead.SetException(new HexalithChatBotApiException<ProblemDetails>(
            "denied", status, null, new Dictionary<string, IEnumerable<string>>(), new ProblemDetails(), null));
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, state).HandleCorrectionAsync(attempt, dispatcher);
        client.SubmitCount.ShouldBe(1);
        var failure = dispatcher.Actions.OfType<AssociationCorrectionSubmitFailedAction>().ShouldHaveSingleItem();
        failure.IsAuthorityDenial.ShouldBeTrue();
        var denied = AssociationReviewReducers.ReduceCorrectionFailed(state, failure);
        denied.Review.ShouldBeNull();
        denied.CorrectionRationale.ShouldBeEmpty();
        denied.SelectedCandidateId.ShouldBeNull();
        denied.LastAcceptedOperation.ShouldBeNull();
    }

    /// <summary>A local rejection sends no command, so the pending authority read still owns the review.</summary>
    [Theory]
    [InlineData(401, "authentication_denied")]
    [InlineData(403, "authorization_denied")]
    public async Task DeniedBackgroundReadClearsPrivateReviewAfterInvalidCorrectionAsync(int status, string reason)
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var initial = StateOf(client) with { CorrectionRationale = "Bearer\nsecret-token" };
        var review = initial.Review.ShouldNotBeNull();
        review.CanCorrect.ShouldBeTrue();
        review.Evidence.ShouldNotBeEmpty();
        var refresh = new LoadAssociationReviewAction(review.AssociationId, PreserveContentWhileRefreshing: true);
        FakeState state = new(AssociationReviewReducers.ReduceLoad(initial, refresh));
        state.Value.IsRefreshing.ShouldBeTrue();
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        client.PendingRoutingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task reading = effects.HandleLoadAsync(refresh, dispatcher);
        reading.IsCompleted.ShouldBeFalse();

        var submit = new SubmitAssociationCorrectionAction();
        state.Value = AssociationReviewReducers.ReduceCorrectionSubmitStarted(state.Value, submit);
        await effects.HandleCorrectionAsync(submit, dispatcher);
        client.SubmitCount.ShouldBe(0);
        if (dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().SingleOrDefault() is { } invalid)
        {
            invalid.ValidationErrorCode.ShouldBe("association-review-note-invalid");
            state.Value = AssociationReviewReducers.ReduceCorrectionRejected(state.Value, invalid);
        }
        else
        {
            state.Value.IsRefreshing.ShouldBeTrue();
            state.Value.IsSubmitting.ShouldBeFalse();
        }

        client.PendingRoutingRead.SetException(new HexalithChatBotApiException<ProblemDetails>(
            "denied", status, null, new Dictionary<string, IEnumerable<string>>(), new ProblemDetails(), null));
        await reading.ConfigureAwait(true);
        var failure = dispatcher.Actions.OfType<AssociationReviewFailedAction>().ShouldHaveSingleItem();
        failure.OriginatingLoad.ShouldBeSameAs(refresh);
        var denied = AssociationReviewReducers.ReduceFailed(state.Value, failure);
        denied.ErrorCode.ShouldBe(reason);
        denied.Review.ShouldBeNull();
        denied.SelectedCandidateId.ShouldBeNull();
        denied.CorrectionRationale.ShouldBeEmpty();
        denied.CurrentRound.ShouldBeNull();
        denied.LastAcceptedOperation.ShouldBeNull();
        denied.IsRefreshing.ShouldBeFalse();
    }

    /// <summary>An in-flight refresh settling between ReduceCorrectionSubmitStarted and ReduceCorrectionRejected must apply 401/403 denials and never stick IsRefreshing true.</summary>
    [Theory]
    [InlineData(401, "authentication_denied")]
    [InlineData(403, "authorization_denied")]
    public async Task BackgroundRefreshSettlingDuringLocalCorrectionRejectionClearsDeniedReviewAsync(int status, string reason)
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var initial = StateOf(client) with { CorrectionRationale = "Bearer\nsecret-token" };
        var review = initial.Review.ShouldNotBeNull();
        var refresh = new LoadAssociationReviewAction(review.AssociationId, PreserveContentWhileRefreshing: true);
        FakeState state = new(AssociationReviewReducers.ReduceLoad(initial, refresh));
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        client.PendingRoutingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task reading = effects.HandleLoadAsync(refresh, dispatcher);

        var submit = new SubmitAssociationCorrectionAction();
        state.Value = AssociationReviewReducers.ReduceCorrectionSubmitStarted(state.Value, submit);

        // Background read denies authority BEFORE ReduceCorrectionRejected reduces the local validation failure.
        client.PendingRoutingRead.SetException(new HexalithChatBotApiException<ProblemDetails>(
            "denied", status, null, new Dictionary<string, IEnumerable<string>>(), new ProblemDetails(), null));
        await reading.ConfigureAwait(true);
        var failure = dispatcher.Actions.OfType<AssociationReviewFailedAction>().ShouldHaveSingleItem();
        state.Value = AssociationReviewReducers.ReduceFailed(state.Value, failure);

        await effects.HandleCorrectionAsync(submit, dispatcher);
        var rejected = dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().ShouldHaveSingleItem();
        var finalState = AssociationReviewReducers.ReduceCorrectionRejected(state.Value, rejected);

        finalState.ErrorCode.ShouldBe(reason);
        finalState.ErrorScope.ShouldBe(AssociationReviewErrorScope.Load);
        finalState.Review.ShouldBeNull();
        finalState.SelectedCandidateId.ShouldBeNull();
        finalState.CorrectionRationale.ShouldBeEmpty();
        finalState.CurrentRound.ShouldBeNull();
        finalState.IsSubmitting.ShouldBeFalse();
        finalState.IsRefreshing.ShouldBeFalse();
    }

    /// <summary>An in-flight refresh completing successfully during local validation rejection must clear IsRefreshing.</summary>
    [Fact]
    public async Task BackgroundRefreshCompletingDuringLocalCorrectionRejectionNeverSticksIsRefreshingAsync()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var initial = StateOf(client) with { CorrectionRationale = "Bearer\nsecret-token" };
        var review = initial.Review.ShouldNotBeNull();
        var refresh = new LoadAssociationReviewAction(review.AssociationId, PreserveContentWhileRefreshing: true);
        FakeState state = new(AssociationReviewReducers.ReduceLoad(initial, refresh));
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        RecordingDispatcher dispatcher = new();
        client.PendingRoutingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task reading = effects.HandleLoadAsync(refresh, dispatcher);

        var submit = new SubmitAssociationCorrectionAction();
        state.Value = AssociationReviewReducers.ReduceCorrectionSubmitStarted(state.Value, submit);

        client.PendingRoutingRead.SetResult(new AssociationRoutingStatus
        {
            AssociationId = review.AssociationId,
            IntakeId = review.IntakeId,
            LifecycleState = LifecycleState.Associated,
            SourceVersion = review.ExpectedRevision,
            CurrentProjectId = review.CurrentProjectId,
            CorrectionTargetProjectIds = [.. review.CorrectionTargetProjectIds],
            MailboxAssociationContext = new() { State = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextState.Current },
            DecisionEvidenceFingerprint = review.DecisionEvidenceFingerprint,
            DisabledActionReasonCodes = [],
            Candidates = [],
            EvidenceRefs = [new Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference { EvidenceReference = "mailbox:source", EvidenceFingerprint = "fp", EvidenceKind = "source" }],
        });
        await reading.ConfigureAwait(true);
        var loaded = dispatcher.Actions.OfType<AssociationReviewLoadedAction>().ShouldHaveSingleItem();
        state.Value = AssociationReviewReducers.ReduceLoaded(state.Value, loaded);

        await effects.HandleCorrectionAsync(submit, dispatcher);
        var rejected = dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().ShouldHaveSingleItem();
        var finalState = AssociationReviewReducers.ReduceCorrectionRejected(state.Value, rejected);

        finalState.IsRefreshing.ShouldBeFalse();
        finalState.IsSubmitting.ShouldBeFalse();
        finalState.CurrentRound.ShouldBeNull();
        finalState.ValidationErrorCode.ShouldBe("association-review-note-invalid");
    }

    /// <summary>Even an unreadable or unfamiliar 409 must lock the old revision and request fresh authority.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnrecognizedCorrectionConflictLocksAndReloadsOnlyTheOriginalRouteAsync(bool unreadable)
    {
        RecordingClient typed = new()
        {
            LifecycleState = LifecycleState.Associated,
            SubmitException = new HexalithChatBotApiException<ProblemDetails>(
                "unknown conflict", 409, null, new Dictionary<string, IEnumerable<string>>(),
                new ProblemDetails { Code = "unknown-owner-conflict", Category = ProblemDetailsCategory.Conflict }, null),
        };
        var initial = StateOf(typed) with { CorrectionRationale = "private draft" };
        var review = initial.Review.ShouldNotBeNull();
        var original = new LoadAssociationReviewAction(review.AssociationId, review.IntakeId);
        var attempt = new SubmitAssociationCorrectionAction();
        var submitting = AssociationReviewReducers.ReduceCorrectionSubmitStarted(initial with { CurrentLoad = original }, attempt);
        using var handler = new UnreadableCorrectionResponseHandler(HttpStatusCode.Conflict);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.invalid/") };
        IChatBotClient client = unreadable ? new ChatBotClient(new Hexalith.ChatBot.Client.Generated.Client(http)) : typed;
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, submitting).HandleCorrectionAsync(attempt, dispatcher);
        (unreadable ? handler.SubmittedCommandId : typed.SubmittedCommandId).ShouldBe(attempt.CommandId);
        var failure = dispatcher.Actions.OfType<AssociationCorrectionSubmitFailedAction>().ShouldHaveSingleItem();
        failure.ErrorCode.ShouldNotBe("unknown-owner-conflict");
        var failed = AssociationReviewReducers.ReduceCorrectionFailed(submitting, failure);
        var reload = dispatcher.Actions.OfType<LoadAssociationReviewAction>().ShouldHaveSingleItem();
        reload.AssociationId.ShouldBe(review.AssociationId);
        reload.IntakeId.ShouldBe(review.IntakeId);
        failed.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(attempt.CommandId);
        failed.Review.ShouldBeNull();
        var loading = AssociationReviewReducers.ReduceLoad(failed, reload);
        var unchanged = AssociationReviewReducers.ReduceLoaded(loading, new(review) { OriginatingLoad = reload });
        unchanged.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(attempt.CommandId);
        var duplicate = new SubmitAssociationCorrectionAction();
        var retry = AssociationReviewReducers.ReduceCorrectionSubmitStarted(unchanged, duplicate);
        await EffectsFor(client, retry).HandleCorrectionAsync(duplicate, dispatcher);
        (unreadable ? handler.RequestCount : typed.SubmitCount).ShouldBe(1);

        var winner = review with { LifecycleState = "Correcting", SourceVersion = review.SourceVersion + 1 };
        var advanced = AssociationReviewReducers.ReduceLoaded(loading, new(winner) { OriginatingLoad = reload });
        advanced.CurrentRound.ShouldBeNull();
        advanced.Review.ShouldBeSameAs(winner);
        advanced.Review.ShouldNotBeNull().CanCorrect.ShouldBeFalse();
    }

    /// <summary>A preserved refresh started before correction cannot replace the subsequent outcome.</summary>
    /// <param name="denied">Whether the submission lost authorization instead of entering Correcting.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DelayedRefreshCannotRestorePreCorrectionReview(bool denied)
    {
        var initial = StateOf(new RecordingClient { LifecycleState = LifecycleState.Associated })
            with { CorrectionRationale = "private draft" };
        var review = initial.Review.ShouldNotBeNull();
        var refresh = new LoadAssociationReviewAction(review.AssociationId, PreserveContentWhileRefreshing: true);
        var refreshing = AssociationReviewReducers.ReduceLoad(initial, refresh);
        refreshing.IsRefreshing.ShouldBeTrue();
        refreshing.Review.ShouldBeSameAs(review);
        var submit = new SubmitAssociationCorrectionAction();
        var submitting = AssociationReviewReducers.ReduceCorrectionSubmitStarted(refreshing, submit);
        submitting.IsSubmitting.ShouldBeTrue();

        var successor = review with { LifecycleState = "Correcting", SourceVersion = review.SourceVersion + 1 };
        var settled = denied
            ? AssociationReviewReducers.ReduceCorrectionFailed(submitting,
                new("authorization_denied") { OriginatingLoad = submitting.CurrentLoad })
            : AssociationReviewReducers.ReduceCorrectionSubmitted(submitting,
                new(new(submit.CommandId, review.CorrelationId, null, "Correcting", successor)) { OriginatingLoad = submitting.CurrentLoad });
        var afterDelayedRead = AssociationReviewReducers.ReduceLoaded(settled, new(review) { OriginatingLoad = refresh });

        afterDelayedRead.IsRefreshing.ShouldBeFalse();
        afterDelayedRead.CorrectionRationale.ShouldBeEmpty();
        if (denied)
        {
            afterDelayedRead.Review.ShouldBeNull();
            afterDelayedRead.ErrorCode.ShouldBe("authorization_denied");
            afterDelayedRead.LastAcceptedOperation.ShouldBeNull();
        }
        else
        {
            afterDelayedRead.Review.ShouldBeSameAs(successor);
            afterDelayedRead.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe(submit.CommandId);
        }
    }

    /// <summary>Exercises the generated client's base exception when the gateway body is unreadable.</summary>
    /// <param name="status">HTTP status received by the generated client.</param>
    [Theory]
    [InlineData(HttpStatusCode.Accepted)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task UnreadableCorrectionResponsePurgesDeniedDataOrLocksOriginalIdentityAsync(HttpStatusCode status)
    {
        var initial = StateOf(new RecordingClient { LifecycleState = LifecycleState.Associated })
            with { CorrectionRationale = "private draft" };
        var attempt = new SubmitAssociationCorrectionAction();
        var submitting = AssociationReviewReducers.ReduceCorrectionSubmitStarted(initial, attempt);
        using var handler = new UnreadableCorrectionResponseHandler(status);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.invalid/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, submitting).HandleCorrectionAsync(attempt, dispatcher);
        handler.SubmittedCommandId.ShouldBe(attempt.CommandId);
        var failure = dispatcher.Actions.ShouldHaveSingleItem().ShouldBeOfType<AssociationCorrectionSubmitFailedAction>();
        var failed = AssociationReviewReducers.ReduceCorrectionFailed(submitting, failure);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            failure.IsAuthorityDenial.ShouldBeTrue();
            failed.ErrorCode.ShouldBe(status == HttpStatusCode.Unauthorized ? "authentication_denied" : "authorization_denied");
            failed.Review.ShouldBeNull();
            failed.CorrectionRationale.ShouldBeEmpty();
            failed.SelectedCandidateId.ShouldBeNull();
            failed.CurrentRound.ShouldBeNull();
            return;
        }

        failure.IsUncertainActiveOutcome.ShouldBeTrue();
        failed.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(attempt.CommandId);
        var review = initial.Review.ShouldNotBeNull();
        var reload = new LoadAssociationReviewAction(review.AssociationId);
        var refreshed = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(failed, reload), new(review) { OriginatingLoad = reload });
        refreshed.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(attempt.CommandId);
        refreshed.CorrectionRationale.ShouldBe(initial.CorrectionRationale);
        var duplicate = new SubmitAssociationCorrectionAction();
        var retry = AssociationReviewReducers.ReduceCorrectionSubmitStarted(refreshed, duplicate);
        await EffectsFor(client, retry).HandleCorrectionAsync(duplicate, dispatcher);
        handler.RequestCount.ShouldBe(1);
    }

    [Fact]
    public void FailedReconciliationPreservesDraftAndLocksTheOriginalCorrection()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var attempt = new SubmitAssociationCorrectionAction();
        var initial = StateOf(client) with { CorrectionRationale = "private draft" };
        var review = initial.Review.ShouldNotBeNull();
        var state = AssociationReviewReducers.ReduceCorrectionSubmitStarted(initial, attempt);
        state = AssociationReviewReducers.ReduceCorrectionFailed(state, new("timeout"));
        state = AssociationReviewReducers.ReduceLoad(state, new(review.AssociationId));
        state = AssociationReviewReducers.ReduceFailed(state, new("dependency_degraded"));
        state = AssociationReviewReducers.ReduceLoad(state, new(review.AssociationId));
        state = AssociationReviewReducers.ReduceLoaded(state, new(review));
        state.CurrentRound.ShouldNotBeNull().CorrectionCommandId.ShouldBe(attempt.CommandId);
        state.CorrectionRationale.ShouldBe(initial.CorrectionRationale);
        state.SelectedCandidateId.ShouldBe(initial.SelectedCandidateId);
    }

    /// <summary>A read-only user cannot use a scored candidate as a correction destination.</summary>
    [Fact]
    public async Task CorrectionRequiresIndependentTargetAuthorization()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        var initial = StateOf(client);
        var review = initial.Review! with { CorrectionTargetProjectIds = [] };
        review.CanCorrect.ShouldBeFalse();
        RecordingDispatcher dispatcher = new();
        await EffectsFor(client, initial with { Review = review }).HandleCorrectionAsync(new(), dispatcher);
        dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>()
            .ShouldHaveSingleItem().ValidationErrorCode.ShouldBe("target-unauthorized");
        client.SubmitCount.ShouldBe(0);
    }

    [Fact]
    public async Task CorrectionEffectShouldRequireATarget()
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(client, StateOf(client, selectedCandidateId: null));

        await effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher);

        dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>()
            .Single()
            .ValidationErrorCode.ShouldBe("correction-target-required");
    }

    [Theory]
    [InlineData(null, null, "correction-source-required")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FBB", null, "correction-target-unchanged")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FB9", "01ARZ3NDEKTSV4RRFFQ69G5FBB", "correction-target-unchanged")]
    public async Task CorrectionEffectRejectsMissingSourceAndUnchangedTargetBeforeSubmission(
        string? priorProjectId,
        string? correctedProjectId,
        string expectedCode)
    {
        RecordingClient client = new() { LifecycleState = LifecycleState.Associated };
        AssociationReviewState initial = StateOf(client, selectedCandidateId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        AssociationReviewState state = initial with
        {
            Review = initial.Review! with
            {
                CurrentProjectId = correctedProjectId ?? priorProjectId,
                PriorProjectId = priorProjectId,
                CorrectedProjectId = correctedProjectId,
            },
        };
        RecordingDispatcher dispatcher = new();
        AssociationReviewEffects effects = EffectsFor(client, state);

        await effects.HandleCorrectionAsync(new SubmitAssociationCorrectionAction(), dispatcher);

        client.SubmitCount.ShouldBe(0);
        dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>()
            .Single()
            .ValidationErrorCode.ShouldBe(expectedCode);
    }

    /// <summary>
    /// A code the surface has no text for must never reach the page. The catalog replaces it with the generic
    /// code rather than rendering server-controlled text.
    /// </summary>
    [Fact]
    public async Task LoadEffectShouldReplaceAnUnknownServerCodeWithTheGenericCode()
    {
        AssociationReviewEffects effects = EffectsThatThrow(new HexalithChatBotApiException<ProblemDetails>(
            "boom",
            500,
            response: null,
            headers: new Dictionary<string, IEnumerable<string>>(),
            result: new ProblemDetails { Code = "<script>alert(1)</script>" },
            innerException: null));
        RecordingDispatcher dispatcher = new();

        await effects.HandleLoadAsync(new LoadAssociationReviewAction("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), dispatcher);

        dispatcher.Actions.OfType<AssociationReviewFailedAction>()
            .Single()
            .ErrorCode.ShouldBe("generic_denial");
    }

    private static AssociationReviewEffects EffectsThatThrow(Exception exception)
    {
        AssociationReviewService service = new(new ThrowingClient(exception), AssociationReviewTestText.Create());
        return new AssociationReviewEffects(service, new FakeState(EmptyState));
    }

    private static AssociationReviewEffects EffectsFor(IChatBotClient client, AssociationReviewState state)
        => new(new AssociationReviewService(client, AssociationReviewTestText.Create()), new FakeState(state));

    private static AssociationReviewState EmptyState
        => new(false, false, null, null, string.Empty, string.Empty, null, null);

    private static AssociationReviewState StateOf(
        RecordingClient client,
        string? pendingDecisionCode = null,
        string? selectedCandidateId = "01ARZ3NDEKTSV4RRFFQ69G5FBB",
        string decisionNote = "")
    {
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = service
            .GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ")
            .GetAwaiter()
            .GetResult();
        client.ResetCounters();
        return EmptyState with
        {
            Review = review,
            SelectedCandidateId = selectedCandidateId,
            DecisionNote = decisionNote,
            PendingDecisionCode = pendingDecisionCode,
        };
    }

    private sealed class FakeState(AssociationReviewState value) : IState<AssociationReviewState>
    {
        public AssociationReviewState Value { get; set; } = value;

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class ThrowingClient(Exception exception) : IChatBotClient
    {
        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationStatus> GetOperationStatusAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(
            string associationId,
            string? correlationId = null,
            string? taskId = null,
            string? intakeId = null,
            CancellationToken cancellationToken = default)
            => throw exception;

        public Task<ProjectConversationResponse> GetProjectConversationAsync(
            string projectId,
            string? cursor = null,
            int pageSize = 25,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    /// <summary>A client that answers routing-status reads and records what was submitted.</summary>
    private sealed class RecordingClient : IChatBotClient
    {
        public Exception? SubmitException { get; init; }

        public LifecycleState LifecycleState { get; init; } = LifecycleState.NeedsReview;

        public int SubmitCount { get; private set; }

        public int RoutingReadCount { get; private set; }

        public TaskCompletionSource<AssociationRoutingStatus>? PendingRoutingRead { get; set; }

        public TaskCompletionSource<CommandSubmissionResponse>? PendingSubmit { get; set; }

        public IChatBotCommand? SubmittedCommand { get; private set; }

        public void ResetCounters() => SubmitCount = 0;

        public string? SubmittedCommandId { get; private set; }

        public Task<CommandSubmissionResponse> SubmitWithCommandIdAsync(
            IChatBotCommand command, string commandId, string? correlationId = null, string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api, CancellationToken cancellationToken = default)
        {
            SubmittedCommandId = commandId;
            return SubmitAsync(command, correlationId, taskId, origin, cancellationToken);
        }

        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
        {
            SubmitCount++;
            if (SubmitException is not null) throw SubmitException;
            SubmittedCommand = command;
            return PendingSubmit?.Task ?? Task.FromResult(SubmitResponse());
        }

        public CommandSubmissionResponse SubmitResponse()
            => new()
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAC",
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                TaskId = null,
                LifecycleState = LifecycleState,
            };

        public Task<OperationStatus> GetOperationStatusAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(
            string associationId,
            string? correlationId = null,
            string? taskId = null,
            string? intakeId = null,
            CancellationToken cancellationToken = default)
        {
            RoutingReadCount++;
            if (PendingRoutingRead is not null)
            {
                return PendingRoutingRead.Task;
            }

            Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference evidence = new()
            {
                EvidenceReference = "thread-token",
                EvidenceFingerprint = "fingerprint-1",
                EvidenceKind = "thread",
            };

            return Task.FromResult(new AssociationRoutingStatus
            {
                AssociationId = associationId,
                IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                SourceMailboxId = "mailbox-metadata",
                SourceConversationId = "conversation-metadata",
                LifecycleState = LifecycleState,
                Outcome = Hexalith.ChatBot.Client.Generated.AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = Hexalith.ChatBot.Client.Generated.AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.64,
                ReasonCodes = [Hexalith.ChatBot.Client.Generated.AssociationReasonCode.MultipleAuthorizedCandidates],
                Candidates =
                [
                    new Hexalith.ChatBot.Client.Generated.AssociationCandidate
                    {
                        ProjectId = "01ARZ3NDEKTSV4RRFFQ69G5FBB",
                        DisplayName = "Authorized candidate",
                        ConfidenceScore = 0.64,
                        Rank = 1,
                        ReasonCodes = [Hexalith.ChatBot.Client.Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                        EvidenceRefs = [evidence],
                        ConfidenceInputs = [],
                        RequiredEvidenceComplete = true,
                    },
                ],
                Exclusions = [],
                ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
                EvidenceRefs = [evidence],
                KernelVersion = "association-deterministic.kernel.m0.v1",
                DetectedAt = new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
                SourceProvenance = AssociationRoutingStatusSourceProvenance.M365MailboxIntake,
                RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
                RetentionClass = AssociationRoutingStatusRetentionClass.Collaboration_input,
                SchemaVersion = "chatbot.association-routing-status.v1",
                SourceVersion = 1,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                DisabledActionReasonCodes = [],
                NextActionReasonCodes = [ChatBotMessageCode.Association_ambiguous_routed],
                CurrentProjectId = "01ARZ3NDEKTSV4RRFFQ69G5FB9",
                CorrectionTargetProjectIds = ["01ARZ3NDEKTSV4RRFFQ69G5FBB"],
                MailboxAssociationContext = new() { State = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextState.Current },
                DecisionEvidenceFingerprint = "fingerprint-1",
            });
        }

        public Task<ProjectConversationResponse> GetProjectConversationAsync(
            string projectId,
            string? cursor = null,
            int pageSize = 25,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingDispatcher : IDispatcher
    {
        public List<object> Actions { get; } = [];

        public event EventHandler<ActionDispatchedEventArgs>? ActionDispatched;

        public void Dispatch(object action)
        {
            Actions.Add(action);
            ActionDispatched?.Invoke(this, new ActionDispatchedEventArgs(action));
        }
    }
}
