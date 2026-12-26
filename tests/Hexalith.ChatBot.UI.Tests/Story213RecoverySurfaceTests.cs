using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.ChatBot.UI.State.GovernedOperations;

using Shouldly;

using Commands = Hexalith.ChatBot.Contracts.Commands;
using ContractSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 2.13 AC5, AC8, Note 1, and Note 2 unit/service tests for UI recovery status projection,
/// linked reprocess command construction, and read-only governed operation detail parity.
/// </summary>
public sealed class Story213RecoverySurfaceTests
{
    private const string PredecessorId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string ReservedSuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5F99";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FBA";
    private const string DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5F88";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly string CaptureFingerprint = new('a', 64);

    [Fact]
    public async Task ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot()
    {
        // Note 1: Skipped at revision 1 (slot for round 0) then annotated at revision 2.
        // The server sends DecisionSlotId = ForRound(PredecessorId, 0) while SourceVersion = 2.
        string expectedSkipSlot = AssociationDecisionSlot.ForRound(PredecessorId, 0);
        RecordingClient client = new(status =>
        {
            status.AssociationId = PredecessorId;
            status.IntakeId = IntakeId;
            status.LifecycleState = LifecycleState.Skipped;
            status.SourceVersion = 2; // Advanced by a later annotation; original skip was rev 1 (round 0).
            status.DecisionEnvelopeId = DecisionEnvelopeId;
            status.DecisionSlotId = expectedSkipSlot;
            status.DecisionEvidenceFingerprint = CaptureFingerprint;
            status.SuccessorAssociationId = ReservedSuccessorId;
            status.CanReprocess = true;
            status.IsTerminal = true;
            status.FailureClassification = RecoveryFailureClassificationState.Skipped;
            status.OperationalState = OperationalStatusIndicator.Terminal;
            status.RetryEligible = false;
            status.RetryProfileVersion = "retry-profile.v1";
            status.SafeNextAction = "linked-successor";
            status.MailboxAssociationContext = new MailboxAssociationContextStatus
            {
                State = MailboxAssociationContextState.Current,
                SourceVersion = 2,
                CorrelationId = CorrelationId,
                NextSafeAction = MailboxAssociationContextNextAction.None,
            };
        });

        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync(PredecessorId, TestContext.Current.CancellationToken);

        review.IsTerminal.ShouldBeTrue();
        review.IsTerminalFailure.ShouldBeTrue();
        review.CanReprocess.ShouldBeTrue();
        review.HasRecoveryStatus.ShouldBeTrue();
        review.SuccessorAssociationId.ShouldBe(ReservedSuccessorId);
        review.LastDecisionSlotId.ShouldBe(expectedSkipSlot);
        review.FailureClassification.ShouldBe("skipped");
        review.OperationalState.ShouldBe("terminal");
        review.RetryEligible.ShouldBe(false);
        review.RetryProfileVersion.ShouldBe("retry-profile.v1");
        review.AllowsDecision("reprocess").ShouldBeTrue();
        AssociationReviewActionPolicy.DisabledReason(review, "reprocess", false, null).ShouldBeEmpty();

        AssociationDecisionSubmitResult submitted = await service.SubmitDecisionAsync(
            review,
            "reprocess",
            selectedCandidateId: null,
            decisionNote: null,
            new AssociationDecisionInputs { Reason = "policy-updated" },
            TestContext.Current.CancellationToken);

        submitted.CommandId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FCM");
        Commands.ReprocessEmailAssociation command = client.Submissions.ShouldHaveSingleItem()
            .ShouldBeOfType<Commands.ReprocessEmailAssociation>();
        command.PredecessorAssociationId.ShouldBe(PredecessorId);
        command.SuccessorAssociationId.ShouldBe(ReservedSuccessorId);
        command.IntakeId.ShouldBe(IntakeId);
        command.PredecessorDecisionEnvelopeId.ShouldBe(DecisionEnvelopeId);
        command.DecisionSlotId.ShouldBe(expectedSkipSlot);
        command.ExpectedRevision.ShouldBe(2);
        command.CandidateEvidenceFingerprint.ShouldBe(CaptureFingerprint);
        command.Reason.ShouldBe("policy-updated");
    }

