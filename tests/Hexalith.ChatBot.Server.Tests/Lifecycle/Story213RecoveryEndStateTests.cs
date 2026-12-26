using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Contracts.Recovery;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Conversations;
using Hexalith.ChatBot.Server.Lifecycle.Retry;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Gateway;
using Hexalith.EventStore.Contracts.Commands;

using Shouldly;

using CommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using CommandSubmissionResponse = Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse;
using GeneratedLifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle;

/// <summary>
/// Story 2.13 end-state verification suite covering AC1, AC2, AC3, AC4, AC5, AC7, AC8,
/// Story 2.5 equivalent scoring idempotency + legacy receipt continuity, and canonical audit lineage.
/// </summary>
public sealed class Story213RecoveryEndStateTests
{
    private const string TenantAlpha = "tenant-alpha";
    private const string ActorAlpha = "actor-alpha";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string MailboxId = "controlled-mailbox-001";
    private const string ProviderMessageId = "graph-message-story213-001";
    private const string SourceIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata()
    {
        RecoveryFailureClassification pending = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            ChatBotMessageCodes.CommandAccepted,
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime,
            isPendingWork: true);
        pending.State.ShouldBe(RecoveryFailureClassificationState.Pending);
        pending.OperationalState.ShouldBe(OperationalStatusIndicator.Waiting);
        pending.IsTerminal.ShouldBeFalse();
        pending.OwnerRole.ShouldBe("operations-admin");

