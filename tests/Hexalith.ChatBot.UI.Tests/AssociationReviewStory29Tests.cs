using System.Globalization;

using Fluxor;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.AssociationReview;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

public sealed class AssociationReviewStory29Tests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

    [Theory]
    [InlineData(401, ChatBotMessageCodes.AuthenticationDenied)]
    [InlineData(403, ChatBotMessageCodes.AuthorizationDenied)]
    public async Task F1_AuthorityDenialOnSubmitClearsReviewSelectionDraftAndReceiptImmediately(int statusCode, string expectedCode)
    {
        var review = CreateReview();
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = new MutableState(new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: review,
            SelectedCandidateId: "project-a",
            DecisionNote: "Private rationale draft",
            CorrectionRationale: "Private correction draft",
            ErrorCode: null,
            ValidationErrorCode: null,
            PendingDecisionCode: "choose-candidate",
            LastAcceptedOperation: new AssociationOperationIdentity("cmd-old", "corr-old", "task-old", "Proposed"))
        {
            CurrentLoad = load,
        });
        var client = new ControlledClient
        {
            OnSubmit = _ => throw new HexalithChatBotApiException<ProblemDetails>(
                "denied", statusCode, "denied", new Dictionary<string, IEnumerable<string>>(),
                new ProblemDetails { Code = expectedCode, Category = ProblemDetailsCategory.Authorization_denied }, null),
        };
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        var dispatcher = new RecordingDispatcher();

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        var failure = dispatcher.Actions.OfType<AssociationDecisionSubmitFailedAction>().ShouldHaveSingleItem();
        failure.ErrorCode.ShouldBe(expectedCode);
        failure.IsAuthorityDenial.ShouldBeTrue();

        AssociationReviewState reduced = AssociationReviewReducers.ReduceSubmitFailed(state.Value, failure);
        reduced.Review.ShouldBeNull();
        reduced.SelectedCandidateId.ShouldBeNull();
        reduced.DecisionNote.ShouldBe(string.Empty);
        reduced.CorrectionRationale.ShouldBe(string.Empty);
        reduced.LastAcceptedOperation.ShouldBeNull();
        reduced.PendingDecisionCode.ShouldBeNull();
        reduced.ErrorCode.ShouldBe(expectedCode);
        reduced.ErrorScope.ShouldBe(AssociationReviewErrorScope.Submit);
    }

    [Fact]
    public void F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry()
    {
        var review = CreateReview();
        var loaded = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(EmptyState(), new LoadAssociationReviewAction(AssociationId)),
            new AssociationReviewLoadedAction(review));
        loaded = AssociationReviewReducers.ReduceDecisionNote(loaded, new UpdateAssociationDecisionNoteAction("Sensitive note"));
        loaded = AssociationReviewReducers.ReduceSelected(loaded, new SelectAssociationCandidateAction("project-b"));
        loaded = loaded with { LastAcceptedOperation = new AssociationOperationIdentity("cmd-1", "corr-1", "task-1", "Proposed") };

        AssociationReviewState left = AssociationReviewReducers.ReduceLeave(loaded, new LeaveAssociationReviewAction(AssociationId));
        left.Review.ShouldBeNull();
        left.SelectedCandidateId.ShouldBeNull();
        left.DecisionNote.ShouldBe(string.Empty);
        left.CorrectionRationale.ShouldBe(string.Empty);
        left.LastAcceptedOperation.ShouldBeNull();
        left.CurrentLoad.ShouldBeNull();
        left.IsLoading.ShouldBeFalse();
        left.IsRefreshing.ShouldBeFalse();

        AssociationReviewState reentered = AssociationReviewReducers.ReduceLoad(left, new LoadAssociationReviewAction(AssociationId));
        reentered.IsLoading.ShouldBeTrue();
        reentered.Review.ShouldBeNull();
    }

    [Fact]
    public void F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen()
    {
        var review = CreateReview();
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(EmptyState(), load),
            new AssociationReviewLoadedAction(review) { OriginatingLoad = load });
        state = AssociationReviewReducers.ReduceDecisionNote(state, new UpdateAssociationDecisionNoteAction("Keep this draft"));
        state = AssociationReviewReducers.ReduceDecisionRequested(state, new RequestAssociationDecisionAction("defer"));
        state = AssociationReviewReducers.ReduceSubmitStarted(state);

        state = AssociationReviewReducers.ReduceSubmitFailed(
            state,
            new AssociationDecisionSubmitFailedAction(ChatBotMessageCodes.DependencyDegraded) { OriginatingLoad = load });

        state.IsSubmitting.ShouldBeFalse();
        state.Review.ShouldBeNull();
        state.RefusedDecision.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        state.DecisionNote.ShouldBe("Keep this draft");
        AssociationReviewReducers.ReduceDecisionRequested(state, new RequestAssociationDecisionAction("reject-all"))
            .PendingDecisionCode.ShouldBeNull();

        // Refresh returns the same open round -> unlocked with draft preserved.
        var refreshLoad = new LoadAssociationReviewAction(AssociationId);
        var refreshing = AssociationReviewReducers.ReduceLoad(state, refreshLoad);
        var recovered = AssociationReviewReducers.ReduceLoaded(refreshing, new AssociationReviewLoadedAction(review) { OriginatingLoad = refreshLoad });
        recovered.RefusedDecision.ShouldBeNull();
        recovered.Review.ShouldBeSameAs(review);
        recovered.DecisionNote.ShouldBe("Keep this draft");
    }

    [Fact]
    public void Q5_OffRouteTimeoutStampsOtherRoundAndRecoversAfterReturnAndRefresh()
    {
        var review = CreateReview();
        var otherReview = review with { AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FB8" };
        var loadA = new LoadAssociationReviewAction(AssociationId);
        var state = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(EmptyState(), loadA),
            new AssociationReviewLoadedAction(review) { OriginatingLoad = loadA });
        state = AssociationReviewReducers.ReduceDecisionRequested(state, new RequestAssociationDecisionAction("defer"));
        state = AssociationReviewReducers.ReduceSubmitStarted(state);

        // Navigate away to another association while submission is in flight.
        var loadB = new LoadAssociationReviewAction(otherReview.AssociationId);
        state = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(state, loadB),
            new AssociationReviewLoadedAction(otherReview) { OriginatingLoad = loadB });
        state.OtherRounds.ContainsKey(AssociationId).ShouldBeTrue();
        state.OtherRounds[AssociationId].Code.ShouldBeNull();

        // Late timeout / DependencyDegraded arrives while on route B: stamps OtherRounds[A] without disturbing route B.
        state = AssociationReviewReducers.ReduceSubmitFailed(
            state,
            new AssociationDecisionSubmitFailedAction(ChatBotMessageCodes.DependencyDegraded) { OriginatingLoad = loadA });
        state.Review.ShouldBeSameAs(otherReview);
        state.ErrorCode.ShouldBeNull();
        state.OtherRounds[AssociationId].Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        state.OtherRounds[AssociationId].OriginatingLoad.ShouldBeNull();

        // Return to route A: CurrentRound carries the stamped uncertain code (NOT stranded in AwaitingProjection),
        // and the fresh authorized read unlocks the still-open round.
        var returnLoad = new LoadAssociationReviewAction(AssociationId);
        var returning = AssociationReviewReducers.ReduceLoad(state, returnLoad);
        returning.RefusedDecision.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        returning.AwaitingProjection.ShouldBeNull();

        var recovered = AssociationReviewReducers.ReduceLoaded(
            returning,
            new AssociationReviewLoadedAction(review) { OriginatingLoad = returnLoad });
        recovered.RefusedDecision.ShouldBeNull();
        recovered.Review.ShouldBeSameAs(review);
    }

    [Theory]
    [InlineData(401, ChatBotMessageCodes.AuthenticationDenied)]
    [InlineData(403, ChatBotMessageCodes.AuthorizationDenied)]
    public async Task Q8_LoadPath401And403MapToAuthorityDenialAndClearLastAcceptedOperationEvenWhileAwaitingProjection(
        int statusCode,
        string expectedCode)
    {
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = new MutableState(new AssociationReviewState(
            IsLoading: true,
            IsSubmitting: false,
            Review: null,
            SelectedCandidateId: null,
            DecisionNote: string.Empty,
            CorrectionRationale: string.Empty,
            ErrorCode: null,
            ValidationErrorCode: null,
            LastAcceptedOperation: new AssociationOperationIdentity("cmd-prev", "corr-prev", "task-prev", "Proposed"))
        {
            CurrentLoad = load,
            CurrentRound = new AssociationReviewRound(AssociationId, IntakeId, 1),
        });
        var client = new ControlledClient
        {
            OnRead = (_, _) => throw new HexalithChatBotApiException<ProblemDetails>(
                "denied with generic code", statusCode, "denied", new Dictionary<string, IEnumerable<string>>(),
                new ProblemDetails { Code = ChatBotMessageCodes.GenericDenial, Category = ProblemDetailsCategory.Internal_error }, null),
        };
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        var dispatcher = new RecordingDispatcher();

        await effects.HandleLoadAsync(load, dispatcher);

        var failure = dispatcher.Actions.OfType<AssociationReviewFailedAction>().ShouldHaveSingleItem();
        failure.ErrorCode.ShouldBe(expectedCode);

        AssociationReviewState reduced = AssociationReviewReducers.ReduceFailed(state.Value, failure);
        reduced.LastAcceptedOperation.ShouldBeNull();
        reduced.CurrentRound.ShouldBeNull();
        reduced.RefreshedAfterConflict.ShouldBeFalse();
        reduced.Review.ShouldBeNull();
        reduced.ErrorCode.ShouldBe(expectedCode);
        reduced.ErrorScope.ShouldBe(AssociationReviewErrorScope.Load);
    }

    [Theory]
    [InlineData(ChatBotMessageCodes.AuthenticationDenied)]
    [InlineData(ChatBotMessageCodes.AuthorizationDenied)]
    public void AuthorityDenialInLoadAndCorrectionReducersClearsCurrentRoundAndConflictFlag(string denialCode)
    {
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: CreateReview(),
            SelectedCandidateId: "project-a",
            DecisionNote: "private",
            CorrectionRationale: "private",
            ErrorCode: null,
            ValidationErrorCode: null,
            LastAcceptedOperation: new AssociationOperationIdentity("cmd-1", "corr-1", "task-1", "Proposed"))
        {
            CurrentLoad = load,
            CurrentRound = new AssociationReviewRound(AssociationId, IntakeId, 1),
            RefreshedAfterConflict = true,
        };

        AssociationReviewState loadDenied = AssociationReviewReducers.ReduceFailed(
            state,
            new AssociationReviewFailedAction(denialCode) { OriginatingLoad = load });
        loadDenied.CurrentRound.ShouldBeNull();
        loadDenied.RefreshedAfterConflict.ShouldBeFalse();
        loadDenied.LastAcceptedOperation.ShouldBeNull();

        AssociationReviewState correctionDenied = AssociationReviewReducers.ReduceCorrectionFailed(
            state,
            new AssociationCorrectionSubmitFailedAction(denialCode) { OriginatingLoad = load });
        correctionDenied.CurrentRound.ShouldBeNull();
        correctionDenied.RefreshedAfterConflict.ShouldBeFalse();
        correctionDenied.LastAcceptedOperation.ShouldBeNull();
    }

    [Fact]
    public async Task PerLoadInFlightGuardsAllowRouteBToSubmitWhileRouteAIsInFlight()
    {
        var reviewA = CreateReview();
        var reviewB = reviewA with { AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FB8" };
        var loadA = new LoadAssociationReviewAction(reviewA.AssociationId);
        var loadB = new LoadAssociationReviewAction(reviewB.AssociationId);

        TaskCompletionSource<CommandSubmissionResponse> gateA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CommandSubmissionResponse> gateB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int submitCount = 0;
        var client = new ControlledClient
        {
            OnSubmit = command =>
            {
                Interlocked.Increment(ref submitCount);
                return command is Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject assoc && assoc.AssociationId == reviewA.AssociationId
                    ? gateA.Task
                    : gateB.Task;
            },
        };

        var state = new MutableState(AssociationReviewReducers.ReduceSubmitStarted(
            AssociationReviewReducers.ReduceDecisionRequested(
                AssociationReviewReducers.ReduceSelected(
                    AssociationReviewReducers.ReduceLoaded(
                        AssociationReviewReducers.ReduceLoad(EmptyState(), loadA),
                        new AssociationReviewLoadedAction(reviewA) { OriginatingLoad = loadA }),
                    new SelectAssociationCandidateAction("project-a")),
                new RequestAssociationDecisionAction("choose-candidate"))));
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        var dispatcher = new RecordingDispatcher();

        Task submitA = effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
        // Duplicate confirm on same load A is suppressed (F7).
        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
        Volatile.Read(ref submitCount).ShouldBe(1);

        // Navigate to route B while A is still in flight and confirm on B -> must NOT deadlock!
        state.Value = AssociationReviewReducers.ReduceSubmitStarted(
            AssociationReviewReducers.ReduceDecisionRequested(
                AssociationReviewReducers.ReduceSelected(
                    AssociationReviewReducers.ReduceLoaded(
                        AssociationReviewReducers.ReduceLoad(state.Value, loadB),
                        new AssociationReviewLoadedAction(reviewB) { OriginatingLoad = loadB }),
                    new SelectAssociationCandidateAction("project-a")),
                new RequestAssociationDecisionAction("choose-candidate")));

        Task submitB = effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
        Volatile.Read(ref submitCount).ShouldBe(2);

        var ok = new CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
            AcceptedAt = DateTimeOffset.UtcNow,
        };
        gateB.SetResult(ok);
        await submitB.ConfigureAwait(true);
        dispatcher.Actions.OfType<AssociationDecisionSubmittedAction>().Count(a => ReferenceEquals(a.OriginatingLoad, loadB)).ShouldBe(1);

        gateA.SetResult(ok);
        await submitA.ConfigureAwait(true);
    }

    [Fact]
    public async Task ConfirmedDecisionValidationRejectionSetsFocusSummaryAndAdvancesFailureActivation()
    {
        var expiredReview = CreateReview("expired");
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = new MutableState(new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: expiredReview,
            SelectedCandidateId: "project-a",
            DecisionNote: string.Empty,
            CorrectionRationale: string.Empty,
            ErrorCode: null,
            ValidationErrorCode: null,
            PendingDecisionCode: "choose-candidate")
        {
            CurrentLoad = load,
            FailureActivation = 2,
        });
        var effects = new AssociationReviewEffects(new AssociationReviewService(new ControlledClient(), AssociationReviewTestText.Create()), state);
        var dispatcher = new RecordingDispatcher();

        await effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        var rejected = dispatcher.Actions.OfType<AssociationDecisionValidationRejectedAction>().ShouldHaveSingleItem();
        rejected.ValidationErrorCode.ShouldBe("evidence-expired");
        rejected.FocusSummary.ShouldBeTrue();

        AssociationReviewState reduced = AssociationReviewReducers.ReduceDecisionRejected(state.Value, rejected);
        reduced.ValidationErrorCode.ShouldBe("evidence-expired");
        reduced.FailureActivation.ShouldBe(3);
    }

    [Theory]
    [InlineData(true, null, "capture-digest", "submit-in-flight")]
    [InlineData(false, "not-authorized", "capture-digest", "not-authorized")]
    [InlineData(false, "policy-blocked", "capture-digest", "policy-blocked")]
    [InlineData(false, "projection-pending", "capture-digest", "projection-pending")]
    [InlineData(false, "audit-unavailable", "capture-digest", "audit-unavailable")]
    [InlineData(false, null, null, "evidence-expired")]
    [InlineData(false, null, "capture-digest", "awaiting-other-actor")]
    public void DeferredIneligibleResumePrioritizesSubmittingServerBlocksAndFreshnessOverAwaitingOtherActor(
        bool isSubmitting,
        string? serverReason,
        string? evidenceFingerprint,
        string expectedReason)
    {
        var review = CreateReview("expired") with
        {
            LifecycleState = "Deferred",
            CanResume = false,
            DecisionEvidenceFingerprint = evidenceFingerprint,
            DisabledActionReasonCodes = serverReason is null ? [] : [serverReason],
            Evidence = [new AssociationEvidenceModel("mailbox:ref", "fp-1", "subject", ChatBotEvidenceState.Unavailable, "Expired") { FreshnessState = "expired" }],
        };

        AssociationReviewActionPolicy.DisabledReason(review, "resume", isSubmitting, null).ShouldBe(expectedReason);
    }

    [Fact]
    public async Task F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult()
    {
        var review = CreateReview();
        var load = new LoadAssociationReviewAction(AssociationId);
        var state = new MutableState(AssociationReviewReducers.ReduceSubmitStarted(
            AssociationReviewReducers.ReduceDecisionRequested(
                AssociationReviewReducers.ReduceSelected(
                    AssociationReviewReducers.ReduceLoaded(
                        AssociationReviewReducers.ReduceLoad(EmptyState(), load),
                        new AssociationReviewLoadedAction(review) { OriginatingLoad = load }),
                    new SelectAssociationCandidateAction("project-a")),
                new RequestAssociationDecisionAction("choose-candidate"))));

        // Reducer guard: second confirm while submitting is a no-op.
        AssociationReviewReducers.ReduceSubmitStarted(state.Value).ShouldBeSameAs(state.Value);

        TaskCompletionSource<CommandSubmissionResponse> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int submitCount = 0;
        var client = new ControlledClient
        {
            OnSubmit = _ =>
            {
                Interlocked.Increment(ref submitCount);
                return gate.Task;
            },
        };
        var effects = new AssociationReviewEffects(new AssociationReviewService(client, AssociationReviewTestText.Create()), state);
        var dispatcher = new RecordingDispatcher();

        Task first = effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);
        Task second = effects.HandleConfirmedDecisionAsync(new ConfirmAssociationDecisionAction(), dispatcher);

        gate.SetResult(new CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FTK",
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
            AcceptedAt = DateTimeOffset.UtcNow,
        });
        await Task.WhenAll(first, second);

        submitCount.ShouldBe(1);
        dispatcher.Actions.OfType<AssociationDecisionSubmittedAction>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale()
    {
        IChatBotCommand? captured = null;
        var client = new ControlledClient
        {
            OnSubmit = command =>
            {
                captured = command;
                return Task.FromResult(new CommandSubmissionResponse
                {
                    CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
                    CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                    LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
                    AcceptedAt = DateTimeOffset.UtcNow,
                });
            },
        };
        var service = new AssociationReviewService(client, AssociationReviewTestText.Create());
        var review = CreateReview();

        await service.SubmitDecisionAsync(
            review,
            "choose-candidate",
            "project-a",
            "  First line  \r\n\tSecond   line  ",
            TestContext.Current.CancellationToken);

        var submitted = captured.ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject>();
        submitted.DecisionNote.ShouldBe("First line\nSecond line");
        AssociationNotePolicy.TryNormalize(submitted.DecisionNote, out string? replayed).ShouldBeTrue();
        replayed.ShouldBe(submitted.DecisionNote);

        var unsafeFailure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", "project-a", "Bearer\ncredential", TestContext.Current.CancellationToken));
        unsafeFailure.Message.ShouldBe("association-review-note-invalid");

        var controlFailure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", "project-a", "line1\u0007line2", TestContext.Current.CancellationToken));
        controlFailure.Message.ShouldBe("association-review-note-invalid");
    }

    [Fact]
    public void BackgroundRefreshPreservesReviewMountedAndExpiredEvidenceDisablesConfirmWithEvidenceExpired()
    {
        DateTimeOffset observed = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var freshReview = CreateReview("fresh", observed);
        var initialLoad = new LoadAssociationReviewAction(AssociationId);
        var state = AssociationReviewReducers.ReduceLoaded(
            AssociationReviewReducers.ReduceLoad(EmptyState(), initialLoad),
            new AssociationReviewLoadedAction(freshReview) { OriginatingLoad = initialLoad });
        state = AssociationReviewReducers.ReduceSelected(state, new SelectAssociationCandidateAction("project-a"));

        var bgLoad = new LoadAssociationReviewAction(AssociationId, PreserveContentWhileRefreshing: true);
        var refreshing = AssociationReviewReducers.ReduceLoad(state, bgLoad);
        refreshing.IsLoading.ShouldBeFalse();
        refreshing.IsRefreshing.ShouldBeTrue();
        refreshing.Review.ShouldBeSameAs(freshReview);
        refreshing.SelectedCandidateId.ShouldBe("project-a");

        var expiredReview = CreateReview("expired", observed.AddMinutes(31));
        var updated = AssociationReviewReducers.ReduceLoaded(refreshing, new AssociationReviewLoadedAction(expiredReview) { OriginatingLoad = bgLoad });
        updated.IsLoading.ShouldBeFalse();
        updated.IsRefreshing.ShouldBeFalse();
        updated.SelectedCandidateId.ShouldBe("project-a");
        AssociationReviewActionPolicy.DisabledReason(updated.Review!, "choose-candidate", false, updated.SelectedCandidate)
            .ShouldBe("evidence-expired");
    }

    [Fact]
    public async Task EvidenceWithoutPerReferenceObservedAtFallsBackToDetectedAtUnlessRestricted()
    {
        DateTimeOffset detected = new(2026, 12, 19, 8, 30, 0, TimeSpan.Zero);
        var client = new ControlledClient
        {
            OnRead = (associationId, intakeId) => new AssociationRoutingStatus
            {
                AssociationId = associationId,
                IntakeId = intakeId ?? IntakeId,
                SourceMailboxId = "mailbox-001",
                SourceConversationId = "conv-001",
                LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.NeedsReview,
                Outcome = Hexalith.ChatBot.Client.Generated.AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = Hexalith.ChatBot.Client.Generated.AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.72,
                ReasonCodes = [Hexalith.ChatBot.Client.Generated.AssociationReasonCode.MultipleAuthorizedCandidates],
                Candidates =
                [
                    new Hexalith.ChatBot.Client.Generated.AssociationCandidate
                    {
                        ProjectId = "project-a",
                        DisplayName = "Project Alpha",
                        ConfidenceScore = 0.72,
                        Rank = 1,
                        ReasonCodes = [Hexalith.ChatBot.Client.Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                        EvidenceRefs =
                        [
                            new Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference
                            {
                                EvidenceReference = "ref-fresh-no-ts",
                                EvidenceFingerprint = "fp-1",
                                EvidenceKind = "subject",
                                FreshnessState = AssociationEvidenceReferenceFreshnessState.Fresh,
                                VisibilityState = AssociationEvidenceReferenceVisibilityState.Available,
                                RedactionState = AssociationEvidenceReferenceRedactionState.Metadata_only,
                            },
                            new Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference
                            {
                                EvidenceReference = "ref-redacted",
                                EvidenceFingerprint = "fp-2",
                                EvidenceKind = "subject",
                                FreshnessState = AssociationEvidenceReferenceFreshnessState.Fresh,
                                VisibilityState = AssociationEvidenceReferenceVisibilityState.Redacted,
                                RedactionState = AssociationEvidenceReferenceRedactionState.Redacted,
                            },
                        ],
                        ConfidenceInputs = [],
                        RequiredEvidenceComplete = true,
                    },
                ],
                Exclusions = [],
                ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
                EvidenceRefs = [],
                KernelVersion = "association-deterministic.kernel.m0.v1",
                DetectedAt = detected,
                SourceProvenance = AssociationRoutingStatusSourceProvenance.M365MailboxIntake,
                RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
                RetentionClass = AssociationRoutingStatusRetentionClass.Collaboration_input,
                SchemaVersion = "chatbot.association-routing-status.v1",
                SourceVersion = 1,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                DisabledActionReasonCodes = [],
                NextActionReasonCodes = [],
            },
        };

        var service = new AssociationReviewService(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync(AssociationId, null, TestContext.Current.CancellationToken);

        AssociationEvidenceModel fresh = review.Candidates.Single().Evidence[0];
        fresh.FreshnessState.ShouldBe("fresh");
        fresh.ObservedAtUtc.ShouldBe(detected);
        fresh.IsRestricted.ShouldBeFalse();

        AssociationEvidenceModel redacted = review.Candidates.Single().Evidence[1];
        redacted.IsRestricted.ShouldBeTrue();
        redacted.ObservedAtUtc.ShouldBeNull();
    }

    [Theory]
    [InlineData("en", "auto", "Auto-eligible band")]
    [InlineData("en", "ambiguous", "Ambiguous review band")]
    [InlineData("en", "fail-closed", "Fail-closed review band")]
    [InlineData("fr", "auto", "Bande éligible automatique")]
    [InlineData("fr", "ambiguous", "Bande de revue ambiguë")]
    [InlineData("fr", "fail-closed", "Bande sécurisée en revue")]
    public void ConfidenceBandLabelMapsCanonicalWireBandsInEnglishAndFrench(string cultureName, string wireBand, string expected)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            ChatBotUiTextLocalizer localizer = AssociationReviewTestText.Create();
            localizer.ConfidenceBandLabel(wireBand).ShouldBe(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static AssociationReviewState EmptyState()
        => new(false, false, null, null, string.Empty, string.Empty, null, null);

    private static AssociationReviewModel CreateReview(string freshness = "fresh", DateTimeOffset? observedAt = null)
    {
        ChatBotEvidenceState evidenceState = freshness == "fresh" ? ChatBotEvidenceState.Available : ChatBotEvidenceState.Unavailable;
        AssociationEvidenceModel evidenceA = new("mailbox:project-a", "fp-a", "subject", evidenceState, freshness == "fresh" ? string.Empty : "Expired")
        {
            FreshnessState = freshness,
            ObservedAtUtc = observedAt ?? new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            IsRestricted = false,
        };
        AssociationEvidenceModel evidenceB = new("mailbox:project-b", "fp-b", "thread", ChatBotEvidenceState.Available, string.Empty)
        {
            FreshnessState = "fresh",
            ObservedAtUtc = observedAt ?? new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            IsRestricted = false,
        };
        return new AssociationReviewModel(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            "NeedsReview",
            "candidates-generated",
            "ambiguous",
            0.78,
            ["multiple-authorized-candidates"],
            [
                new AssociationCandidateModel("project-a", "Project Alpha", 0.78, 1, ["explicit-project-identifier-matched"], [evidenceA], true),
                new AssociationCandidateModel("project-b", "Project Beta", 0.65, 2, ["conversation-thread-matched"], [evidenceB], true),
            ],
            [evidenceA, evidenceB],
            [],
            ["association_ambiguous_routed"],
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 12, 19, 9, 55, 0, TimeSpan.Zero),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW")
        {
            MailboxAssociationContext = new MailboxAssociationContextStatus
            {
                State = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextState.Current,
                SourceVersion = 1,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                NextSafeAction = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextNextAction.None,
            },
            DecisionEvidenceFingerprint = "capture-digest",
        };
    }

    private sealed class MutableState(AssociationReviewState initial) : IState<AssociationReviewState>
    {
        public AssociationReviewState Value { get; set; } = initial;

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class RecordingDispatcher : IDispatcher
    {
        public List<object> Actions { get; } = [];

        public event EventHandler<ActionDispatchedEventArgs>? ActionDispatched
        {
            add { }
            remove { }
        }

        public void Dispatch(object action) => Actions.Add(action);
    }

    private sealed class ControlledClient : IChatBotClient
    {
        public Func<IChatBotCommand, Task<CommandSubmissionResponse>>? OnSubmit { get; init; }

        public Func<string, string?, AssociationRoutingStatus>? OnRead { get; init; }

        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
            => OnSubmit is not null
                ? OnSubmit(command)
                : throw new NotSupportedException();

        public Task<OperationStatus> GetOperationStatusAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(string associationId, string? correlationId = null, string? taskId = null, string? intakeId = null, CancellationToken cancellationToken = default)
            => OnRead is not null
                ? Task.FromResult(OnRead(associationId, intakeId))
                : Task.FromResult(new AssociationRoutingStatus
            {
                AssociationId = associationId,
                IntakeId = intakeId ?? IntakeId,
                SourceMailboxId = "mailbox-001",
                SourceConversationId = "conv-001",
                LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Associated,
                Outcome = Hexalith.ChatBot.Client.Generated.AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = Hexalith.ChatBot.Client.Generated.AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.78,
                ReasonCodes = [Hexalith.ChatBot.Client.Generated.AssociationReasonCode.MultipleAuthorizedCandidates],
                Candidates = [],
                Exclusions = [],
                ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
                EvidenceRefs = [],
                KernelVersion = "association-deterministic.kernel.m0.v1",
                DetectedAt = DateTimeOffset.UtcNow,
                SourceProvenance = AssociationRoutingStatusSourceProvenance.M365MailboxIntake,
                RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
                RetentionClass = AssociationRoutingStatusRetentionClass.Collaboration_input,
                SchemaVersion = "chatbot.association-routing-status.v1",
                SourceVersion = 2,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                DisabledActionReasonCodes = [],
                NextActionReasonCodes = [],
            });

        public Task<ProjectConversationResponse> GetProjectConversationAsync(string projectId, string? cursor = null, int pageSize = 25, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