    [Fact]
    public async Task ReprocessFromTerminalFailedWorkflowShouldMintFreshSuccessorUlidAndMapRescoredFlag()
    {
        RecordingClient client = new(status =>
        {
            status.AssociationId = PredecessorId;
            status.IntakeId = IntakeId;
            status.LifecycleState = LifecycleState.Failed;
            status.SourceVersion = 1;
            status.DecisionEnvelopeId = DecisionEnvelopeId;
            status.DecisionEvidenceFingerprint = CaptureFingerprint;
            status.CanReprocess = true;
            status.IsTerminal = true;
            status.FailureReasonCode = ChatBotMessageCode.Association_failed;
            status.FailureClassification = RecoveryFailureClassificationState.Failed;
            status.OperationalState = OperationalStatusIndicator.Blocked;
            status.RetryProfileVersion = "retry-profile.v1";
            status.RetryCount = 3;
            status.MaxAttempts = 4;
            status.RetryEligible = false;
            status.RescoredOnResume = true;
            status.MailboxAssociationContext = new MailboxAssociationContextStatus
            {
                State = MailboxAssociationContextState.Current,
                SourceVersion = 1,
                CorrelationId = CorrelationId,
                NextSafeAction = MailboxAssociationContextNextAction.None,
            };
        });

        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync(PredecessorId, TestContext.Current.CancellationToken);

        review.FailureReasonCode.ShouldBe("association_failed");
        review.FailureClassification.ShouldBe("failed");
        review.OperationalState.ShouldBe("blocked");
        review.RescoredOnResume.ShouldBeTrue();
        review.RetryCount.ShouldBe(3);
        review.MaxAttempts.ShouldBe(4);

        _ = await service.SubmitDecisionAsync(
            review,
            "reprocess",
            selectedCandidateId: null,
            decisionNote: null,
            new AssociationDecisionInputs { Reason = "dependency-recovered" },
            TestContext.Current.CancellationToken);

        Commands.ReprocessEmailAssociation command = client.Submissions.ShouldHaveSingleItem()
            .ShouldBeOfType<Commands.ReprocessEmailAssociation>();
        command.PredecessorAssociationId.ShouldBe(PredecessorId);
        command.SuccessorAssociationId.ShouldNotBe(PredecessorId);
        command.SuccessorAssociationId.ShouldNotBe(IntakeId);
        AssociationWorkflowId.TryParse(command.SuccessorAssociationId, out _).ShouldBeTrue();
        command.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(PredecessorId, 0));
    }

    [Fact]
    public void ReprocessActionPolicyShouldBlockUnauthorizedOrAlreadySupersededTerminalRecords()
    {
        AssociationReviewModel blocked = new(
            PredecessorId, IntakeId, "mbx-1", "conv-1", null, "Skipped", "skipped", "fail-closed", 0,
            [], [], [], ["not-authorized"], [], "policy-v1", "kernel-v1", DateTimeOffset.UtcNow,
            "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema-v1", 1, CorrelationId)
        {
            DecisionEnvelopeId = DecisionEnvelopeId,
            DecisionEvidenceFingerprint = CaptureFingerprint,
            CanReprocess = true,
        };

        AssociationReviewActionPolicy.DisabledReason(blocked, "reprocess", false, null).ShouldBe("not-authorized");

        AssociationReviewModel cannotReprocess = blocked with { CanReprocess = false, DisabledActionReasonCodes = [] };
        cannotReprocess.AllowsDecision("reprocess").ShouldBeFalse();
        AssociationReviewActionPolicy.DisabledReason(cannotReprocess, "reprocess", false, null).ShouldBe("terminal-state");
    }

    [Fact]
    public async Task GovernedOperationServiceShouldProjectStory213RecoveryMetadataWhileStayingReadOnly()
    {
        const string operationId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string successorOpId = "01ARZ3NDEKTSV4RRFFQ69G5F77";
        RecordingClient client = new(
            configureOperationStatus: status =>
            {
                status.OperationId = operationId;
                status.CommandId = operationId;
                status.CorrelationId = CorrelationId;
                status.ExecutionState = CommandExecutionState.Failed;
                status.ProjectionState = CommandProjectionState.Projected;
                status.CanonicalRevision = 2;
                status.Origin = SurfaceOrigin.Worker;
                status.ReasonCode = ChatBotMessageCode.Retry_exhausted;
                status.TerminalReason = ChatBotMessageCode.Retry_exhausted;
                status.RetryCount = 8;
                status.MaxAttempts = 9;
                status.RetryEligible = false;
                status.SuccessorOperationId = successorOpId;
                status.RetryProfileVersion = "retry-profile.v1";
                status.FailureClassification = RecoveryFailureClassificationState.Failed;
                status.OperationalState = OperationalStatusIndicator.Terminal;
                status.IsTerminal = true;
                status.SafeNextActions = [ChatBotMessageNextAction.RetryLater, ChatBotMessageNextAction.Escalate];
            });

        GovernedOperationDetailModel? detail = await new GovernedOperationService(client)
            .GetOperationDetailAsync(operationId, TestContext.Current.CancellationToken);

        detail.ShouldNotBeNull();
        detail.SuccessorOperationId.ShouldBe(successorOpId);
        detail.RetryProfileVersion.ShouldBe("retry-profile.v1");
        detail.FailureClassification.ShouldBe("failed");
        detail.OperationalState.ShouldBe("terminal");
        detail.IsTerminal.ShouldBe(true);
        // Story 1.10 read-only invariant preserved: RetryLater is withheld and zero commands are submitted.
        detail.SafeNextActions.ShouldNotContain(ChatBotMessageNextAction.RetryLater);
        detail.SafeNextActions.ShouldContain(ChatBotMessageNextAction.Escalate);
        client.Submissions.ShouldBeEmpty();
    }

    [Fact]
    public void ReprocessSubmittedAndRefreshedPredecessorShouldAdvanceOutOfAwaitingProjectionWhenSuperseded()
    {
        AssociationReviewModel skipped = new(
            PredecessorId, IntakeId, "mbx-1", "conv-1", null, "Skipped", "failed-closed", "fail-closed", 0,
            [], [], [], [], [], "policy-v1", "kernel-v1", DateTimeOffset.UtcNow,
            "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema-v1", 1, CorrelationId)
        {
            DecisionEnvelopeId = DecisionEnvelopeId,
            DecisionEvidenceFingerprint = CaptureFingerprint,
            SuccessorAssociationId = ReservedSuccessorId,
            CanReprocess = true,
            MailboxAssociationContext = new MailboxAssociationContextStatus
            {
                State = MailboxAssociationContextState.Current,
                SourceVersion = 1,
                CorrelationId = CorrelationId,
                NextSafeAction = MailboxAssociationContextNextAction.None,
            },
        };

        var load = new LoadAssociationReviewAction(PredecessorId);
        var state = new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: skipped,
            SelectedCandidateId: null,
            DecisionNote: string.Empty,
            CorrectionRationale: string.Empty,
            ErrorCode: null,
            ValidationErrorCode: null,
            ErrorScope: AssociationReviewErrorScope.None,
            PendingDecisionCode: "reprocess")
        {
            CurrentLoad = load,
        };

        // Pre-projection refresh still shows CanReprocess=true -> AwaitingProjection keeps IsReprocess=true.
        var submittedPending = AssociationReviewReducers.ReduceSubmitted(
            state,
            new AssociationDecisionSubmittedAction(new AssociationDecisionSubmitResult(
                "01ARZ3NDEKTSV4RRFFQ69G5FCM", CorrelationId, null, "Proposed", skipped)) { OriginatingLoad = load });
        submittedPending.AwaitingProjection.ShouldNotBeNull();
        submittedPending.AwaitingProjection!.IsReprocess.ShouldBeTrue();
        submittedPending.Review.ShouldBeNull();

        // Subsequent projection update sets SupersededByAssociationId and CanReprocess=false while keeping SourceVersion=1!
        AssociationReviewModel superseded = skipped with
        {
            SupersededByAssociationId = ReservedSuccessorId,
            CanReprocess = false,
        };
        var settled = AssociationReviewReducers.ReduceLoaded(
            submittedPending with { IsLoading = true },
            new AssociationReviewLoadedAction(superseded) { OriginatingLoad = load });
        settled.AwaitingProjection.ShouldBeNull();
        settled.Review.ShouldBe(superseded);
        settled.Review!.SupersededByAssociationId.ShouldBe(ReservedSuccessorId);
        settled.Review.CanReprocess.ShouldBeFalse();
    }

    [Fact]
    public void IdempotencyConflictRetry409ShouldLockRoundAndMarkRefreshedAfterConflictOnReload()
    {
        AssociationReviewModel skipped = new(
            PredecessorId, IntakeId, "mbx-1", "conv-1", null, "Skipped", "failed-closed", "fail-closed", 0,
            [], [], [], [], [], "policy-v1", "kernel-v1", DateTimeOffset.UtcNow,
            "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema-v1", 1, CorrelationId)
        {
            DecisionEnvelopeId = DecisionEnvelopeId,
            DecisionEvidenceFingerprint = CaptureFingerprint,
            CanReprocess = true,
            MailboxAssociationContext = new MailboxAssociationContextStatus
            {
                State = MailboxAssociationContextState.Current,
                SourceVersion = 1,
                CorrelationId = CorrelationId,
                NextSafeAction = MailboxAssociationContextNextAction.None,
            },
        };
        var load = new LoadAssociationReviewAction(PredecessorId);
        var submitting = new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: skipped,
            SelectedCandidateId: null,
            DecisionNote: string.Empty,
            CorrectionRationale: string.Empty,
            ErrorCode: null,
            ValidationErrorCode: null,
            ErrorScope: AssociationReviewErrorScope.None,
            PendingDecisionCode: "reprocess")
        {
            CurrentLoad = load,
        };

        var failed = AssociationReviewReducers.ReduceSubmitFailed(
            submitting,
            new AssociationDecisionSubmitFailedAction(Contracts.Messages.ChatBotMessageCodes.IdempotencyConflictRetry)
            {
                OriginatingLoad = load,
            });
        failed.RefusedDecision.ShouldNotBeNull();
        failed.RefusedDecision!.Code.ShouldBe(Contracts.Messages.ChatBotMessageCodes.IdempotencyConflictRetry);
        failed.RefusedDecision.IsReprocess.ShouldBeTrue();

        AssociationReviewModel superseded = skipped with { SupersededByAssociationId = ReservedSuccessorId, CanReprocess = false };
        var reloaded = AssociationReviewReducers.ReduceLoaded(
            failed with { IsLoading = true },
            new AssociationReviewLoadedAction(superseded) { OriginatingLoad = load });
        reloaded.RefreshedAfterConflict.ShouldBeTrue();
        reloaded.Review.ShouldBe(superseded);
    }

    [Fact]
    public async Task HasRecoveryStatusAndDetailProjectionShouldCoverNonTerminalAndOwnerRoleMetadata()
    {
        AssociationReviewModel waiting = new(
            PredecessorId, IntakeId, "mbx-1", "conv-1", null, "NeedsReview", "candidates-generated", "ambiguous", 0.5,
            [], [], [], [], [], "policy-v1", "kernel-v1", DateTimeOffset.UtcNow,
            "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema-v1", 1, CorrelationId)
        {
            OperationalState = "waiting",
            FailureClassification = "retryable",
            ServerIsTerminal = false,
        };
        waiting.HasRecoveryStatus.ShouldBeTrue();
        waiting.ServerIsTerminal.ShouldBe(false);

        AssociationReviewModel successor = waiting with
        {
            OperationalState = "ready",
            FailureClassification = null,
            PredecessorAssociationId = PredecessorId,
        };
        successor.HasRecoveryStatus.ShouldBeTrue();

        RecordingClient client = new(
            configureOperationStatus: status =>
            {
                status.OperationId = PredecessorId;
                status.CommandId = PredecessorId;
                status.CorrelationId = CorrelationId;
                status.OwnerRole = "operations-admin";
            });
        GovernedOperationDetailModel? detail = await new GovernedOperationService(client)
            .GetOperationDetailAsync(PredecessorId, TestContext.Current.CancellationToken);
        detail.ShouldNotBeNull();
        detail.OwnerRole.ShouldBe("operations-admin");
    }

    private sealed class RecordingClient(
        Action<AssociationRoutingStatus>? configureAssociation = null,
        Action<OperationStatus>? configureOperationStatus = null) : IChatBotClient
    {
        public List<Commands.IChatBotCommand> Submissions { get; } = [];

        public Task<CommandSubmissionResponse> SubmitAsync(
            Commands.IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ContractSurfaceOrigin origin = ContractSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
        {
            Submissions.Add(command);
            return Task.FromResult(new CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
                CorrelationId = correlationId ?? CorrelationId,
                LifecycleState = LifecycleState.Proposed,
                AcceptedAt = DateTimeOffset.UtcNow,
            });
        }

        public Task<OperationStatus> GetOperationStatusAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
        {
            OperationStatus status = new()
            {
                OperationId = operationId,
                CommandId = operationId,
                CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Failed,
                CompletionStatus = OperationCompletionStatus.Failed,
                AuditStatus = OperationAuditStatus.Committed,
                AcceptedAt = DateTimeOffset.UtcNow,
                LastUpdatedAt = DateTimeOffset.UtcNow,
                MaxAttempts = 5,
            };
            configureOperationStatus?.Invoke(status);
            return Task.FromResult(status);
        }

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(string associationId, string? correlationId = null, string? taskId = null, string? intakeId = null, CancellationToken cancellationToken = default)
        {
            AssociationRoutingStatus status = new()
            {
                AssociationId = associationId,
                IntakeId = IntakeId,
                SourceMailboxId = "mailbox-metadata",
                SourceConversationId = "conversation-metadata",
                LifecycleState = LifecycleState.NeedsReview,
                Outcome = AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.5,
                ReasonCodes = [AssociationReasonCode.NoAuthorizedCandidate],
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
                SourceVersion = 1,
                CorrelationId = CorrelationId,
                DisabledActionReasonCodes = [],
                NextActionReasonCodes = [],
            };
            configureAssociation?.Invoke(status);
            return Task.FromResult(status);
        }

        public Task<ProjectConversationResponse> GetProjectConversationAsync(string projectId, string? cursor = null, int pageSize = 25, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
