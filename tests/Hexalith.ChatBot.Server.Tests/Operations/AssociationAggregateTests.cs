using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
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
    private const string Schema = "chatbot.association-decision-command.v1";
    private static readonly string Initial = AssociationDecisionSlot.ForRound(AssociationId, 0);
    private static readonly string Slot = AssociationDecisionSlot.ForRound(AssociationId, 1);
    private static readonly string Second = AssociationDecisionSlot.ForRound(AssociationId, 2);
    private static readonly string Third = AssociationDecisionSlot.ForRound(AssociationId, 3);
    private static readonly DateTimeOffset _now = new(2026, 5, 31, 9, 15, 0, TimeSpan.Zero);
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
            Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };

        DomainResult result = GovernedOperationAggregate.Handle(command, state, Admitted(command, state));

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationConfirmed confirmed = result.Events[0].ShouldBeOfType<MailboxEmailAssociationConfirmed>();
        confirmed.TenantId.ShouldBe(Tenant);
        confirmed.ActorId.ShouldBe("actor-alpha");
        confirmed.ActorType.ShouldBe("human");
        confirmed.SurfaceOrigin.ShouldBe("ui");
        confirmed.DecisionKind.ShouldBe(AssociationDecisionKind.Associate);
        confirmed.ProjectId.ShouldBe("project-001");
        confirmed.EvidenceRefs.ShouldHaveSingleItem().EvidenceFingerprint.ShouldBe("hash-project");
        confirmed.DecisionNote.ShouldBeNull();
        var note = result.Events[1].ShouldBeOfType<MailboxAssociationAnnotated>();
        note.EnvelopeId.ShouldBe(confirmed.DecisionAudit!.EnvelopeId);
        note.Rationale.ShouldBe("Reviewed safe metadata.");
        confirmed.DecisionAudit.NoteReference.ShouldBe(note.NoteReference);
        confirmed.CandidateProjectIds.ShouldBe(["project-001"]);
        confirmed.RedactionState.ShouldBe("metadata_only");
        confirmed.SourceVersion.ShouldBe(2);

        string serialized = System.Text.Json.JsonSerializer.Serialize(confirmed);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
        serialized.ShouldNotContain("raw-body", Case.Insensitive);
    }

    [Fact]
    public static void ConfirmationPreservesOnlyTheSelectedScoreBandAndSignal()
    {
        var scored = Score(Command(AssociationScoringOutcome.CandidatesGenerated, includeCorrectionCandidate: true))
            .Events.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var state = new GovernedOperationState();
        state.Apply(scored with { RoutingAudit = scored.RoutingAudit! with { RequiredEvidence = [] } });
        var command = new AssociateEmailToProject(AssociationId, IntakeId, "project-002", AssociationDecisionKind.Associate,
            null, "hash-project-002", 1, Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };
        var selected = GovernedOperationAggregate.Handle(command, state, Admitted(command, state))
            .Events.Single().ShouldBeOfType<MailboxEmailAssociationConfirmed>();

        selected.ConfidenceScore.ShouldBe(0.74);
        selected.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        selected.Candidates!.Single().Rank.ShouldBe(1);
        var evidence = selected.EvidenceRefs.Single();
        evidence.ConfidenceContribution.ShouldBe(0.74);
        evidence.RetentionClass.ShouldBe("collaboration_input");
        evidence.SignalClass.ShouldBe("mailbox-routing-rule");
        evidence.MatchedValueDisplayToken.ShouldBe("hash-project-002");
        JsonSerializer.Serialize(selected).ShouldNotContain("project-001");

        foreach (var invalid in new[]
        {
            scored,
            scored with { Candidates = [scored.Candidates[1] with { ConfidenceScore = 1 }], RoutingAudit = scored.RoutingAudit! with { RequiredEvidence = [] } },
            scored with { Candidates = [scored.Candidates[1] with { RequiredEvidenceComplete = false }], RoutingAudit = scored.RoutingAudit! with { RequiredEvidence = [] } },
        })
        {
            var inconsistent = new GovernedOperationState();
            inconsistent.Apply(invalid);
            GovernedOperationAggregate.Handle(command, inconsistent, Admitted(command, inconsistent)).IsRejection.ShouldBeTrue();
            inconsistent.DecisionHistory.ShouldBeEmpty();
        }
        var swapped = command with { CandidateEvidenceFingerprint = "hash-project" };
        GovernedOperationAggregate.Handle(swapped, state, Admitted(swapped, state)).IsRejection.ShouldBeTrue();
        var wrongRound = command with { DecisionSlotId = Second };
        GovernedOperationAggregate.Handle(wrongRound, state, Admitted(wrongRound, state)).IsRejection.ShouldBeTrue();
    }

    [Fact]
    public static void AssociationDecisionRejectsEmailShapedSignalBeforeProjection()
    {
        var scored = Score(Command(AssociationScoringOutcome.CandidatesGenerated))
            .Events.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var candidate = scored.Candidates[0];
        const string unsafeFingerprint = "user@example.test";
        var state = new GovernedOperationState();
        state.Apply(scored with
        {
            Candidates = [candidate with
            {
                EvidenceRefs = [candidate.EvidenceRefs.Single() with { EvidenceFingerprint = unsafeFingerprint, MatchedValueDisplayToken = null }],
                ConfidenceInputs = [candidate.ConfidenceInputs.Single() with { EvidenceFingerprint = unsafeFingerprint }],
            }],
        });
        var reject = new RejectEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Reject,
            null, scored.RoutingAudit!.CaptureDigest!, 1, Schema) { ExpectedRevision = 1, DecisionSlotId = Slot, Reason = "no-match" };
        GovernedOperationAggregate.Handle(reject, state, Admitted(reject, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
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
            Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };
        RejectEmailProjectAssociation unsafeNote = new(
            AssociationId,
            IntakeId,
            AssociationDecisionKind.Reject,
            "Bearer secret raw-body",
            "hash-project",
            1,
            Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };

        GovernedOperationAggregate.Handle(stale, state, Admitted(stale, state))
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
                [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, score, "mailbox:project-id", "hash-project")],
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

    private static CommandEnvelope Admitted(IChatBotCommand command, GovernedOperationState state,
        DateTimeOffset? checkedAt = null, string actor = "actor-alpha", bool worker = false,
        AssociationDecisionSourceSnapshot? received = null, string? delivery = null)
    {
        var input = AssociationDecisionInput.From(command);
        var source = received ?? state.AssociationDecisionSource!;
        DateTimeOffset now = checkedAt ?? _now;
        var proof = AssociationDecisionAudit.Create(input, source, delivery ?? input.Slot!, actor,
            worker ? "service" : "human", worker ? "worker" : "ui", CorrelationId, new string('a', 64), new string('b', 64), now, now.AddMinutes(2));
        return Envelope() with
        {
            UserId = actor,
            CommandType = command.GetType().Name,
            MessageId = delivery ?? input.Slot!,
            Payload = JsonSerializer.SerializeToUtf8Bytes(proof.Bind(input, source)),
            Extensions = new() { ["surfaceOrigin"] = worker ? "worker" : "ui", ["actorType"] = worker ? "service" : "human",
                ["decidedAt"] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture) },
        };
    }

    [Fact]
    public static void DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision()
    {
        var state = StateWithNeedsReviewCandidates();
        var defer = new DeferEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Defer, null,
            "hash-project", 1, Schema) { ExpectedRevision = 1, DecisionSlotId = Slot, Reason = "waiting",
                OwnerId = "reviewer", RevisitAt = _now.AddDays(1) };
        var accepted = GovernedOperationAggregate.Handle(defer, state, Admitted(defer, state));
        var deferred = accepted.Events.Single().ShouldBeOfType<MailboxEmailAssociationDeferred>();
        state.Apply(JsonSerializer.Deserialize<MailboxEmailAssociationDeferred>(JsonSerializer.Serialize(deferred))!);
        state.CurrentAssociationProjectId.ShouldBeNull();
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Deferred);
        var premature = defer with { DecisionSlotId = Second, ExpectedRevision = 2, SourceVersion = 2 };
        GovernedOperationAggregate.Handle(premature, state, Admitted(premature, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(defer, state, Admitted(defer, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("association_already_decided");
        var resume = new ResumeEmailAssociationReview(AssociationId, IntakeId, "hash-project", 2, Schema, Second, 2);
        var due = _now.AddDays(1);
        GovernedOperationAggregate.Handle(resume, state, Admitted(resume, state, due)).IsSuccess.ShouldBeFalse();
        GovernedOperationAggregate.Handle(resume, state, Admitted(resume, state, _now, "reviewer")).IsSuccess.ShouldBeFalse();
        var resumed = GovernedOperationAggregate.Handle(resume, state, Admitted(resume, state, due, "reviewer"));
        state.Apply(resumed.Events.Single().ShouldBeOfType<MailboxEmailAssociationResumed>());
        state.AssociationLifecycleState.ShouldBe(LifecycleState.NeedsReview);
        state.CurrentAssociationProjectId.ShouldBeNull();
        var reject = new RejectEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Reject,
            null, "hash-project", 3, Schema) { ExpectedRevision = 3, DecisionSlotId = Third, Reason = "no-match" };
        var rejected = GovernedOperationAggregate.Handle(reject, state, Admitted(reject, state, due));
        state.Apply(rejected.Events.Single().ShouldBeOfType<MailboxEmailAssociationRejected>());
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Rejected);
        state.DecisionHistory[Slot].OwnerId.ShouldBe("reviewer");
        state.DecisionHistory[Third].Reason.ShouldBe("no-match");
        state.CurrentAssociationProjectId.ShouldBeNull();
        GovernedOperationAggregate.Handle(defer, state, Admitted(defer, state)).IsSuccess.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true, "duplicate")]
    [InlineData(false, "declared-exclusion")]
    public static void OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip(bool worker, string reason)
    {
        GovernedOperationState state = new();
        var source = StateWithNeedsReviewCandidates().AssociationDecisionSource! with
        {
            LifecycleState = LifecycleState.Received,
            Candidates = [],
            SourceVersion = 2,
        };
        var mark = new MarkEmailAssociationNeedsReview(AssociationId, IntakeId, AssociationDecisionKind.NeedsReview, null,
            source.CaptureDigest!, 2, Schema) { ExpectedRevision = 0, DecisionSlotId = Initial };
        var marked = GovernedOperationAggregate.Handle(mark, state, Admitted(mark, state, worker: worker, received: source));
        marked.IsSuccess.ShouldBe(worker);
        if (worker)
        {
            var review = new GovernedOperationState();
            review.Apply(marked.Events.Single().ShouldBeOfType<MailboxEmailAssociationMarkedNeedsReview>());
            review.AssociationLifecycleState.ShouldBe(LifecycleState.NeedsReview);
            review.AssociationDecisionSource!.IntakeId.ShouldBe(IntakeId);
        }

        var skip = new SkipEmailAssociation(AssociationId, IntakeId, source.CaptureDigest!, 2, Schema, Initial, 0, reason, "proof-001");
        var skipped = GovernedOperationAggregate.Handle(skip, state, Admitted(skip, state, worker: worker, received: source));
        var committed = skipped.Events.Single().ShouldBeOfType<MailboxEmailAssociationSkipped>();
        var replay = JsonSerializer.Deserialize<MailboxEmailAssociationSkipped>(JsonSerializer.Serialize(committed))!;
        state.Apply(replay);
        replay.SuccessorAssociationId.ShouldBe(committed.SuccessorAssociationId);
        replay.SuccessorAssociationId.ShouldNotBe(AssociationId);
        AssociationWorkflowId.TryParse(replay.SuccessorAssociationId, out _).ShouldBeTrue();
        state.LastDecision!.SuccessorAssociationId.ShouldBe(replay.SuccessorAssociationId);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Skipped);
        state.CurrentAssociationProjectId.ShouldBeNull();
        state.LastDecision!.SkipProof.ShouldBe("proof-001");
        GovernedOperationAggregate.Handle(mark, state, Admitted(mark, state, worker: true, received: source)).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public static void AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence()
    {
        var state = StateWithAssociatedDecision();
        var annotation = new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, Slot, "note-123", Second, 2, Schema);
        var missing = annotation with { EnvelopeId = Third };
        GovernedOperationAggregate.Handle(missing, state, Admitted(missing, state)).IsSuccess.ShouldBeFalse();
        var result = GovernedOperationAggregate.Handle(annotation, state, Admitted(annotation, state));
        state.Apply(result.Events.Single().ShouldBeOfType<MailboxAssociationAnnotated>());
        state.Annotations.Single().EnvelopeId.ShouldBe(Slot);
        var next = annotation with { ExpectedRevision = 3, DecisionSlotId = Third };
        var chained = next with { EnvelopeId = Second };
        GovernedOperationAggregate.Handle(chained, state, Admitted(chained, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(next, state, Admitted(next, state, delivery: Second))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("association_already_decided");
        GovernedOperationAggregate.Handle(next, state, Admitted(next, state)).IsSuccess.ShouldBeTrue();
        state.LastDecision!.EnvelopeId.ShouldBe(Slot);
        state.CurrentAssociationProjectId.ShouldBe("project-001");
        state.LastAppliedSourceVersion.ShouldBe(3);
        GovernedOperationAggregate.Handle(CorrectionCommand(), state, DecisionEnvelope(nameof(CorrectEmailProjectAssociation))).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(CorrectionCommand(sourceVersion: 3), state,
            DecisionEnvelope(nameof(CorrectEmailProjectAssociation))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public static void NoteAdvancesHumanCorrectionCursorWithoutChangingScheduledPropagationGeneration()
    {
        var state = StateWithAssociatedDecision();
        var envelope = DecisionEnvelope(nameof(CorrectEmailProjectAssociation));
        var correction = GovernedOperationAggregate.Handle(CorrectionCommand(), state, envelope)
            .Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        state.Apply(correction);
        var annotation = new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, Slot, "note-123", Third, 3, Schema);
        var note = GovernedOperationAggregate.Handle(annotation, state, Admitted(annotation, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationAnnotated>();
        state.Apply(JsonSerializer.Deserialize<MailboxAssociationAnnotated>(JsonSerializer.Serialize(note))!);
        state.LastAssociationDecisionSourceVersion.ShouldBe(3);
        state.LastAppliedSourceVersion.ShouldBe(4);
        var next = CorrectionCommand(3, evidenceFingerprint: "hash-project") with
        {
            PriorProjectId = "project-002", TargetProjectId = "project-001",
        };
        GovernedOperationAggregate.Handle(next, state, envelope).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(next with { SourceVersion = 4 }, state, envelope).IsSuccess.ShouldBeTrue();

        var start = new StartMailboxAssociationCorrectionPropagation(AssociationId, IntakeId, "correction-3", "workflow-3",
            correction.PriorProjectId, correction.CorrectedProjectId, CorrectionPropagationStoreKeys.RequiredM0,
            correction.SourceVersion, _now, _now.AddMinutes(10), "operations", "monitor", Schema);
        var worker = DecisionEnvelope(nameof(StartMailboxAssociationCorrectionPropagation));
        GovernedOperationAggregate.Handle(start with { SourceVersion = 2 }, state, worker).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(start with { SourceVersion = 4 }, state, worker).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(start with { CorrectedProjectId = "project-003" }, state, worker).IsRejection.ShouldBeTrue();
        state.Apply(GovernedOperationAggregate.Handle(start, state, worker)
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationStarted>());
        state.CorrectionPropagationSourceVersion.ShouldBe(3);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
    }

    [Fact]
    public static void ExpiredOrUnboundEvidenceCannotOccupyAReviewRound()
    {
        var state = StateWithNeedsReviewCandidates();
        var command = new AssociateEmailToProject(AssociationId, IntakeId, "project-001", AssociationDecisionKind.Associate,
            null, "hash-project", 1, Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };
        var proof = Admitted(command, state);
        proof.Extensions!["decidedAt"] = _now.AddMinutes(2).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        GovernedOperationAggregate.Handle(command, state, proof).IsSuccess.ShouldBeFalse();
        GovernedOperationAggregate.Handle(command, state, DecisionEnvelope(nameof(AssociateEmailToProject))).IsSuccess.ShouldBeFalse();
        state.DecisionHistory.ShouldBeEmpty();
        state.CurrentAssociationProjectId.ShouldBeNull();
    }

    [Fact]
    public static void AssociationDecisionRejectsInvalidDispositionFieldsAndOverflow()
    {
        bool Valid(IChatBotCommand command) => AssociationDecisionInput.From(command).Valid(_now);
        var reject = new RejectEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Reject,
            null, "hash-project", 1, Schema) { ExpectedRevision = 1, DecisionSlotId = Slot, Reason = new string('a', 200) };
        Valid(reject).ShouldBeTrue();
        Valid(reject with { Reason = new string('a', 201) }).ShouldBeFalse();
        Valid(reject with { Reason = null }).ShouldBeFalse();
        Valid(reject with { DecisionKind = AssociationDecisionKind.Associate }).ShouldBeFalse();
        Valid(reject with { ExpectedRevision = null }).ShouldBeFalse();
        Valid(reject with { IntakeId = AssociationId }).ShouldBeFalse();
        Valid(reject with { ExpectedRevision = long.MaxValue - 1, SourceVersion = long.MaxValue - 1, DecisionNote = "note" }).ShouldBeFalse();
        var defer = new DeferEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Defer, null,
            "hash-project", 1, Schema) { ExpectedRevision = 1, DecisionSlotId = Slot, Reason = "waiting",
                OwnerId = "reviewer", RevisitAt = _now.AddDays(1) };
        Valid(defer with { OwnerId = "*" }).ShouldBeFalse();
        Valid(defer with { RevisitAt = _now }).ShouldBeFalse();
        Valid(defer with { RevisitAt = _now.AddDays(1).ToOffset(TimeSpan.FromHours(1)) }).ShouldBeFalse();
        Valid(new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, Slot.ToLowerInvariant(), "note", Second, 2, Schema)).ShouldBeFalse();
        Valid(new SkipEmailAssociation(AssociationId, IntakeId, "capture", 2, Schema, Initial, 0, "other", "proof")).ShouldBeFalse();
        AssociationDecisionInput.Permitted("unknown", "human", "ui").ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => GovernedOperationAggregate.Handle((RejectEmailProjectAssociation)null!, null, Envelope()));
        var state = StateWithNeedsReviewCandidates();
        var admitted = Admitted(reject, state);
        GovernedOperationAggregate.Handle(reject, state, admitted with { MessageId = Slot.ToLowerInvariant() }).IsRejection.ShouldBeTrue();
        GovernedOperationAggregate.Handle(reject, state, admitted with { CorrelationId = CorrelationId.ToLowerInvariant() }).IsRejection.ShouldBeTrue();
    }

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
            null,
            "hash-project",
            1,
            Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };
        MailboxEmailAssociationConfirmed confirmed = GovernedOperationAggregate
            .Handle(decision, state, Admitted(decision, state))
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
