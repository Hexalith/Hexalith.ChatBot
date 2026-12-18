using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Operations;

public static class AssociationAggregateTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string Tenant = "tenant-alpha";

    [Fact]
    public static void HandleAssociationScoringShouldEmitAutoAssociatedMetadataOnlyEvent()
    {
        DomainResult result = Score(Automatic());

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociatedToProject associated = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociatedToProject>();
        associated.TenantId.ShouldBe(Tenant);
        associated.IntakeId.ShouldBe(IntakeId);
        associated.ProjectId.ShouldBe("project-001");
        associated.ConfidenceScore.ShouldBe(0.9);
        associated.CorrelationId.ShouldBe(CorrelationId);
        associated.RedactionState.ShouldBe("metadata_only");
        associated.ActorId.ShouldBe("actor-alpha");
        associated.ActorType.ShouldBe("system");
        associated.DecisionKind.ShouldBe("associate");
        associated.SurfaceOrigin.ShouldBe("worker");
        associated.DecidedAt.ShouldBe(new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero));

        string serialized = System.Text.Json.JsonSerializer.Serialize(associated);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
    }

    [Fact]
    public static void AutomaticAssociationRetainsOnlyDisclosableArchivedExclusionsFromOtherNominations()
    {
        AssociationExclusion archived = new("project-002", AssociationExclusionState.Archived,
            AssociationReasonCode.NoAuthorizedCandidate, "association-source:archive", "archive-digest");
        var command = Automatic() with { Exclusions = [archived] };
        var accepted = Score(command).Events.Single().ShouldBeOfType<MailboxEmailAssociatedToProject>();
        accepted.ProjectId.ShouldBe("project-001");
        accepted.Exclusions.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(archived);
        var replay = new GovernedOperationState();
        replay.Apply(JsonSerializer.Deserialize<MailboxEmailAssociatedToProject>(JsonSerializer.Serialize(accepted))!);
        var source = replay.AssociationDecisionSource.ShouldNotBeNull();
        source.Exclusions.ShouldHaveSingleItem().ShouldBe(archived);
        var winner = source.Candidates.ShouldHaveSingleItem();
        winner.ProjectId.ShouldBe(accepted.ProjectId);
        winner.EvidenceRefs.ShouldBe(accepted.EvidenceRefs);
        winner.ConfidenceInputs.ShouldBe(accepted.ConfidenceInputs);
        var correction = CorrectionCommand(accepted.SourceVersion,
            evidenceFingerprint: winner.EvidenceRefs.Single().EvidenceFingerprint) with { TargetProjectId = "project-003" };
        GovernedOperationAggregate.Handle(correction, replay, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .IsSuccess.ShouldBeTrue();
        Score(command with { Exclusions = [archived with { ProjectId = accepted.ProjectId }] }).IsRejection.ShouldBeTrue();
        Score(command with { Exclusions = [archived with { State = AssociationExclusionState.Stale }] }).IsRejection.ShouldBeTrue();
    }

    [Fact]
    public static void HandleAssociationScoringShouldEmitFailedClosedForNonAutoOutcome()
    {
        DomainResult result = Score(Command(AssociationScoringOutcome.FailedClosed) with { Candidates = [], DeterministicSignals = [] });

        result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>()
            .ReasonCodes.ShouldContain(AssociationReasonCode.NoAuthorizedCandidate);
    }

    [Fact]
    public static void HandleAssociationScoringShouldRouteAmbiguousCandidatesToNeedsReview()
    {
        ScoreMailboxMessageAssociation command = Command(
            AssociationScoringOutcome.CandidatesGenerated,
            AssociationThresholdBand.Ambiguous,
            0.75);

        DomainResult result = Score(command);

        result.IsSuccess.ShouldBeTrue();
        result.Events.ShouldNotContain(static e => e is MailboxEmailAssociatedToProject);
        MailboxAssociationCandidatesGenerated routed = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        routed.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        routed.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        routed.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        routed.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
    }

    [Fact]
    public static void HandleAssociationScoringShouldRouteLowConfidenceCandidatesToNeedsReviewAndPreserveCandidates()
    {
        ScoreMailboxMessageAssociation command = Command(
            AssociationScoringOutcome.CandidatesGenerated,
            AssociationThresholdBand.FailClosed,
            0.55);

        DomainResult result = Score(command);

        result.IsSuccess.ShouldBeTrue();
        MailboxAssociationCandidatesGenerated routed = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        routed.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        routed.Candidates.ShouldHaveSingleItem().ConfidenceScore.ShouldBe(0.55);
        routed.ReasonCodes.ShouldContain(AssociationReasonCode.MissingRequiredEvidence);
    }

    [Fact]
    public static void HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent()
    {
        GovernedOperationState state = StateWithNeedsReviewCandidates();
        AssociateEmailToProject command = new(
            AssociationId,
            IntakeId,
            "project-001",
            AssociationDecisionKind.Associate,
            "Reviewed safe metadata.",
            "hash-project",
            1,
            "chatbot.association-decision-command.v1");

        DomainResult result = GovernedOperationAggregate.Handle(command, state, DecisionEnvelope(nameof(AssociateEmailToProject)));

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationConfirmed confirmed = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociationConfirmed>();
        confirmed.TenantId.ShouldBe(Tenant);
        confirmed.ActorId.ShouldBe("actor-alpha");
        confirmed.ActorType.ShouldBe("human");
        confirmed.SurfaceOrigin.ShouldBe("ui");
        confirmed.DecisionKind.ShouldBe(AssociationDecisionKind.Associate);
        confirmed.ProjectId.ShouldBe("project-001");
        confirmed.EvidenceRefs.ShouldHaveSingleItem().EvidenceFingerprint.ShouldBe("hash-project");
        confirmed.DecisionNote.ShouldBe("Reviewed safe metadata.");
        confirmed.RedactionState.ShouldBe("metadata_only");
        confirmed.SourceVersion.ShouldBe(2);

        string serialized = System.Text.Json.JsonSerializer.Serialize(confirmed);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
        serialized.ShouldNotContain("raw-body", Case.Insensitive);
    }

    [Fact]
    public static void HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes()
    {
        GovernedOperationState state = StateWithNeedsReviewCandidates();
        AssociateEmailToProject stale = new(
            AssociationId,
            IntakeId,
            "project-001",
            AssociationDecisionKind.Associate,
            null,
            "old-hash",
            1,
            "chatbot.association-decision-command.v1");
        RejectEmailProjectAssociation unsafeNote = new(
            AssociationId,
            IntakeId,
            AssociationDecisionKind.Reject,
            "Bearer secret raw-body",
            "hash-project",
            1,
            "chatbot.association-decision-command.v1");

        GovernedOperationAggregate.Handle(stale, state, DecisionEnvelope(nameof(AssociateEmailToProject)))
            .Events[0].ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>()
            .ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(unsafeNote, state, DecisionEnvelope(nameof(RejectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_decision_note");
    }

    [Fact]
    public static void HandleAssociationCorrectionShouldSupersedePriorDecisionWithoutMutatingHistory()
    {
        GovernedOperationState state = StateWithAssociatedDecision();
        CorrectEmailProjectAssociation command = new(
            AssociationId,
            IntakeId,
            "project-001",
            "project-002",
            AssociationCorrectionKind.ProjectReassignment,
            "Wrong project selected from safe metadata.",
            AssociationId,
            "hash-project-002",
            2,
            "chatbot.association-correction-command.v1");

        DomainResult result = GovernedOperationAggregate.Handle(command, state, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)));

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationCorrected corrected = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        corrected.TenantId.ShouldBe(Tenant);
        corrected.ActorId.ShouldBe("actor-alpha");
        corrected.ActorType.ShouldBe("human");
        corrected.SurfaceOrigin.ShouldBe("ui");
        corrected.CorrectionKind.ShouldBe(AssociationCorrectionKind.ProjectReassignment);
        corrected.PriorProjectId.ShouldBe("project-001");
        corrected.CorrectedProjectId.ShouldBe("project-002");
        corrected.PredecessorAssociationId.ShouldBe(AssociationId);
        corrected.SupersedesAssociationId.ShouldBe(AssociationId);
        corrected.CorrectionRationale.ShouldBe("Wrong project selected from safe metadata.");
        corrected.RedactionState.ShouldBe("metadata_only");
        corrected.SourceVersion.ShouldBe(3);

        string serialized = System.Text.Json.JsonSerializer.Serialize(corrected);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
        serialized.ShouldNotContain("raw-body", Case.Insensitive);
    }

    [Fact]
    public static void HandleAssociationCorrectionShouldRejectStaleUnsafeAndInvalidLifecycleRequests()
    {
        GovernedOperationState associated = StateWithAssociatedDecision();
        GovernedOperationState needsReview = StateWithNeedsReviewCandidates();

        CorrectEmailProjectAssociation stale = CorrectionCommand(sourceVersion: 1);
        CorrectEmailProjectAssociation unsafeRationale = CorrectionCommand(rationale: "Bearer secret raw-body");
        CorrectEmailProjectAssociation staleFingerprint = CorrectionCommand(evidenceFingerprint: "untrusted-fingerprint");
        CorrectEmailProjectAssociation invalidLifecycle = CorrectionCommand();

        GovernedOperationAggregate.Handle(stale, associated, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(unsafeRationale, associated, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_correction_rationale");
        GovernedOperationAggregate.Handle(staleFingerprint, associated, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(invalidLifecycle, needsReview, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_association_lifecycle_transition");
    }

    [Fact]
    public static void HandleAssociationScoringShouldRouteScorerErrorFailClosedToNeedsReviewWithEmptyCandidates()
    {
        ScoreMailboxMessageAssociation command = Command(
            AssociationScoringOutcome.FailedClosed,
            AssociationThresholdBand.FailClosed,
            0.0) with
        {
            Candidates = [],
            Result = Command(AssociationScoringOutcome.FailedClosed).Result! with
            {
                ReasonCodes = [AssociationReasonCode.ScorerError],
            },
        };

        DomainResult result = Score(command);

        result.IsSuccess.ShouldBeTrue();
        MailboxAssociationScoringFailedClosed routed = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        routed.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        routed.ReasonCodes.ShouldContain(AssociationReasonCode.ScorerError);
    }

    [Fact]
    public static void SourceLinkedEmptyScoringEvidenceReplaysAsNeedsReview()
    {
        ScoreMailboxMessageAssociation command = Command(AssociationScoringOutcome.FailedClosed) with
        {
            DeterministicSignals = [],
            Candidates = [],
        };
        MailboxAssociationScoringFailedClosed source = Score(command)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        GovernedOperationState replay = new();
        replay.Apply(source);
        replay.AssociationLifecycleState.ShouldBe(LifecycleState.NeedsReview);
        replay.AssociationDecisionSource.ShouldNotBeNull().IntakeId.ShouldBe(IntakeId);
        replay.AssociationDecisionSource.AssociationId.ShouldBe(AssociationId);
        replay.CurrentAssociationProjectId.ShouldBeNull();
        GovernedOperationAggregate.Handle(command, replay, Envelope())
            .Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationInvalidRejection>()
            .ReasonCode.ShouldBe("association_scoring_already_recorded");
    }

    [Fact]
    public static void EmptyScoringSignalsCannotCreateAnAutomaticDecision()
    {
        ScoreMailboxMessageAssociation command = Command(AssociationScoringOutcome.AutoAssociated) with { DeterministicSignals = [] };
        GovernedOperationAggregate.Handle(command, null, Envelope())
            .Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_association_scoring_payload");
    }

    [Fact]
    public static void HandleAssociationScoringShouldRejectAutoAssociationBelowPolicyThreshold()
    {
        ScoreMailboxMessageAssociation command = Command(AssociationScoringOutcome.AutoAssociated) with
        {
            Candidates =
            [
                Command(AssociationScoringOutcome.AutoAssociated).Candidates![0] with { ConfidenceScore = 0.79 },
            ],
            Result = Command(AssociationScoringOutcome.AutoAssociated).Result! with
            {
                ConfidenceScore = 0.79,
            },
        };

        DomainResult result = GovernedOperationAggregate.Handle(command, null, Envelope());

        result.IsRejection.ShouldBeTrue();
        result.Events[0].ShouldBeOfType<MailboxAssociationInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_auto_association_scoring_payload");
    }

    [Fact]
    public static void HandleAssociationScoringShouldRejectFailedClosedPayloadWithCandidates()
    {
        DomainResult result = GovernedOperationAggregate.Handle(Command(AssociationScoringOutcome.FailedClosed), null, Envelope());

        result.IsRejection.ShouldBeTrue();
        result.Events[0].ShouldBeOfType<MailboxAssociationInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_fail_closed_association_scoring_payload");
    }

    [Fact]
    public static void HandleInvalidAssociationScoringShouldReturnStructuredRejection()
    {
        DomainResult result = GovernedOperationAggregate.Handle(Command(AssociationScoringOutcome.AutoAssociated) with { AssociationId = "not-a-ulid" }, null, Envelope());

        result.IsRejection.ShouldBeTrue();
        result.Events[0].ShouldBeOfType<MailboxAssociationInvalidRejection>().ReasonCode.ShouldBe("invalid_association_identity");
        result.Events[0].ShouldBeAssignableTo<IRejectionEvent>();
    }

    [Theory]
    [InlineData(0.79, 0.55, null)]
    [InlineData(0.79, 0.55, "caller-run")]
    [InlineData(0.91, 0.61, null)]
    public static void LegacyThresholdPolicyMustRefuseDirectActivation(double high, double low, string? evaluationRun)
    {
        SetAssociationConfidenceThresholds command = new("association", high, low, "policy-v1", evaluationRun, null);

        DomainResult result = GovernedOperationAggregate.Handle(command, null, Envelope());

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<AssociationThresholdPolicyInvalidRejection>()
            .ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public static void DelayedCompletionRequiresTheSamePendingOperationPolicyAndRevision()
    {
        var pending = Command(AssociationScoringOutcome.FailedClosed) with
        {
            DeterministicSignals = [],
            Candidates = [],
            Result = Command(AssociationScoringOutcome.FailedClosed).Result! with { RoutingReason = AssociationRoutingAudit.PendingReason },
        };
        var first = Score(pending).Events.Single().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        GovernedOperationState state = new();
        state.Apply(JsonSerializer.Deserialize<MailboxAssociationScoringFailedClosed>(JsonSerializer.Serialize(first))!);
        state.CurrentAssociationProjectId.ShouldBeNull();
        state.PendingAssociation.ShouldNotBeNull().OperationId.ShouldBe(Envelope().MessageId);
        var completion = Automatic() with { ExpectedRevision = 1, PendingOperationId = Envelope().MessageId };
        Score(completion with { ExpectedRevision = 0 }, state).IsRejection.ShouldBeTrue();
        Score(completion with { PendingOperationId = IntakeId }, state).IsRejection.ShouldBeTrue();
        Score(completion, state, policy: new string('b', 64)).IsRejection.ShouldBeTrue();

        var completed = Score(completion, state).Events.Single().ShouldBeOfType<MailboxEmailAssociatedToProject>();
        completed.SourceVersion.ShouldBe(2);
        completed.RoutingAudit!.OperationId.ShouldBe(first.RoutingAudit!.OperationId);
        completed.RoutingAudit.Pending.ShouldBeFalse();
        state.Apply(JsonSerializer.Deserialize<MailboxEmailAssociatedToProject>(JsonSerializer.Serialize(completed))!);
        state.PendingAssociation.ShouldBeNull();
        state.CurrentAssociationProjectId.ShouldBe("project-001");
        Score(completion, state).IsRejection.ShouldBeTrue();

        GovernedOperationState intervened = new();
        intervened.Apply(first);
        intervened.Apply(new MailboxEmailAssociationDeferred(AssociationId, IntakeId, Tenant, "reviewer", "human",
            first.SourceMailboxId, first.SourceConversationId, first.SourceThreadId, AssociationDecisionKind.Defer,
            [], [], 0, first.ThresholdBand, first.ReasonCodes, first.ThresholdPolicyVersion, first.DerivationKernelVersion,
            first.DetectedAt, first.DetectedAt.AddMinutes(1), "m365-mailbox-intake", first.RedactionState, first.RetentionClass,
            2, first.SchemaVersion, CorrelationId, "ui", null, "metadata_only", first.ThresholdPolicyVersion));
        Score(completion, intervened).IsRejection.ShouldBeTrue();
        Score(completion with { ExpectedRevision = 2 }, intervened).IsRejection.ShouldBeTrue();
        intervened.AssociationLifecycleState.ShouldBe(LifecycleState.Deferred);
        intervened.CurrentAssociationProjectId.ShouldBeNull();
    }

    [Fact]
    public static void SubmittedEligibilityAndInconsistentOrMissingEvidenceCannotCommit()
    {
        var score = Automatic();
        GovernedOperationAggregate.Handle(score, null, Envelope()).IsRejection.ShouldBeTrue();
        Score(score with { Candidates = [score.Candidates![0] with { EvidenceRefs = [] }] }).IsRejection.ShouldBeTrue();
        Score(score with { Candidates = [score.Candidates![0] with { ConfidenceInputs = [] }] }).IsRejection.ShouldBeTrue();
        Score(score with { Result = score.Result! with
        {
            ReasonCodes = [AssociationReasonCode.RequiredEvidencePresent, AssociationReasonCode.ConflictingDeterministicEvidence],
        } }).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(score with { Result = score.Result! with { ConfidenceScore = double.NaN } },
            null, Envelope()).IsRejection.ShouldBeTrue();
    }

    private static ScoreMailboxMessageAssociation Automatic()
    {
        var command = Command(AssociationScoringOutcome.AutoAssociated);
        var verified = DeterministicAssociationScorer.Score(new(AssociationId, IntakeId, command.SourceMailboxId,
            command.SourceConversationId, command.SourceThreadId, command.DeterministicSignals,
            [new("project-001", "Project One", command.DeterministicSignals)], [], command.ThresholdPolicy!,
            command.Result!.DetectedAt, CorrelationId, RequiredEvidence: [AssociationSignalClass.ExplicitProjectIdentifier]));
        return command with { Candidates = verified.Candidates, Result = verified.Result, StrictnessPolicy = verified.Result.StrictnessPolicy };
    }

    private static DomainResult Score(ScoreMailboxMessageAssociation command, GovernedOperationState? state = null, string? policy = null)
    {
        var envelope = Envelope();
        string delivery = command.PendingOperationId is null ? envelope.MessageId : "01ARZ3NDEKTSV4RRFFQ69G5FAF";
        AssociationRoutingAudit binding = new(command.PendingOperationId ?? delivery, delivery, Tenant, envelope.UserId,
            "system", "worker", CorrelationId, command.ExpectedRevision ?? 0, 2, new string('c', 64),
            policy ?? new string('a', 64), [AssociationSignalClass.ExplicitProjectIdentifier], AssociationRoutingAudit.Digest(command),
            AssociationRoutingAudit.ReasonFor(command.Result!), command.Result!.RoutingReason == AssociationRoutingAudit.PendingReason);
        return GovernedOperationAggregate.Handle(command, state, envelope with
        {
            MessageId = delivery,
            Payload = JsonSerializer.SerializeToUtf8Bytes(binding.Bind(command)),
            Extensions = new() { ["actorType"] = "system", ["surfaceOrigin"] = "worker" },
        });
    }

    private static ScoreMailboxMessageAssociation Command(
        AssociationScoringOutcome outcome,
        AssociationThresholdBand? thresholdBand = null,
        double? confidenceScore = null,
        bool includeCorrectionCandidate = false)
    {
        double score = confidenceScore ?? (outcome == AssociationScoringOutcome.FailedClosed ? 0.0 : 0.9);
        AssociationThresholdBand band = thresholdBand ?? (outcome == AssociationScoringOutcome.FailedClosed ? AssociationThresholdBand.FailClosed : AssociationThresholdBand.Auto);
        List<AssociationCandidate> candidates =
        [
            new(
                "project-001",
                "Project One",
                score,
                1,
                [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                [new AssociationEvidenceReference("mailbox:project-id", "hash-project", "ExplicitProjectIdentifier")],
                [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.9, "mailbox:project-id", "hash-project")],
                true),
        ];
        if (includeCorrectionCandidate)
        {
            candidates.Add(new AssociationCandidate(
                "project-002",
                "Project Two",
                0.74,
                2,
                [AssociationReasonCode.MailboxRoutingRuleMatched],
                [new AssociationEvidenceReference("mailbox:project-alias", "hash-project-002", "ProjectAlias")],
                [new AssociationConfidenceInput(AssociationSignalClass.MailboxRoutingRule, AssociationReasonCode.MailboxRoutingRuleMatched, 0.74, "mailbox:project-alias", "hash-project-002")],
                true));
        }
        AssociationScoringResult result = new(
            score,
            band,
            outcome,
            outcome == AssociationScoringOutcome.FailedClosed
                ? [AssociationReasonCode.NoAuthorizedCandidate]
                : band == AssociationThresholdBand.FailClosed
                    ? [AssociationReasonCode.MissingRequiredEvidence]
                    : [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            DeterministicAssociationScorer.CurrentKernelVersion,
            new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            "controlled-mailbox-001",
            IntakeId,
            "conversation-001",
            "thread-001",
            CorrelationId,
            "metadata_only",
            "collaboration_input",
            DeterministicAssociationScorer.ResultSchemaVersion);

        return new ScoreMailboxMessageAssociation(
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            [new AssociationDeterministicSignal(AssociationSignalClass.ExplicitProjectIdentifier, "project-001", "mailbox:project-id", "hash-project", 0.9, true)],
            AssociationThresholdPolicySnapshot.DefaultM0,
            candidates,
            [],
            result,
            DeterministicAssociationScorer.CurrentKernelVersion);
    }

    private static CommandEnvelope Envelope()
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAA",
            Tenant,
            ChatBotEventStore.DomainName,
            AssociationId,
            nameof(ScoreMailboxMessageAssociation),
            [],
            CorrelationId,
            null,
            "actor-alpha",
            null);

    private static CommandEnvelope DecisionEnvelope(string commandType)
        => Envelope() with
        {
            CommandType = commandType,
            UserId = "actor-alpha",
            Extensions = new Dictionary<string, string>
            {
                ["surfaceOrigin"] = "ui",
                ["actorType"] = "human",
                ["decidedAt"] = "2026-05-31T09:15:00.0000000+00:00",
            },
        };

    private static GovernedOperationState StateWithNeedsReviewCandidates(bool includeCorrectionCandidate = false)
    {
        DomainResult routed = Score(Command(AssociationScoringOutcome.CandidatesGenerated, AssociationThresholdBand.Ambiguous, 0.75, includeCorrectionCandidate));
        GovernedOperationState state = new();
        state.Apply(routed.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>());
        return state;
    }

    private static GovernedOperationState StateWithAssociatedDecision()
    {
        GovernedOperationState state = StateWithNeedsReviewCandidates(includeCorrectionCandidate: true);
        AssociateEmailToProject decision = new(
            AssociationId,
            IntakeId,
            "project-001",
            AssociationDecisionKind.Associate,
            "Reviewed safe metadata.",
            "hash-project",
            1,
            "chatbot.association-decision-command.v1");
        MailboxEmailAssociationConfirmed confirmed = GovernedOperationAggregate
            .Handle(decision, state, DecisionEnvelope(nameof(AssociateEmailToProject)))
            .Events
            .ShouldHaveSingleItem()
            .ShouldBeOfType<MailboxEmailAssociationConfirmed>();
        state.Apply(confirmed);
        return state;
    }

    private static CorrectEmailProjectAssociation CorrectionCommand(
        long sourceVersion = 2,
        string? rationale = "Wrong project selected from safe metadata.",
        string evidenceFingerprint = "hash-project-002")
        => new(
            AssociationId,
            IntakeId,
            "project-001",
            "project-002",
            AssociationCorrectionKind.ProjectReassignment,
            rationale,
            AssociationId,
            evidenceFingerprint,
            sourceVersion,
            "chatbot.association-correction-command.v1");
}