        RecoveryFailureClassification retryable = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            ChatBotMessageCodes.GraphThrottled,
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime);
        retryable.State.ShouldBe(RecoveryFailureClassificationState.Retryable);
        retryable.OperationalState.ShouldBe(OperationalStatusIndicator.Waiting);
        retryable.RetryEligible.ShouldBeTrue();
        retryable.MaxAutomaticRetries.ShouldBe(8);
        retryable.NextRetryAtUtc.ShouldNotBeNull();
        retryable.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);

        RecoveryFailureClassification exhausted = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.AssociationEvaluation,
            ChatBotMessageCodes.AssociationScorerUnavailable,
            retryCount: 3,
            TenantAlpha,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            CorrelationId,
            BaseTime);
        exhausted.State.ShouldBe(RecoveryFailureClassificationState.Failed);
        exhausted.ReasonCode.ShouldBe(ChatBotMessageCodes.RetryExhausted);
        exhausted.OperationalState.ShouldBe(OperationalStatusIndicator.Terminal);
        exhausted.IsTerminal.ShouldBeTrue();
        exhausted.RetryEligible.ShouldBeFalse();
        exhausted.ManualRecoveryCommand.ShouldBe(nameof(ReprocessEmailAssociation));
        exhausted.OwnerRole.ShouldBe("project-admin");

        RecoveryFailureClassification review = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.ParticipantResolution,
            ChatBotMessageCodes.UnresolvedParticipant,
            retryCount: 0,
            TenantAlpha,
            "01ARZ3NDEKTSV4RRFFQ69G5FP1",
            CorrelationId,
            BaseTime);
        review.State.ShouldBe(RecoveryFailureClassificationState.Review);
        review.OwnerRole.ShouldBe("project-admin");
        review.ManualRecoveryCommand.ShouldBe(nameof(ResumeParticipantResolutionReview));

        RecoveryFailureClassification quarantined = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.Projection,
            ChatBotMessageCodes.WorkflowPoisonQuarantined,
            retryCount: 0,
            TenantAlpha,
            "01ARZ3NDEKTSV4RRFFQ69G5FP2",
            CorrelationId,
            BaseTime);
        quarantined.State.ShouldBe(RecoveryFailureClassificationState.Quarantined);
        quarantined.OperationalState.ShouldBe(OperationalStatusIndicator.Blocked);
        quarantined.IsTerminal.ShouldBeFalse();

        RecoveryFailureClassification skipped = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.CorrectionPropagation,
            ChatBotMessageCodes.DuplicateSuppressed,
            retryCount: 0,
            TenantAlpha,
            "01ARZ3NDEKTSV4RRFFQ69G5FP3",
            CorrelationId,
            BaseTime);
        skipped.State.ShouldBe(RecoveryFailureClassificationState.Skipped);
        skipped.OperationalState.ShouldBe(OperationalStatusIndicator.Terminal);
        skipped.IsTerminal.ShouldBeTrue();

        RecoveryFailureClassification unknown = RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            "unregistered_vendor_failure_raw",
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime);
        unknown.State.ShouldBe(RecoveryFailureClassificationState.Terminal);
        unknown.ReasonCode.ShouldBe(ChatBotMessageCodes.TerminalFailure);
        unknown.IsTerminal.ShouldBeTrue();
        unknown.RetryEligible.ShouldBeFalse();

        RecoveryFailureClassification delegated = RetryFailurePolicy.ClassifyForFamily(
            RecoveryOperationFamily.MailboxIntake,
            ChatBotMessageCodes.GraphPermissionRevoked,
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime);
        delegated.State.ShouldBe(RecoveryFailureClassificationState.Terminal);
        delegated.ReasonCode.ShouldBe(ChatBotMessageCodes.GraphPermissionRevoked);
    }

    [Fact]
    public void RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts()
    {
        FixedClock clock = new(BaseTime);
        GovernedOperationState state = new();

        for (int attempt = 1; attempt <= 8; attempt++)
        {
            string retryId = MailboxMessageIntakeId.New().Value;
            RetryMailboxIntake cmd = new(
                retryId,
                SourceIntakeId,
                MailboxId,
                ProviderMessageId,
                ChatBotMessageCodes.GraphThrottled,
                ExpectedRevision: attempt - 1,
                RetryProfileCatalog.VersionV1);
            CommandEnvelope env = Envelope(nameof(RetryMailboxIntake), SourceIntakeId, retryId);

            var result = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(cmd, state, env, clock);
            result.IsSuccess.ShouldBeTrue();
            MailboxIntakeRetryStarted started = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryStarted>();
            started.RetryIntakeId.ShouldBe(retryId);
            started.SourceIntakeId.ShouldBe(SourceIntakeId);
            started.AttemptNumber.ShouldBe(attempt);
            started.MaxAutomaticRetries.ShouldBe(8);
            started.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
            started.OwnerRole.ShouldBe("operations-admin");
            started.NextRetryAtUtc.ShouldBeGreaterThan(BaseTime);
            started.NextRetryAtUtc.ShouldBeLessThanOrEqualTo(BaseTime.AddMinutes(15));
            state.Apply(started);
            state.MailboxIntakeRetryCount.ShouldBe(attempt);
            state.MailboxIntakeRevision.ShouldBe(attempt);
            state.IsMailboxIntakeCaptured.ShouldBeFalse();
        }

        string ninthId = MailboxMessageIntakeId.New().Value;
        var exhausted = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(ninthId, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphThrottled, 8, RetryProfileCatalog.VersionV1),
            state,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, ninthId),
            clock);
        exhausted.IsRejection.ShouldBeTrue();
        exhausted.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe(ChatBotMessageCodes.RetryExhausted);

        GovernedOperationState fresh = new();
        string retry1 = MailboxMessageIntakeId.New().Value;
        var ok = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(retry1, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphDelayedDelivery, 0, RetryProfileCatalog.VersionV1),
            fresh,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, retry1),
            clock);
        fresh.Apply(ok.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryStarted>());

        GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(retry1, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphDelayedDelivery, 1, RetryProfileCatalog.VersionV1),
            fresh,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, retry1),
            clock).Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe("duplicate_intake_retry_attempt");

        string staleId = MailboxMessageIntakeId.New().Value;
        GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(staleId, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphDelayedDelivery, 0, RetryProfileCatalog.VersionV1),
            fresh,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, staleId),
            clock).Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe("stale_intake_revision");

        string terminalReasonId = MailboxMessageIntakeId.New().Value;
        GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(terminalReasonId, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphPermissionRevoked, 1, RetryProfileCatalog.VersionV1),
            fresh,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, terminalReasonId),
            clock).Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe("non_retryable_intake_failure");
    }

    [Fact]
    public async Task ParticipantResolutionRecoveryShouldCreateLinkedSuccessorWithoutDuplicateState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryCoarseIdempotencyStore store = new(new FixedClock(BaseTime));
        string resolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FP1";
        string successorWorkflowId = "01ARZ3NDEKTSV4RRFFQ69G5FP2";
        string slotId = "slot-sender-01";

        MarkParticipantResolutionDisposition quarantine = new(
            resolutionId,
            SourceIntakeId,
            resolutionId,
            slotId,
            1,
            ParticipantResolutionStatus.Quarantined,
            ParticipantResolutionBlockedReason.DirectoryDegraded);

        ChatBotGatewayContext ctx1 = GatewayContext(quarantine, "01ARZ3NDEKTSV4RRFFQ69G5F11");
        CoarseIdempotencyComposer.OperationClassFor(ctx1).ShouldBe(CoarseIdempotencyOperationClass.ParticipantResolution);
        CoarseIdempotencyDecision first = await store.RecordAdmissionAsync(ctx1, ct);
        first.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(first.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5F11", resolutionId), ct);

        // Equivalent retry with new CommandId converges on the committed outcome instead of duplicating state.
        ChatBotGatewayContext ctx2 = GatewayContext(quarantine, "01ARZ3NDEKTSV4RRFFQ69G5F12");
        CoarseIdempotencyRecord rec1 = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(ctx1, BaseTime);
        CoarseIdempotencyRecord rec2 = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(ctx2, BaseTime);
        rec2.CoarseKeyHash.ShouldBe(rec1.CoarseKeyHash);
        CoarseIdempotencyDecision replay = await store.RecordAdmissionAsync(ctx2, ct);
        replay.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        replay.PriorOutcome!.OperationId.ShouldBe(resolutionId);

        // ResumeParticipantResolutionReview creates a distinct linked successor attempt at ExpectedRevision 2.
        ResumeParticipantResolutionReview resume = new(
            resolutionId,
            SourceIntakeId,
            MailboxId,
            resolutionId,
            slotId,
            successorWorkflowId,
            2);
        ChatBotGatewayContext resumeCtx = GatewayContext(resume, "01ARZ3NDEKTSV4RRFFQ69G5F13");
        CoarseIdempotencyComposer.OperationClassFor(resumeCtx).ShouldBe(CoarseIdempotencyOperationClass.ParticipantResolution);
        CoarseIdempotencyRecord resumeRec = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(resumeCtx, BaseTime);
        resumeRec.CoarseKeyHash.ShouldNotBe(rec1.CoarseKeyHash);
        (await store.RecordAdmissionAsync(resumeCtx, ct)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
    }

    [Fact]
    public async Task AssociationScoringAndDecisionRecoveryShouldSuppressDuplicatesAndLinkSuccessors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore projectionStore = new();
        AssociationProjectionHandler handler = new(projectionStore, new FixedClock(BaseTime));
        string predecessorId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        string reservedSuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5F99";
        string skipEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5F88";
        string captureDigest = new('b', 64);
        string policyDigest = new('c', 64);

        AssociationDecisionAudit skipAudit = new(
            skipEnvelopeId, ActorAlpha, "human", "ui", CorrelationId,
            new string('1', 64), AssociationDecisionSlot.ForRound(predecessorId, 0), 0,
            new string('2', 64), new string('3', 64), new string('4', 64), captureDigest, 1,
            policyDigest, BaseTime, BaseTime.AddMinutes(5), "duplicate", "linked-successor",
            null, null, null, "proof-dup-01", reservedSuccessorId);

        PublishedAssociationEvent skippedEvent = new(
            TenantId: TenantAlpha,
            Domain: ChatBotEventStore.DomainName,
            AggregateId: predecessorId,
            EventTypeName: typeof(MailboxEmailAssociationSkipped).FullName!,
            SequenceNumber: 1,
            CorrelationId: CorrelationId,
            Timestamp: BaseTime,
            IntakeId: SourceIntakeId,
            SourceMailboxId: MailboxId,
            SourceConversationId: "conv-001",
            SourceThreadId: "thread-001",
            ProjectId: null,
            ProjectDisplayName: null,
            Candidates: [],
            Exclusions: [],
            ConfidenceScore: 0,
            ThresholdBand: AssociationThresholdBand.FailClosed,
            Outcome: AssociationScoringOutcome.FailedClosed,
            LifecycleState: LifecycleState.Skipped,
            ThresholdPolicyVersion: "association-thresholds.m0.default.v1",
            DerivationKernelVersion: DeterministicAssociationScorer.CurrentKernelVersion,
            DetectedAt: BaseTime,
            RedactionState: DeterministicAssociationScorer.MetadataOnlyRedactionState,
            RetentionClass: DeterministicAssociationScorer.CollaborationRetentionClass,
            DecisionKind: AssociationDecisionKind.Skip,
            ActorId: ActorAlpha,
            ActorType: "human",
            DecidedAt: BaseTime,
            SurfaceOrigin: "ui",
            PolicySnapshotVersion: "association-thresholds.m0.default.v1",
            PayloadSourceVersion: 1,
            DecisionAudit: skipAudit,
            PayloadAssociationId: predecessorId,
            SuccessorAssociationId: reservedSuccessorId);

        AssociationNotification? skipNotification = AssociationProjectionTranslator.TryCreateNotification(skippedEvent);
        skipNotification.ShouldNotBeNull();
        skipNotification!.SuccessorAssociationId.ShouldBe(reservedSuccessorId);
        (await handler.HandleAsync(skipNotification, ct))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        AssociationCandidateView skippedView = (await projectionStore.GetAsync(TenantAlpha, predecessorId, ct))
            .ShouldNotBeNull();
        skippedView.LifecycleState.ShouldBe(LifecycleState.Skipped);
        skippedView.SuccessorAssociationId.ShouldBe(reservedSuccessorId);
        skippedView.SupersededByAssociationId.ShouldBeNull();

        AssociationRoutingStatus skippedStatus = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(skippedView, CorrelationId);
        skippedStatus.IsTerminal.ShouldBe(true);
        skippedStatus.CanReprocess.ShouldBe(true);
        skippedStatus.SuccessorAssociationId.ShouldBe(reservedSuccessorId);
        skippedStatus.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(predecessorId, 0));
        skippedStatus.FailureClassification.ShouldBe(RecoveryFailureClassificationState.Skipped);
        skippedStatus.OperationalState.ShouldBe(OperationalStatusIndicator.Terminal);
        skippedStatus.RetryEligible.ShouldBe(false);

        // Project Reprocessed on the new successor stream -> back-links predecessor SupersededByAssociationId
        // while keeping predecessor LifecycleState == Skipped and SourceVersion == 1 untouched.
        PublishedAssociationEvent reprocessedEvent = new(
            TenantId: TenantAlpha,
            Domain: ChatBotEventStore.DomainName,
            AggregateId: reservedSuccessorId,
            EventTypeName: typeof(MailboxEmailAssociationReprocessed).FullName!,
            SequenceNumber: 1,
            CorrelationId: CorrelationId,
            Timestamp: BaseTime.AddMinutes(1),
            IntakeId: SourceIntakeId,
            SourceMailboxId: MailboxId,
            SourceConversationId: "conv-001",
            SourceThreadId: "thread-001",
            ProjectId: null,
            ProjectDisplayName: null,
            Candidates: [],
            Exclusions: [],
            ConfidenceScore: 0,
            ThresholdBand: AssociationThresholdBand.FailClosed,
            Outcome: AssociationScoringOutcome.FailedClosed,
            LifecycleState: LifecycleState.Received,
            ThresholdPolicyVersion: "association-thresholds.m0.default.v1",
            DerivationKernelVersion: DeterministicAssociationScorer.CurrentKernelVersion,
            DetectedAt: BaseTime.AddMinutes(1),
            RedactionState: DeterministicAssociationScorer.MetadataOnlyRedactionState,
            RetentionClass: DeterministicAssociationScorer.CollaborationRetentionClass,
            ActorId: ActorAlpha,
            ActorType: "human",
            SurfaceOrigin: "ui",
            PredecessorAssociationId: predecessorId,
            SupersedesAssociationId: predecessorId,
            PayloadSourceVersion: 1,
            PayloadAssociationId: reservedSuccessorId,
            CaptureDigest: captureDigest,
            ReprocessReason: "policy-updated");

        AssociationNotification? reprocessNotification = AssociationProjectionTranslator.TryCreateNotification(reprocessedEvent);
        reprocessNotification.ShouldNotBeNull();
        reprocessNotification!.LifecycleState.ShouldBe(LifecycleState.Received);
        reprocessNotification.SupersedesAssociationId.ShouldBe(predecessorId);
        (await handler.HandleAsync(reprocessNotification, ct))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        AssociationCandidateView successorView = (await projectionStore.GetAsync(TenantAlpha, reservedSuccessorId, ct))
            .ShouldNotBeNull();
        successorView.LifecycleState.ShouldBe(LifecycleState.Received);
        successorView.PredecessorAssociationId.ShouldBe(predecessorId);
        successorView.SupersedesAssociationId.ShouldBe(predecessorId);

        AssociationCandidateView linkedPredecessor = (await projectionStore.GetAsync(TenantAlpha, predecessorId, ct))
            .ShouldNotBeNull();
        linkedPredecessor.LifecycleState.ShouldBe(LifecycleState.Skipped);
        linkedPredecessor.SourceVersion.ShouldBe(1);
        linkedPredecessor.SupersededByAssociationId.ShouldBe(reservedSuccessorId);

        AssociationRoutingStatus supersededStatus = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(linkedPredecessor, CorrelationId);
        supersededStatus.CanReprocess.ShouldBe(false);
        supersededStatus.SupersededByAssociationId.ShouldBe(reservedSuccessorId);

        // Aggregate handler refuses a second ReprocessEmailAssociation on an already-initialized successor stream.
        AssociationReprocessProof dummyProof = new(
            "01ARZ3NDEKTSV4RRFFQ69G5F77", ActorAlpha, "human", "ui", CorrelationId,
            new string('1', 64), new string('2', 64), new string('3', 64),
            predecessorId, reservedSuccessorId, SourceIntakeId,
            LifecycleState.Skipped, 1, skipEnvelopeId,
            AssociationDecisionSlot.ForRound(predecessorId, 0), reservedSuccessorId,
            captureDigest, 1, policyDigest,
            "association-thresholds.m0.default.v1", DeterministicAssociationScorer.CurrentKernelVersion,
            MailboxId, "conv-001", "thread-001",
            BaseTime, BaseTime, BaseTime.AddMinutes(5), "policy-updated",
            $"supersedes:{predecessorId}", $"superseded_by:{reservedSuccessorId}");

        GovernedOperationState occupiedSuccessor = new();
        occupiedSuccessor.Apply(new MailboxEmailAssociationReprocessed(
            reservedSuccessorId, predecessorId, predecessorId, LifecycleState.Skipped, 1, skipEnvelopeId,
            AssociationDecisionSlot.ForRound(predecessorId, 0), SourceIntakeId, TenantAlpha, ActorAlpha, "human",
            MailboxId, "conv-001", "thread-001", "policy-updated", "association-thresholds.m0.default.v1",
            DeterministicAssociationScorer.CurrentKernelVersion, BaseTime, BaseTime,
            AssociationCandidateView.MailboxSourceProvenance, DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass, 1, "chatbot.association-decision-command.v1",
            CorrelationId, "ui", $"supersedes:{predecessorId}", $"superseded_by:{reservedSuccessorId}",
            captureDigest, 1, policyDigest, dummyProof));

        ReprocessEmailAssociation duplicateReprocess = new(
            predecessorId, reservedSuccessorId, SourceIntakeId, captureDigest, 1,
            "chatbot.association-decision-command.v1", AssociationDecisionSlot.ForRound(predecessorId, 0),
            1, "duplicate-reprocess", skipEnvelopeId);
        var dupResult = GovernedOperationAggregate.Handle(
            duplicateReprocess,
            occupiedSuccessor,
            Envelope(nameof(ReprocessEmailAssociation), reservedSuccessorId, "01ARZ3NDEKTSV4RRFFQ69G5F66"));
        dupResult.IsRejection.ShouldBeTrue();
    }

    [Fact]
    public async Task DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts()
    {
        InMemoryCoarseIdempotencyStore store = new(new FixedClock(BaseTime));
        CancellationToken ct = TestContext.Current.CancellationToken;

        CaptureMailboxMessageIntake intake1 = new(
            SourceIntakeId,
            new MailboxMessageSourceIdentity(
                ProviderMessageId, "<msg@example.test>", "conv-001", "thread-001", MailboxId,
                new MailboxParticipantIdentity("sender@example.test", "Sender"),
                BaseTime, null, null, "UTC", "graph-v1", 2, ProviderEventId: "evt-1"),
            [new MailboxRecipientIdentity("to", "inbox@example.test", "Inbox")],
            []);
        CaptureMailboxMessageIntake intake2 = intake1 with
        {
            IntakeId = MailboxMessageIntakeId.New().Value,
            Source = intake1.Source with { ProviderEventId = "evt-2" },
        };

        ChatBotGatewayContext ctx1 = GatewayContext(intake1, "01ARZ3NDEKTSV4RRFFQ69G5D01");
        ChatBotGatewayContext ctx2 = GatewayContext(intake2, "01ARZ3NDEKTSV4RRFFQ69G5D02");
        CoarseIdempotencyComposer.ComposeCommandExecutionRecord(ctx1, BaseTime).CoarseKeyHash
            .ShouldBe(CoarseIdempotencyComposer.ComposeCommandExecutionRecord(ctx2, BaseTime).CoarseKeyHash);

        CoarseIdempotencyDecision d1 = await store.RecordAdmissionAsync(ctx1, ct);
        d1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(d1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5D01", SourceIntakeId), ct);

        CoarseIdempotencyDecision replay = await store.RecordAdmissionAsync(ctx2, ct);
        replay.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        replay.PriorOutcome!.OperationId.ShouldBe(SourceIntakeId);

        // Single-shot OutboundSend converges across retries with different CommandIds.
        ExecuteApprovedOutboundDraft outbound = new(
            "01ARZ3NDEKTSV4RRFFQ69G5E01", "01ARZ3NDEKTSV4RRFFQ69G5E02", "01ARZ3NDEKTSV4RRFFQ69G5E03",
            "project-001", ActorAlpha, ActorAlpha, "conv-001", "msg-001", "item-001",
            ["recipient@example.test"], ["ctx-1"], "policy-v1", nameof(ExecuteApprovedOutboundDraft),
            "allowlist-v1", SenderAuthorityClass.AuthenticatedUserSend, ApprovalEvidenceFreshness.Fresh,
            1, 1, CorrelationId);
        ChatBotGatewayContext outCtx1 = GatewayContext(outbound, "01ARZ3NDEKTSV4RRFFQ69G5D11");
        ChatBotGatewayContext outCtx2 = GatewayContext(outbound, "01ARZ3NDEKTSV4RRFFQ69G5D12");
        CoarseIdempotencyDecision outD1 = await store.RecordAdmissionAsync(outCtx1, ct);
        outD1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(outD1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5D11", "01ARZ3NDEKTSV4RRFFQ69G5E01"), ct);
        (await store.RecordAdmissionAsync(outCtx2, ct)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);

        // Association correction propagation (CorrectEmailProjectAssociation) converges on coarse key without duplicate propagation.
        string corrAssocId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        CorrectEmailProjectAssociation correction = new(
            corrAssocId, SourceIntakeId, "project-001", "project-002", AssociationCorrectionKind.ProjectReassignment,
            "reassigned", corrAssocId, new string('e', 64), 1, "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound(corrAssocId, 1),
            ExpectedRevision = 1,
        };
        ChatBotGatewayContext corrCtx1 = GatewayContext(correction, "01ARZ3NDEKTSV4RRFFQ69G5D31");
        ChatBotGatewayContext corrCtx2 = GatewayContext(correction, "01ARZ3NDEKTSV4RRFFQ69G5D32");
        CoarseIdempotencyDecision corrD1 = await store.RecordAdmissionAsync(corrCtx1, ct);
        corrD1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(corrD1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5D31", corrAssocId), ct);
        (await store.RecordAdmissionAsync(corrCtx2, ct)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);

        // Project conversation message append (RecordProjectConversationMessage) produces zero duplicate messages on aggregate replay.
        string convMsgId = "01ARZ3NDEKTSV4RRFFQ69G5M01";
        RecordProjectConversationMessage convMsg = new(
            "project-001", convMsgId, new string('f', 64), 42, "en", 0, CorrelationId);
        GovernedOperationState convState = new();
        var convFirst = GovernedOperationAggregate.Handle(convMsg, convState, Envelope(nameof(RecordProjectConversationMessage), "project-001", convMsgId));
        convFirst.IsSuccess.ShouldBeTrue();
        convState.Apply(convFirst.Events.ShouldHaveSingleItem().ShouldBeOfType<ProjectConversationMessageAppended>());
        GovernedOperationAggregate.Handle(convMsg, convState, Envelope(nameof(RecordProjectConversationMessage), "project-001", "01ARZ3NDEKTSV4RRFFQ69G5M02"))
            .IsNoOp.ShouldBeTrue();
        convState.ProjectConversationMessageIds.Count.ShouldBe(1);

        // Task intent capture (CaptureTaskIntent) produces zero duplicate task intents on duplicate delivery.
        CaptureTaskIntent taskIntent = new(
            "project-001", convMsgId, "party-001", "Follow up on deliverable",
            ProjectConversationDetectedActionKind.RequestAction,
            [new TaskIntentSourceEvidenceOffset("email-body:0-24", 0, 24, "deliverable")],
            "task-intent.m0.v1", 0.92, BaseTime,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass,
            1, CorrelationId, "policy-v1", CorrectedContextReady: true, "chatbot.task-intent.v1");
        GovernedOperationState taskState = new();
        var taskFirst = GovernedOperationAggregate.Handle(taskIntent, taskState, Envelope(nameof(CaptureTaskIntent), "project-001", "01ARZ3NDEKTSV4RRFFQ69G5T01"));
        taskFirst.IsSuccess.ShouldBeTrue();
        taskState.Apply(taskFirst.Events.ShouldHaveSingleItem().ShouldBeOfType<TaskIntentCaptured>());
        GovernedOperationAggregate.Handle(taskIntent, taskState, Envelope(nameof(CaptureTaskIntent), "project-001", "01ARZ3NDEKTSV4RRFFQ69G5T02"))
            .IsNoOp.ShouldBeTrue();
        taskState.TaskIntents.Count.ShouldBe(1);

        // AI action proposal (ProposeAIAction) suppresses duplicate TransitionId at the aggregate without creating a second proposal.
        string intentId = taskState.TaskIntentIds.Single();
        AiActionRiskClassificationRecord riskClassification = new(
            AiActionRiskClass.ApprovalRequired,
            [AiActionRiskActionClass.ModifiesState],
            "risk-classifier.v1",
            new AiActionRiskInputTuple(
                nameof(RecordGovernedNote),
                [AiActionRiskActionClass.ModifiesState],
                "project",
                "approval-required",
                "human",
                "policy-v1",
                "allowlist-v1",
                AiActionRiskClass.ApprovalRequired,
                "supported",
                "authorized",
                CorrelationId),
            "policy-v1",
            "allowlist-v1",
            AiActionRiskClass.ApprovalRequired,
            "human",
            "risk_classified",
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass,
            "chatbot.ai-action-risk-classification.v1",
            CorrelationId,
            BaseTime);
        ProposeAIAction proposal = new(
            "project-001", intentId, convMsgId, "party-001", nameof(RecordGovernedNote),
            "note", 1, ["evidence:01"], ["resource:01"], [], "policy-v1", CorrelationId,
            "01ARZ3NDEKTSV4RRFFQ69G5P01",
            RiskClassification: riskClassification);
        var propFirst = GovernedOperationAggregate.Handle(proposal, taskState, Envelope(nameof(ProposeAIAction), "project-001", "01ARZ3NDEKTSV4RRFFQ69G5D41"));
        propFirst.IsSuccess.ShouldBeTrue();
        foreach (var ev in propFirst.Events)
        {
            if (ev is TaskIntentConvertedToAiActionProposal converted)
            {
                taskState.Apply(converted);
            }
        }
        GovernedOperationAggregate.Handle(proposal, taskState, Envelope(nameof(ProposeAIAction), "project-001", "01ARZ3NDEKTSV4RRFFQ69G5D42"))
            .IsNoOp.ShouldBeTrue();
        taskState.AiActionProposals.Count.ShouldBe(1);

        // Manual failed-workflow retry (RequestFailedWorkflowRetry) rejects duplicate RetryId and converges on coarse key.
        string wfRetryId = "01ARZ3NDEKTSV4RRFFQ69G5W01";
        RequestFailedWorkflowRetry wfRetry = new(
            wfRetryId, "01ARZ3NDEKTSV4RRFFQ69G5W00", "message-intake", ChatBotMessageCodes.GraphThrottled, 1, "operator-retry");
        GovernedOperationState wfState = new();
        var wfFirst = GovernedOperationAggregate.Handle(wfRetry, wfState);
        wfFirst.IsSuccess.ShouldBeTrue();
        wfState.Apply(wfFirst.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkflowRetryRequested>());
        GovernedOperationAggregate.Handle(wfRetry, wfState).IsRejection.ShouldBeTrue();
        wfState.WorkflowRetryIds.Count.ShouldBe(1);
        ChatBotGatewayContext wfCtx1 = GatewayContext(wfRetry, "01ARZ3NDEKTSV4RRFFQ69G5D51");
        ChatBotGatewayContext wfCtx2 = GatewayContext(wfRetry, "01ARZ3NDEKTSV4RRFFQ69G5D52");
        CoarseIdempotencyDecision wfD1 = await store.RecordAdmissionAsync(wfCtx1, ct);
        wfD1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(wfD1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5D51", wfRetryId), ct);
        (await store.RecordAdmissionAsync(wfCtx2, ct)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);

        // Equivalent RetryMailboxIntake converges across distinct RetryIntakeId / CommandId at same revision.
        RetryMailboxIntake retry1 = new("01ARZ3NDEKTSV4RRFFQ69G5R01", SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphThrottled, 1, RetryProfileCatalog.VersionV1);
        RetryMailboxIntake retry2 = retry1 with { RetryIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5R02" };
        ChatBotGatewayContext retryCtx1 = GatewayContext(retry1, "01ARZ3NDEKTSV4RRFFQ69G5D21");
        ChatBotGatewayContext retryCtx2 = GatewayContext(retry2, "01ARZ3NDEKTSV4RRFFQ69G5D22");
        CoarseIdempotencyDecision rD1 = await store.RecordAdmissionAsync(retryCtx1, ct);
        rD1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await store.RecordOutcomeAsync(rD1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5D21", SourceIntakeId), ct);
        (await store.RecordAdmissionAsync(retryCtx2, ct)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
    }

    [Fact]
    public void RetryMailboxIntakeShouldRejectAlreadyCapturedSourceAndIdentityMismatch()
    {
        FixedClock clock = new(BaseTime);
        GovernedOperationState captured = new();
        captured.Apply(new MailboxMessageIntakeCaptured(
            SourceIntakeId,
            ProviderMessageId,
            "<msg@example.test>",
            "conv-001",
            "thread-001",
            MailboxId,
            new MailboxParticipantIdentity("sender@example.test", "Sender"),
            [],
            BaseTime,
            null,
            null,
            [],
            "UTC",
            "graph-v1",
            "m365-mailbox-intake",
            "intake.v1",
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            DeterministicAssociationScorer.CollaborationRetentionClass,
            2,
            CapturedAtUtc: BaseTime,
            ProviderEventId: "evt-1"));

        string afterCaptureRetryId = MailboxMessageIntakeId.New().Value;
        var afterCapture = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(afterCaptureRetryId, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphThrottled, 1, RetryProfileCatalog.VersionV1),
            captured,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, afterCaptureRetryId),
            clock);
        afterCapture.IsRejection.ShouldBeTrue();
        afterCapture.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe("intake_already_captured");

        // Identity mismatch on subsequent retry attempt must reject fail-closed.
        GovernedOperationState retrying = new();
        string firstRetry = MailboxMessageIntakeId.New().Value;
        var first = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(firstRetry, SourceIntakeId, MailboxId, ProviderMessageId, ChatBotMessageCodes.GraphThrottled, 0, RetryProfileCatalog.VersionV1),
            retrying,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, firstRetry),
            clock);
        retrying.Apply(first.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryStarted>());

        string mismatchRetry = MailboxMessageIntakeId.New().Value;
        var mismatch = GovernedOperationAggregate.HandleRetryMailboxIntakeAt(
            new RetryMailboxIntake(mismatchRetry, SourceIntakeId, "other-mailbox", ProviderMessageId, ChatBotMessageCodes.GraphThrottled, 1, RetryProfileCatalog.VersionV1),
            retrying,
            Envelope(nameof(RetryMailboxIntake), SourceIntakeId, mismatchRetry),
            clock);
        mismatch.IsRejection.ShouldBeTrue();
        mismatch.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryInvalidRejection>()
            .ReasonCode.ShouldBe("intake_source_identity_mismatch");
    }

    [Fact]
    public void OperationStatusHttpResultsShouldFailClosedOnInvalidEnumsAndDistinguishFailedFromQuarantined()
    {
        const string opId = "01ARZ3NDEKTSV4RRFFQ69G5A11";

        // Exhausted Failed operation with a retryable catalog ReasonCode must report Failed/Terminal/IsTerminal=true, NOT Retryable!
        OperationStatusRecord exhaustedFailed = new(
            TenantAlpha, opId, opId, CorrelationId, GeneratedLifecycleState.Failed, RetryCount: 8,
            OperationStatusRecord.Failed, OperationStatusRecord.AuditCommitted, [ChatBotMessageNextActions.Escalate],
            ChatBotMessageCodes.GraphThrottled, BaseTime, BaseTime.AddMinutes(5),
            OperationClass: "message-intake", MaxAttempts: 9, OwnerRole: "operations-admin",
            FailureReasonCode: ChatBotMessageCodes.GraphThrottled, ReasonCode: ChatBotMessageCodes.GraphThrottled,
            FailureClassification: null, OperationalState: null);
        JsonElement failedWire = OperationStatusHttpResults.ToJsonElement(exhaustedFailed, BaseTime.AddMinutes(6));
        failedWire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GraphThrottled);
        failedWire.GetProperty("failureClassification").GetString().ShouldBe("failed");
        failedWire.GetProperty("operationalState").GetString().ShouldBe("terminal");
        failedWire.GetProperty("isTerminal").GetBoolean().ShouldBeTrue();

        // Quarantined record is non-terminal (IsTerminal=false, Blocked).
        OperationStatusRecord quarantined = exhaustedFailed with
        {
            FailureClassification = RecoveryFailureClassificationState.Quarantined,
            OperationalState = OperationalStatusIndicator.Blocked,
            ReasonCode = ChatBotMessageCodes.WorkflowPoisonQuarantined,
        };
        JsonElement quarantinedWire = OperationStatusHttpResults.ToJsonElement(quarantined, BaseTime.AddMinutes(6));
        quarantinedWire.GetProperty("failureClassification").GetString().ShouldBe("quarantined");
        quarantinedWire.GetProperty("operationalState").GetString().ShouldBe("blocked");
        quarantinedWire.GetProperty("isTerminal").GetBoolean().ShouldBeFalse();

        // Out-of-range enum integers fail closed instead of emitting raw integers.
        OperationStatusRecord invalidEnums = exhaustedFailed with
        {
            FailureClassification = (RecoveryFailureClassificationState)999,
            OperationalState = (OperationalStatusIndicator)999,
        };
        JsonElement invalidWire = OperationStatusHttpResults.ToJsonElement(invalidEnums, BaseTime.AddMinutes(6));
        invalidWire.GetProperty("failureClassification").GetString().ShouldBe("failed");
        invalidWire.GetProperty("operationalState").GetString().ShouldBe("terminal");
        invalidWire.GetProperty("isTerminal").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void AuditOperationReconstructorShouldPermitLinkedRetryOnSourceIntakeAndRejectNonAnnotationSameStateTransition()
    {
        AuditEnvelope failedIntake = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(CaptureMailboxMessageIntake),
            resourceId: SourceIntakeId,
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K11") with
        {
            StateTransition = "Received->Failed",
            Outcome = "Failed",
            ReasonCode = ChatBotMessageCodes.GraphThrottled,
            SourceEvidenceRefs = ["retry-profile:retry-profile.v1"],
        };
        AuditEnvelope retryIntake = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(RetryMailboxIntake),
            resourceId: SourceIntakeId,
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K12") with
        {
            StateTransition = "Failed->Received",
            Outcome = "Received",
            ReasonCode = ChatBotMessageCodes.RetryAccepted,
            SourceEvidenceRefs = [$"source-intake:{SourceIntakeId}", "retry-profile:retry-profile.v1"],
        };

        ReconstructedOperationLineage intakeLineage = AuditOperationReconstructor.ReconstructLineage([failedIntake, retryIntake]);
        intakeLineage.IsValid.ShouldBeTrue();
        intakeLineage.TerminalImmutabilityPreserved.ShouldBeTrue();

        AuditEnvelope skippedAssoc = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(SkipEmailAssociation),
            resourceId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K13") with
        {
            StateTransition = "Received->Skipped",
            Outcome = "Skipped",
            ReasonCode = ChatBotMessageCodes.AssociationSkipped,
            SourceEvidenceRefs = ["decision-kind:Skip"],
        };
        AuditEnvelope illegalSameState = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(ResumeEmailAssociationReview),
            resourceId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K14") with
        {
            StateTransition = "Skipped->Skipped",
            Outcome = "Skipped",
            ReasonCode = ChatBotMessageCodes.CommandAccepted,
            SourceEvidenceRefs = ["not-an-annotation"],
        };

        ReconstructedOperationLineage rejected = AuditOperationReconstructor.ReconstructLineage([skippedAssoc, illegalSameState]);
        rejected.IsValid.ShouldBeFalse();
        rejected.TerminalImmutabilityPreserved.ShouldBeFalse();
        rejected.FailureReason.ShouldBe("terminal_record_reopened_in_place");
    }

    [Fact]
    public void AssociationProjectionTranslatorAndReadMapperShouldValidateFailedReprocessedAndPopulatePriorOutcome()
    {
        const string assocId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string envelopeId = "01ARZ3NDEKTSV4RRFFQ69G5F88";
        AssociationDecisionAudit failAudit = new(
            envelopeId, ActorAlpha, "service", "worker", CorrelationId,
            new string('1', 64), AssociationDecisionSlot.ForRound(assocId, 0), 0,
            new string('2', 64), new string('3', 64), new string('4', 64), new string('b', 64), 1,
            new string('c', 64), BaseTime, BaseTime.AddMinutes(5), "scorer-unavailable", "reprocess", null, null, null, null);

        PublishedAssociationEvent validFailed = new(
            TenantAlpha, ChatBotEventStore.DomainName, assocId, typeof(MailboxEmailAssociationFailed).FullName!,
            1, CorrelationId, BaseTime, SourceIntakeId, MailboxId, "conv-001", "thread-001",
            null, null, [], [], 0, AssociationThresholdBand.FailClosed, AssociationScoringOutcome.FailedClosed,
            LifecycleState.Failed, "association-thresholds.m0.default.v1", DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTime, DeterministicAssociationScorer.MetadataOnlyRedactionState, DeterministicAssociationScorer.CollaborationRetentionClass,
            ActorId: ActorAlpha, ActorType: "service", FailedAt: BaseTime, SurfaceOrigin: "worker",
            PolicySnapshotVersion: "association-thresholds.m0.default.v1", PayloadSourceVersion: 1,
            DecisionAudit: failAudit, PayloadAssociationId: assocId,
            FailureReasonCode: ChatBotMessageCodes.AssociationScorerUnavailable, AttemptCount: 4,
            RetryProfileVersion: RetryProfileCatalog.VersionV1);

        AssociationProjectionTranslator.TryCreateNotification(validFailed).ShouldNotBeNull();
        // Malformed Failed events (invalid catalog reason, zero attempts, bad profile) must fail closed.
        AssociationProjectionTranslator.TryCreateNotification(validFailed with { FailureReasonCode = "raw_unknown_code" }).ShouldBeNull();
        AssociationProjectionTranslator.TryCreateNotification(validFailed with { AttemptCount = 0 }).ShouldBeNull();
        AssociationProjectionTranslator.TryCreateNotification(validFailed with { RetryProfileVersion = "retry-profile.v999" }).ShouldBeNull();

        // Malformed Reprocessed events (self-link or missing predecessor) must fail closed.
        PublishedAssociationEvent badReprocess = validFailed with
        {
            EventTypeName = typeof(MailboxEmailAssociationReprocessed).FullName!,
            LifecycleState = LifecycleState.Received,
            PredecessorAssociationId = assocId,
            SupersedesAssociationId = assocId,
            CaptureDigest = new string('b', 64),
            ReprocessReason = "retry",
        };
        AssociationProjectionTranslator.TryCreateNotification(badReprocess).ShouldBeNull();

        // Read mapper populates PriorOutcome and falls back unrecognized FailureReasonCode safely.
        AssociationCandidateView failedView = new(
            TenantAlpha, assocId, SourceIntakeId, MailboxId, "conv-001", "thread-001",
            null, null, LifecycleState.Failed, AssociationScoringOutcome.FailedClosed, AssociationThresholdBand.FailClosed,
            0, [], [], "association-thresholds.m0.default.v1", AssociationCandidateView.CurrentSchemaVersion,
            AssociationCandidateView.MailboxSourceProvenance, DeterministicAssociationScorer.CurrentKernelVersion,
            DeterministicAssociationScorer.MetadataOnlyRedactionState, DeterministicAssociationScorer.CollaborationRetentionClass,
            1, CorrelationId, BaseTime, BaseTime,
            DecisionEnvelopeId: envelopeId, DecisionEvidenceFingerprint: new string('b', 64))
        {
            FailureReasonCode = "unrecognized_legacy_code",
            AttemptCount = 4,
            RetryProfileVersion = RetryProfileCatalog.VersionV1,
        };
        AssociationRoutingStatus status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(failedView, CorrelationId);
        status.FailureReasonCode.ShouldBe(ChatBotMessageCodes.AssociationFailed);
        status.PriorOutcome.ShouldNotBeNull();
        status.PriorOutcome!.OperationId.ShouldBe(envelopeId);
        status.PriorOutcome.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationFailed);
    }

    [Fact]
    public void RetryProfileCatalogShouldRejectUnvalidatedWithMutatedOverridesInsideClassify()
    {
        RetryProfileSpecification baseline = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.MailboxIntake);

        Should.Throw<InvalidOperationException>(() => RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            ChatBotMessageCodes.GraphThrottled,
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime,
            overrideProfile: baseline with { MaxAutomaticRetries = 99 }));

        Should.Throw<InvalidOperationException>(() => RetryProfileCatalog.Classify(
            RecoveryOperationFamily.MailboxIntake,
            ChatBotMessageCodes.GraphPermissionRevoked,
            retryCount: 0,
            TenantAlpha,
            SourceIntakeId,
            CorrelationId,
            BaseTime,
            overrideProfile: baseline with
            {
                RetryableReasonCodes = new HashSet<string>(baseline.RetryableReasonCodes, StringComparer.Ordinal)
                {
                    ChatBotMessageCodes.GraphPermissionRevoked,
                },
            }));
    }

    [Fact]
    public async Task Story25ConcurrentAssociationScoringRetriesShouldConvergeAndPreserveLegacyReceiptContinuity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FixedClock clock = new(BaseTime);

        AssociationDeterministicSignal sigA = new(AssociationSignalClass.ExplicitProjectIdentifier, "project-001", "explicit:p1", "fp-p1", 0.9, true);
        AssociationDeterministicSignal sigB = new(AssociationSignalClass.ConversationThreadIdentifier, "project-002", "thread:p2", "fp-p2", 0.7, false);

        ScoreMailboxMessageAssociation firstScore = new(
            "01ARZ3NDEKTSV4RRFFQ69G5S01", SourceIntakeId, MailboxId, "conv-story25", "thread-story25",
            [sigA, sigB], null, null, null, null, "association-deterministic.kernel.m0.v1");
        ScoreMailboxMessageAssociation equivalentRetry = new(
            "01ARZ3NDEKTSV4RRFFQ69G5S02", SourceIntakeId, MailboxId, "conv-story25", "thread-story25",
            [sigB, sigA, sigA], null, null, null, null, "association-deterministic.kernel.m0.v3");

        ChatBotGatewayContext scoreCtx1 = GatewayContext(firstScore, "01ARZ3NDEKTSV4RRFFQ69G5C01");
        ChatBotGatewayContext scoreCtx2 = GatewayContext(equivalentRetry, "01ARZ3NDEKTSV4RRFFQ69G5C02");
        CoarseIdempotencyRecord canonical1 = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(scoreCtx1, BaseTime);
        CoarseIdempotencyRecord canonical2 = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(scoreCtx2, BaseTime);

        canonical1.CoarseKeyHash.ShouldBe(canonical2.CoarseKeyHash);
        canonical1.CanonicalEquivalenceHash.ShouldBe(canonical2.CanonicalEquivalenceHash);
        canonical1.LegacyKeyHash.ShouldNotBeNullOrWhiteSpace();
        canonical1.LegacyKeyHash.ShouldNotBe(canonical1.CoarseKeyHash);

        // Concurrent retries with different CommandId & AssociationId converge in InMemoryCoarseIdempotencyStore.
        InMemoryCoarseIdempotencyStore inMemory = new(clock);
        CoarseIdempotencyDecision d1 = await inMemory.RecordAdmissionAsync(scoreCtx1, ct);
        d1.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        await inMemory.RecordOutcomeAsync(d1.Metadata, AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5C01", "01ARZ3NDEKTSV4RRFFQ69G5S01"), ct);

        CoarseIdempotencyDecision replay = await inMemory.RecordAdmissionAsync(scoreCtx2, ct);
        replay.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        replay.PriorOutcome!.CommandId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5C01");

        // Historical pre-2.13 LegacyKeyHash continuity verified in DaprCoarseIdempotencyStore!
        CommandSubmissionResponse historicalOutcome = AcceptedResponse("01ARZ3NDEKTSV4RRFFQ69G5C00", "01ARZ3NDEKTSV4RRFFQ69G5S01");
        CoarseIdempotencyRecord legacySeed = canonical1 with
        {
            CoarseKeyHash = canonical1.LegacyKeyHash!,
            IdentityKeyHash = null,
            CallerFingerprint = null,
            LegacyKeyHash = null,
            PriorOutcome = historicalOutcome,
        };
        CommandGatewayTests.FakeCoarseIdempotencyStateClient daprState = new();
        daprState.SeedDomain(legacySeed);
        DaprCoarseIdempotencyStore daprStore = new(daprState, clock);

        CoarseIdempotencyDecision daprHit = await daprStore.RecordAdmissionAsync(scoreCtx1, ct);
        daprHit.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        daprHit.PriorOutcome!.CommandId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5C00");
    }

    [Fact]
    public void AuthorizedStatusAndCanonicalAuditReconstructionShouldPreserveLineageWithoutRawDiagnostics()
    {
        const string predecessorOp = "01ARZ3NDEKTSV4RRFFQ69G5A01";
        const string successorOp = "01ARZ3NDEKTSV4RRFFQ69G5A02";

        OperationStatusRecord record = new(
            TenantAlpha,
            predecessorOp,
            predecessorOp,
            CorrelationId,
            GeneratedLifecycleState.Failed,
            RetryCount: 8,
            OperationStatusRecord.Failed,
            OperationStatusRecord.AuditCommitted,
            [ChatBotMessageNextActions.Escalate],
            ChatBotMessageCodes.RetryExhausted,
            BaseTime,
            BaseTime.AddMinutes(5),
            OperationClass: "message-intake",
            MaxAttempts: 9,
            OwnerRole: "operations-admin",
            FailureReasonCode: ChatBotMessageCodes.GraphThrottled,
            TerminalReasonCode: ChatBotMessageCodes.RetryExhausted,
            ReasonCode: ChatBotMessageCodes.RetryExhausted,
            SuccessorOperationId: successorOp,
            RetryProfileVersion: RetryProfileCatalog.VersionV1,
            FailureClassification: RecoveryFailureClassificationState.Failed,
            OperationalState: OperationalStatusIndicator.Terminal);

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, BaseTime.AddMinutes(6));
        wire.GetProperty("successorOperationId").GetString().ShouldBe(successorOp);
        wire.GetProperty("retryProfileVersion").GetString().ShouldBe(RetryProfileCatalog.VersionV1);
        wire.GetProperty("failureClassification").GetString().ShouldBe("failed");
        wire.GetProperty("operationalState").GetString().ShouldBe("terminal");
        wire.GetProperty("isTerminal").GetBoolean().ShouldBeTrue();
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();

        AuditEnvelope skippedEnvelope = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(SkipEmailAssociation),
            resourceId: predecessorOp,
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K01") with
        {
            StateTransition = "Received->Skipped",
            Outcome = "Skipped",
            ReasonCode = ChatBotMessageCodes.AssociationSkipped,
            SourceEvidenceRefs =
            [
                "decision-kind:Skip",
                $"successor-association:{successorOp}",
                "retry-profile:retry-profile.v1",
            ],
        };

        AuditEnvelope reprocessedEnvelope = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(ReprocessEmailAssociation),
            resourceId: successorOp,
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K02") with
        {
            StateTransition = "Skipped->Received",
            Outcome = "Received",
            ReasonCode = ChatBotMessageCodes.ReprocessCreated,
            SourceEvidenceRefs =
            [
                $"predecessor-association:{predecessorOp}",
                $"successor-association:{successorOp}",
                "retry-profile:retry-profile.v1",
            ],
        };

        ReconstructedOperationLineage lineage = AuditOperationReconstructor.ReconstructLineage([skippedEnvelope, reprocessedEnvelope]);
        lineage.IsValid.ShouldBeTrue();
        lineage.TerminalImmutabilityPreserved.ShouldBeTrue();
        lineage.Steps.Count.ShouldBe(2);
        lineage.Steps[0].IsTerminal.ShouldBeTrue();
        lineage.Steps[0].RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
        lineage.Steps[1].PredecessorId.ShouldBe(predecessorOp);
        lineage.Links.ShouldContain((predecessorOp, successorOp));

        AuditEnvelope illegalReopen = WormAuditTestData.Envelope(
            TenantAlpha,
            commandName: nameof(ResumeEmailAssociationReview),
            resourceId: predecessorOp,
            correlationId: "01ARZ3NDEKTSV4RRFFQ69G5K03") with
        {
            StateTransition = "Skipped->NeedsReview",
            Outcome = "NeedsReview",
            ReasonCode = ChatBotMessageCodes.CommandAccepted,
            SourceEvidenceRefs = ["illegal-reopen-ref"],
        };

        ReconstructedOperationLineage tampered = AuditOperationReconstructor.ReconstructLineage([skippedEnvelope, illegalReopen]);
        tampered.IsValid.ShouldBeFalse();
        tampered.TerminalImmutabilityPreserved.ShouldBeFalse();
        tampered.FailureReason.ShouldBe("terminal_record_reopened_in_place");
    }

    private static CommandSubmissionResponse AcceptedResponse(string commandId, string operationId)
        => new()
        {
            CommandId = commandId,
            OperationId = operationId,
            CorrelationId = CorrelationId,
            LifecycleState = GeneratedLifecycleState.Proposed,
            AcceptedAt = BaseTime,
        };

    private static CommandEnvelope Envelope(string commandType, string aggregateId, string messageId)
        => new(
            messageId,
            TenantAlpha,
            ChatBotEventStore.DomainName,
            aggregateId,
            commandType,
            [],
            CorrelationId,
            null,
            ActorAlpha,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["actorType"] = "worker",
                ["surfaceOrigin"] = "worker",
            });

    private static ChatBotGatewayContext GatewayContext(IChatBotCommand command, string commandId)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim("sub", ActorAlpha)], "test"));
        return new ChatBotGatewayContext(
            new ChatBotCommandSubmission(
                principal,
                new CommandSubmissionRequest
                {
                    CommandType = command.GetType().Name,
                    CommandId = commandId,
                    Command = command,
                },
                CorrelationId,
                null),
            new ChatBotAuthenticatedActor(ActorAlpha, principal, "human"),
            new ChatBotTenantBinding(TenantAlpha));
    }

    private sealed class FixedClock(DateTimeOffset now) : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}
