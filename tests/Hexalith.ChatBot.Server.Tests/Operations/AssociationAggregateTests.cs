using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Projections;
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
        GovernedOperationAggregate.Handle(correction, replay, Admitted(correction, replay))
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
    public static void HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay()
    {
        GovernedOperationState state = StateWithNeedsReviewCandidates();
        const string submitted = "  Line one reviewed  \r\n\tLine   two\tverified  ";
        const string expectedCanonical = "Line one reviewed\nLine two verified";
        AssociateEmailToProject command = new(
            AssociationId,
            IntakeId,
            "project-001",
            AssociationDecisionKind.Associate,
            submitted,
            "hash-project",
            1,
            Schema) { DecisionSlotId = Slot, ExpectedRevision = 1 };

        DomainResult result = GovernedOperationAggregate.Handle(command, state, Admitted(command, state));

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationConfirmed confirmed = result.Events.OfType<MailboxEmailAssociationConfirmed>().ShouldHaveSingleItem();
        MailboxAssociationAnnotated annotated = result.Events.OfType<MailboxAssociationAnnotated>().ShouldHaveSingleItem();
        annotated.Rationale.ShouldBe(expectedCanonical);

        MailboxAssociationAnnotated rehydrated = JsonSerializer.Deserialize<MailboxAssociationAnnotated>(
            JsonSerializer.Serialize(annotated, JsonSerializerOptions.Web),
            JsonSerializerOptions.Web).ShouldNotBeNull();
        rehydrated.Rationale.ShouldBe(expectedCanonical);

        GovernedOperationState replayed = StateWithNeedsReviewCandidates();
        replayed.Apply(confirmed);
        replayed.Apply(rehydrated);
        replayed.AssociationLifecycleState.ShouldBe(LifecycleState.Associated);
        replayed.LastAssociationDecisionSourceVersion.ShouldBe(confirmed.SourceVersion);
        replayed.DecisionHistory.ShouldContainKey(rehydrated.EnvelopeId);
    }

    [Fact]
    public static async Task HandleAssociationCorrectionShouldSupersedePriorDecisionWithoutMutatingHistory()
    {
        List<IEventPayload> history = [];
        GovernedOperationState state = StateWithAssociatedDecision(history);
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
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 2),
            ExpectedRevision = 2,
        };

        DomainResult result = GovernedOperationAggregate.Handle(command, state, Admitted(command, state));

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationCorrected corrected = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        corrected.TenantId.ShouldBe(Tenant);
        corrected.ActorId.ShouldBe("actor-alpha");
        corrected.ActorType.ShouldBe("human");
        corrected.SurfaceOrigin.ShouldBe("ui");
        corrected.CorrectionKind.ShouldBe(AssociationCorrectionKind.ProjectReassignment);
        corrected.PriorProjectId.ShouldBe("project-001");
        corrected.CorrectedProjectId.ShouldBe("project-002");
        var target = state.AssociationDecisionSource!.Candidates.Single(candidate => candidate.ProjectId == corrected.CorrectedProjectId);
        corrected.CandidateProjectIds.ShouldBe([command.PriorProjectId, command.TargetProjectId]);
        corrected.ConfidenceInputs.ShouldBe(target.ConfidenceInputs);
        corrected.EvidenceRefs.ShouldContain(target.EvidenceRefs.Single());
        corrected.ConfidenceScore.ShouldBe(target.ConfidenceScore);
        corrected.ReasonCodes.ShouldBe(target.ReasonCodes);
        corrected.PredecessorAssociationId.ShouldBe(AssociationId);
        corrected.SupersedesAssociationId.ShouldBe(AssociationId);
        corrected.CorrectionRationale.ShouldBe("Wrong project selected from safe metadata.");
        corrected.RedactionState.ShouldBe("metadata_only");
        corrected.SourceVersion.ShouldBe(3);

        string serialized = System.Text.Json.JsonSerializer.Serialize(corrected);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
        serialized.ShouldNotContain("raw-body", Case.Insensitive);
        corrected.Candidates.ShouldNotBeNull().Single().ShouldBe(target with { Rank = 1 });

        history.Add(corrected);
        ProjectionEventDto[] stream = [.. history.Select((item, index) => new ProjectionEventDto(
            item.GetType().FullName!, JsonSerializer.SerializeToUtf8Bytes(item, item.GetType(), JsonSerializerOptions.Web),
            "json", index + 1, _now, CorrelationId, $"event-{index + 1}"))];
        var token = TestContext.Current.CancellationToken;
        var source = new MailboxAssociationProjectionTestSource([]);
        source.SetAssociationEvent(AssociationId, stream[0], stream[1], stream[2]);
        var scope = await new MailboxAssociationSourceReader(source).ReadRoutingScopeAsync(Tenant, AssociationId, token);
        scope.ShouldNotBeNull().ProjectIds.ShouldBe(["project-001", "project-002"], ignoreOrder: true);

        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var handler = new ChatBotDomainProjectionHandler(null!, null!, new(store, new TrustedAuthorityClock()),
            null!, null!, null!, null!, null!, new ReviewQueueStore(bytes));
        _ = handler.Project(new(Tenant, "chatbot", AssociationId, stream));
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(3);
        view.ProjectId.ShouldBe(target.ProjectId);
        view.ConfidenceScore.ShouldBe(target.ConfidenceScore);
        view.ReasonCodes.ShouldBe(target.ReasonCodes);
        view.ThresholdBand.ShouldBe(corrected.ThresholdBand);
        var projected = view.Candidates.Single();
        projected.ProjectId.ShouldBe(target.ProjectId);
        projected.ConfidenceInputs.ShouldBe(target.ConfidenceInputs);
        projected.EvidenceRefs.ShouldBe(corrected.EvidenceRefs);
        view.CorrectionActorId.ShouldBe(corrected.ActorId);
        view.CorrectionActorType.ShouldBe(corrected.ActorType);

        // Recover an interrupted Project write only for an exact retry of the serialized correction.
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var retry = new ChatBotDomainProjectionHandler(null!, null!, new(store, new TrustedAuthorityClock(), projects),
            null!, null!, null!, null!, null!, new ReviewQueueStore(bytes));
        foreach (var other in new[] { corrected with { ActorId = "other" }, corrected with { ActorType = "service" } })
        {
            var mismatch = new ProjectionEventDto(other.GetType().FullName!, JsonSerializer.SerializeToUtf8Bytes(other, JsonSerializerOptions.Web),
                "json", 3, _now, CorrelationId, "event-3");
            _ = retry.Project(new(Tenant, "chatbot", AssociationId, [mismatch]));
            foreach (string project in corrected.CandidateProjectIds)
            {
                (await projects.ReadPageAsync(Tenant, project, null, 10, token)).Items.ShouldBeEmpty();
            }
        }
        _ = retry.Project(new(Tenant, "chatbot", AssociationId, [stream[2]]));
        _ = retry.Project(new(Tenant, "chatbot", AssociationId, [stream[2]]));
        foreach (string project in corrected.CandidateProjectIds)
        {
            var page = await projects.ReadPageAsync(Tenant, project, null, 10, token);
            var items = page.Items;
            items.Count.ShouldBe(2);
            var reference = target.EvidenceRefs.Single().EvidenceReference;
            bool prior = project == corrected.PriorProjectId;
            foreach (var item in items)
            {
                item.ConfidenceScore.ShouldBe(prior ? 0 : target.ConfidenceScore);
                item.ThresholdBand.ShouldBe(prior ? AssociationThresholdBand.FailClosed : corrected.ThresholdBand);
                item.ProjectDisplayName.ShouldBe(prior ? null : target.DisplayName);
                if (prior)
                {
                    item.CorrectedProjectId.ShouldBeNull();
                    JsonSerializer.Serialize(item).ShouldNotContain(target.ProjectId);
                    JsonSerializer.Serialize(item).ShouldNotContain(reference);
                }
            }
            // The email and decision can both be off-page. Child rows own independent revisions.
            var historical = items.Select(item => item with
            {
                ConfidenceScore = target.ConfidenceScore, ThresholdBand = corrected.ThresholdBand,
                EvidenceReferenceSummary = [reference], ProjectDisplayName = target.DisplayName,
            }).ToArray();
            var email = historical.Single(item => item.Kind == ProjectConversationItemKind.EmailDerived);
            var participant = email with { ItemId = "participant", Kind = ProjectConversationItemKind.Participant, SourceVersion = 11 };
            var attachment = email with { ItemId = "attachment", Kind = ProjectConversationItemKind.Attachment, SourceVersion = 12 };
            var unrelated = participant with { ItemId = "other", AssociationId = "other-association", PriorProjectId = null, CorrectedProjectId = null };
            ProjectConversationItemView[] all = [.. historical, participant, attachment, unrelated];
            foreach (var visible in all)
            {
                var response = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(project, Tenant,
                    page with { Items = [visible], AuthoritativeItems = all }, null, CorrelationId, null);
                var row = response.Items.Single();
                bool hidden = prior && visible != unrelated;
                row.ConfidenceScore.ShouldBe(hidden ? 0 : target.ConfidenceScore);
                row.ThresholdBand.ShouldBe(hidden ? AssociationThresholdBand.FailClosed : corrected.ThresholdBand);
                row.Classification.ShouldNotBeNull().ConfidenceScore.ShouldBe(row.ConfidenceScore);
                if (hidden)
                {
                    JsonSerializer.Serialize(response).ShouldNotContain(reference);
                    JsonSerializer.Serialize(response).ShouldNotContain(target.DisplayName.ShouldNotBeNull());
                    JsonSerializer.Serialize(response).ShouldNotContain(target.ProjectId);
                }
            }
            if (!prior)
            {
                items.Single(item => item.Kind == ProjectConversationItemKind.SystemDecision)
                    .EvidenceReferenceSummary.ShouldBe(corrected.EvidenceRefs.Select(item => item.EvidenceReference).Order(StringComparer.Ordinal).ToArray());
            }
            var entry = items.Single(item => item.ItemId == ProjectConversationItemView.DecisionItemIdFor(AssociationId, 3))
                .BuildReviewHistory().Single();
            entry.ActionCode.ShouldBe("association-correction");
            entry.ActorLabel.ShouldBe(corrected.ActorId);
            entry.ActorKind.ShouldBe(corrected.ActorType);
            entry.ReviewedAtUtc.ShouldBe(corrected.CorrectedAt);
        }
    }

    [Fact]
    public static void ReplayedCorrectionAllowsAnotherUnscoredDestinationWithoutRestoringAlternatives()
    {
        List<IEventPayload> history = [];
        var initial = StateWithAssociatedDecision(history);
        var move = CorrectionCommand(evidenceFingerprint: "hash-project") with { TargetProjectId = "project-003" };
        var firstEnvelope = Admitted(move, initial, delivery: "01ARZ3NDEKTSV4RRFFQ69G5FAA");
        var first = GovernedOperationAggregate.Handle(move, initial, firstEnvelope).Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        var replay = new GovernedOperationState();
        replay.Apply((MailboxAssociationCandidatesGenerated)history[0]);
        replay.Apply((MailboxEmailAssociationConfirmed)history[1]);
        var snapshot = replay.AssociationDecisionSource;
        replay.Apply(JsonSerializer.Deserialize<MailboxEmailAssociationCorrected>(JsonSerializer.Serialize(first))!);
        replay.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
        var next = move with
        {
            PriorProjectId = first.CorrectedProjectId,
            TargetProjectId = "project-004",
            SourceVersion = first.SourceVersion,
            ExpectedRevision = first.SourceVersion,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, first.SourceVersion),
            CandidateEvidenceFingerprint = first.EvidenceRefs.Single().EvidenceFingerprint,
        };
        // A second correction is rejected while propagation is still in Correcting.
        GovernedOperationAggregate.Handle(next, replay, Admitted(next, replay, delivery: "01ARZ3NDEKTSV4RRFFQ69G5FAB")).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>().ReasonCode.ShouldBe("invalid_association_lifecycle_transition");

        // Once propagation completes to Corrected, another correction is permitted with fresh revision and fingerprint.
        string correctionId = first.CorrectionId ?? DaprCorrectionPropagationCoordinator.CorrectionIdFor(AssociationId, first.SourceVersion);
        string workflowId = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(Tenant, AssociationId, correctionId, first.SourceVersion);
        var start = new StartMailboxAssociationCorrectionPropagation(AssociationId, IntakeId, correctionId, workflowId,
            first.PriorProjectId, first.CorrectedProjectId, CorrectionPropagationStoreKeys.RequiredM0,
            first.SourceVersion, _now, _now.AddMinutes(10), "operations", "monitor", Schema);
        replay.Apply(GovernedOperationAggregate.Handle(start, replay, DecisionEnvelope(nameof(StartMailboxAssociationCorrectionPropagation)))
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationStarted>());
        foreach (string key in start.RequiredStoreKeys)
        {
            var ack = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(AssociationId, correctionId, workflowId, key,
                first.SourceVersion, start.PriorProjectId, start.CorrectedProjectId, _now, _now.AddSeconds(1),
                "success", null, "metadata_only", "collaboration_input", Schema);
            replay.Apply(GovernedOperationAggregate.Handle(ack, replay, DecisionEnvelope(nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated)))
                .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionStoreInvalidated>());
        }
        var complete = new CompleteMailboxAssociationCorrectionPropagation(AssociationId, correctionId, workflowId, first.SourceVersion,
            _now.AddSeconds(2), CorrectionPropagationStatuses.Complete, Schema);
        replay.Apply(GovernedOperationAggregate.Handle(complete, replay, DecisionEnvelope(nameof(CompleteMailboxAssociationCorrectionPropagation)))
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationCompleted>());
        replay.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);

        next = next with
        {
            SourceVersion = replay.LastAppliedSourceVersion,
            ExpectedRevision = replay.LastAppliedSourceVersion,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, replay.LastAppliedSourceVersion),
        };
        var nextEnvelope = Admitted(next, replay, delivery: "01ARZ3NDEKTSV4RRFFQ69G5FBF");
        // Reusing an already-occupied decision slot/envelope rejects before committing.
        GovernedOperationAggregate.Handle(next, replay, Admitted(next, replay, delivery: firstEnvelope.MessageId)).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>().ReasonCode.ShouldBe("association_already_corrected");
        foreach (var stale in new[]
        {
            next with { CandidateEvidenceFingerprint = "hash-project-002" },
            next with { SourceVersion = 2, ExpectedRevision = 2, DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 2) },
        })
        {
            GovernedOperationAggregate.Handle(stale, replay, nextEnvelope).Events.Single()
                .ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
        }
        var second = GovernedOperationAggregate.Handle(next, replay, nextEnvelope).Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        second.CandidateProjectIds.ShouldBe(["project-003", "project-004"]);
        second.EvidenceRefs.Single().ShouldBe(first.EvidenceRefs.Single());
        second.Candidates.ShouldNotBeNull().ShouldBeEmpty();
        second.ConfidenceInputs.ShouldBeEmpty();
        JsonSerializer.Serialize(second).ShouldNotContain("project-002");
        replay.Apply(JsonSerializer.Deserialize<MailboxEmailAssociationCorrected>(JsonSerializer.Serialize(second))!);
        replay.AssociationDecisionSource.ShouldBeSameAs(snapshot);
        replay.LastDecision.ShouldBe(second.DecisionAudit);
        replay.DecisionHistory.ShouldContainKey(initial.LastDecision!.EnvelopeId);
        replay.DecisionHistory.ShouldContainKey(first.DecisionAudit!.EnvelopeId);
        replay.DecisionHistory.ShouldContainKey(second.DecisionAudit!.EnvelopeId);
        replay.CurrentAssociationProjectId.ShouldBe("project-004");
        replay.LastAppliedSourceVersion.ShouldBe(next.SourceVersion + 1);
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

        // Mismatched PredecessorAssociationId and missing DecisionAudit must both fail closed.
        AssociationDecisionInput.From(CorrectionCommand() with { PredecessorAssociationId = IntakeId }).ValidContract().ShouldBeFalse();
        CorrectEmailProjectAssociation mismatchedPredecessor = CorrectionCommand() with
        {
            PredecessorAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FBZ",
        };
        GovernedOperationAggregate.Handle(mismatchedPredecessor, associated, Admitted(mismatchedPredecessor, associated))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_association_correction_payload");

        GovernedOperationAggregate.Handle(CorrectionCommand(), associated, DecisionEnvelope(nameof(CorrectEmailProjectAssociation)))
            .Events[0].ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("stale_evidence");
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
        AssociationDecisionSourceSnapshot? received = null, string? delivery = null, string correlation = CorrelationId)
    {
        var input = AssociationDecisionInput.From(command);
        var source = received ?? state.AssociationDecisionSource!;
        DateTimeOffset now = checkedAt ?? _now;
        delivery ??= ChatBotCommandId.New().Value;
        var proof = AssociationDecisionAudit.Create(input, source, delivery, actor,
            worker ? "service" : "human", worker ? "worker" : "ui", correlation, new string('a', 64), new string('b', 64), now, now.AddMinutes(2));
        return Envelope() with
        {
            UserId = actor,
            CommandType = command.GetType().Name,
            MessageId = delivery,
            CorrelationId = correlation,
            Payload = JsonSerializer.SerializeToUtf8Bytes(proof.Bind(input, source)),
            Extensions = new() { ["surfaceOrigin"] = worker ? "worker" : "ui", ["actorType"] = worker ? "service" : "human",
                ["decidedAt"] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>Emit the two canonical events consumed by the authorized routing status fixture.</summary>
    internal static (MailboxAssociationCandidatesGenerated Review, MailboxEmailAssociationDeferred Deferred) DeferredHistory(
        string owner, DateTimeOffset revisitAt)
    {
        var review = Score(Command(AssociationScoringOutcome.CandidatesGenerated, AssociationThresholdBand.Ambiguous, 0.75))
            .Events.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var state = new GovernedOperationState();
        state.Apply(review);
        var command = new DeferEmailProjectAssociation(AssociationId, IntakeId, AssociationDecisionKind.Defer, null,
            "hash-project", 1, Schema) { ExpectedRevision = 1, DecisionSlotId = Slot, Reason = "waiting",
                OwnerId = owner, RevisitAt = revisitAt };
        return (review, GovernedOperationAggregate.Handle(command, state, Admitted(command, state))
            .Events.Single().ShouldBeOfType<MailboxEmailAssociationDeferred>());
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
        state.DecisionHistory[deferred.DecisionAudit!.EnvelopeId].OwnerId.ShouldBe("reviewer");
        state.DecisionHistory[state.LastDecision!.EnvelopeId].Reason.ShouldBe("no-match");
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
        var original = state.LastDecision.ShouldNotBeNull();
        original.DecisionSlotId.ShouldBe(Slot);
        original.EnvelopeId.ShouldNotBe(Slot);
        var annotation = new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, original.EnvelopeId, "note-123", Second, 2, Schema);
        foreach (string invalidTarget in new[] { Slot, ChatBotCommandId.New().Value })
        {
            var missing = annotation with { EnvelopeId = invalidTarget };
            GovernedOperationAggregate.Handle(missing, state, Admitted(missing, state))
                .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
        }

        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAE";
        DateTimeOffset later = _now.AddHours(1);
        var delivery = Admitted(annotation, state, later, "reviewer-beta", correlation: correlation);
        var note = GovernedOperationAggregate.Handle(annotation, state, delivery)
            .Events.Single().ShouldBeOfType<MailboxAssociationAnnotated>();
        state.Apply(JsonSerializer.Deserialize<MailboxAssociationAnnotated>(JsonSerializer.Serialize(note))!);
        var recorded = state.Annotations.Single();
        recorded.EnvelopeId.ShouldBe(original.EnvelopeId);
        recorded.NoteReference.ShouldBe("note-123");
        recorded.ActorId.ShouldBe("reviewer-beta");
        recorded.AnnotatedAt.ShouldBe(later);
        recorded.CorrelationId.ShouldBe(correlation);
        recorded.RetentionClass.ShouldBe("collaboration_input");
        recorded.RedactionState.ShouldBe("metadata_only");
        recorded.DecisionAudit.EnvelopeId.ShouldBe(delivery.MessageId);
        recorded.DecisionAudit.DecisionSlotId.ShouldBe(Second);
        recorded.DecisionAudit.ActorId.ShouldBe(recorded.ActorId);
        recorded.DecisionAudit.CorrelationId.ShouldBe(correlation);
        state.DecisionHistory.Single().Value.ShouldBe(original);
        state.LastDecision.ShouldBe(original);
        original.ActorId.ShouldBe("actor-alpha");
        original.CheckedAt.ShouldBe(_now);
        original.CorrelationId.ShouldBe(CorrelationId);

        var next = annotation with { ExpectedRevision = 3, DecisionSlotId = Third };
        var chained = next with { EnvelopeId = delivery.MessageId };
        GovernedOperationAggregate.Handle(chained, state, Admitted(chained, state, later))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");
        GovernedOperationAggregate.Handle(next, state, Admitted(next, state, later, delivery: delivery.MessageId))
            .Events.Single().ShouldBeOfType<MailboxAssociationDecisionInvalidRejection>().ReasonCode.ShouldBe("association_already_decided");
        GovernedOperationAggregate.Handle(next, state, Admitted(next, state, later)).IsSuccess.ShouldBeTrue();
        state.CurrentAssociationProjectId.ShouldBe("project-001");
        state.LastAppliedSourceVersion.ShouldBe(3);
        GovernedOperationAggregate.Handle(CorrectionCommand(), state, DecisionEnvelope(nameof(CorrectEmailProjectAssociation))).IsRejection.ShouldBeTrue();
        var afterNote = CorrectionCommand(sourceVersion: 3);
        GovernedOperationAggregate.Handle(afterNote, state, Admitted(afterNote, state, later)).IsSuccess.ShouldBeTrue();
    }

    /// <summary>Emits a correction through the requested propagation transition, followed by a separate note.</summary>
    internal static ProjectionEventDto[] CorrectionWithProgressAndNote(string transition)
    {
        List<IEventPayload> history = [];
        var state = StateWithAssociatedDecision(history);
        var correctionCommand = CorrectionCommand();
        var correction = GovernedOperationAggregate.Handle(correctionCommand, state, Admitted(correctionCommand, state))
            .Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        state.Apply(correction);
        history.Add(correction);
        var id = DaprCorrectionPropagationCoordinator.CorrectionIdFor(AssociationId, correction.SourceVersion);
        var workflow = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(Tenant, AssociationId, id, correction.SourceVersion);
        var start = new StartMailboxAssociationCorrectionPropagation(AssociationId, IntakeId, id, workflow,
            correction.PriorProjectId, correction.CorrectedProjectId, CorrectionPropagationStoreKeys.RequiredM0,
            correction.SourceVersion, _now, _now.AddMinutes(10), "operations", "monitor", Schema);
        var started = GovernedOperationAggregate.Handle(start, state, DecisionEnvelope(nameof(StartMailboxAssociationCorrectionPropagation)))
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationStarted>();
        state.Apply(started);
        history.Add(started);
        if (transition != "start")
        {
            foreach (string key in start.RequiredStoreKeys)
            {
                bool failed = transition == "failure";
                var ack = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(AssociationId, id, workflow, key,
                    correction.SourceVersion, start.PriorProjectId, start.CorrectedProjectId, _now, _now.AddSeconds(1),
                    failed ? "failed" : "success", failed ? "retry" : null, "metadata_only", "collaboration_input", Schema);
                var result = GovernedOperationAggregate.Handle(ack, state, DecisionEnvelope(nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated)))
                    .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionStoreInvalidated>();
                state.Apply(result);
                history.Add(result);
                if (transition != "completion") { break; }
            }
        }
        if (transition == "completion")
        {
            var complete = new CompleteMailboxAssociationCorrectionPropagation(AssociationId, id, workflow, correction.SourceVersion,
                _now.AddSeconds(2), CorrectionPropagationStatuses.Complete, Schema);
            var completed = GovernedOperationAggregate.Handle(complete, state, DecisionEnvelope(nameof(CompleteMailboxAssociationCorrectionPropagation)))
                .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationCompleted>();
            state.Apply(completed);
            history.Add(completed);
        }
        if (transition == "delay")
        {
            var delay = new DelayMailboxAssociationCorrectionPropagation(AssociationId, id, workflow, correction.SourceVersion,
                _now.AddMinutes(11), "operations", "escalate", "timeout", Schema);
            var delayed = GovernedOperationAggregate.Handle(delay, state, DecisionEnvelope(nameof(DelayMailboxAssociationCorrectionPropagation)))
                .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationDelayed>();
            state.Apply(delayed);
            history.Add(delayed);
        }
        var annotation = new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, state.LastDecision!.EnvelopeId, "note-123",
            AssociationDecisionSlot.ForRound(AssociationId, history.Count), history.Count, Schema);
        history.Add(GovernedOperationAggregate.Handle(annotation, state, Admitted(annotation, state))
            .Events.Single().ShouldBeOfType<MailboxAssociationAnnotated>());
        return [.. history.Select((item, index) => new ProjectionEventDto(item.GetType().FullName!,
            JsonSerializer.SerializeToUtf8Bytes(item, item.GetType(), JsonSerializerOptions.Web),
            "json", index + 1, _now, CorrelationId, $"event-{index + 1}"))];
    }

    [Fact]
    public static void NoteAdvancesHumanCorrectionCursorWithoutChangingScheduledPropagationGeneration()
    {
        var state = StateWithAssociatedDecision();
        var initialCorrection = CorrectionCommand();
        var envelope = Admitted(initialCorrection, state, delivery: "01ARZ3NDEKTSV4RRFFQ69G5FAA");
        var correction = GovernedOperationAggregate.Handle(initialCorrection, state, envelope)
            .Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        state.Apply(correction);
        var annotation = new AddWorkflowResolutionAnnotation(AssociationId, IntakeId, state.LastDecision!.EnvelopeId, "note-123", Third, 3, Schema);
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
        // While propagation is still in Correcting, even a fresh-version follow-up correction is blocked until Corrected.
        GovernedOperationAggregate.Handle(next with
        {
            SourceVersion = 4,
            ExpectedRevision = 4,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 4),
        }, state, envelope).IsRejection.ShouldBeTrue();

        string id = correction.CorrectionId.ShouldNotBeNull();
        string workflow = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(Tenant, AssociationId, id, correction.SourceVersion);
        var start = new StartMailboxAssociationCorrectionPropagation(AssociationId, IntakeId, id, workflow,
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

        foreach (string key in start.RequiredStoreKeys)
        {
            var ack = new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(AssociationId, id, workflow, key,
                correction.SourceVersion, start.PriorProjectId, start.CorrectedProjectId, _now, _now.AddSeconds(1),
                "success", null, "metadata_only", "collaboration_input", Schema);
            state.Apply(GovernedOperationAggregate.Handle(ack, state, DecisionEnvelope(nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated)))
                .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionStoreInvalidated>());
        }
        var complete = new CompleteMailboxAssociationCorrectionPropagation(AssociationId, id, workflow, correction.SourceVersion,
            _now.AddSeconds(2), CorrectionPropagationStatuses.Complete, Schema);
        state.Apply(GovernedOperationAggregate.Handle(complete, state, DecisionEnvelope(nameof(CompleteMailboxAssociationCorrectionPropagation)))
            .Events.Single().ShouldBeOfType<MailboxAssociationCorrectionPropagationCompleted>());
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);

        // Once Corrected, a stale revision is still rejected while the current revision succeeds with a fresh envelope.
        var followUp = next with
        {
            SourceVersion = state.LastAppliedSourceVersion,
            ExpectedRevision = state.LastAppliedSourceVersion,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, state.LastAppliedSourceVersion),
            CandidateEvidenceFingerprint = correction.EvidenceRefs.First().EvidenceFingerprint,
        };
        var followUpEnvelope = Admitted(followUp, state, delivery: "01ARZ3NDEKTSV4RRFFQ69G5FBF");
        GovernedOperationAggregate.Handle(next, state, followUpEnvelope).IsRejection.ShouldBeTrue();
        var repeated = GovernedOperationAggregate.Handle(followUp, state, followUpEnvelope);
        repeated.IsSuccess.ShouldBeTrue();
        state.Apply(repeated.Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>());
        state.CorrectionPropagationStores.ShouldBeEmpty();
        state.CorrectionPropagationRequiredStores.ShouldBeEmpty();
        state.CorrectionPropagationWorkflowInstanceId.ShouldBeNull();
        state.CorrectionPropagationStartedAtUtc.ShouldBeNull();
        state.CorrectionPropagationCompletedAtUtc.ShouldBeNull();
        GovernedOperationAggregate.Handle(complete with
        {
            CorrectionId = state.CorrectionPropagationCorrectionId!,
            SourceVersion = state.CorrectionPropagationSourceVersion!.Value,
        }, state, worker).IsRejection.ShouldBeTrue();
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
        GovernedOperationAggregate.Handle(reject, state, admitted with { MessageId = admitted.MessageId.ToLowerInvariant() }).IsRejection.ShouldBeTrue();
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

    private static GovernedOperationState StateWithNeedsReviewCandidates(bool includeCorrectionCandidate = false, List<IEventPayload>? history = null)
    {
        DomainResult routed = Score(Command(AssociationScoringOutcome.CandidatesGenerated, AssociationThresholdBand.Ambiguous, 0.75, includeCorrectionCandidate));
        GovernedOperationState state = new();
        var generated = routed.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        state.Apply(generated);
        history?.Add(generated);
        return state;
    }

    private static GovernedOperationState StateWithAssociatedDecision(List<IEventPayload>? history = null)
    {
        GovernedOperationState state = StateWithNeedsReviewCandidates(includeCorrectionCandidate: true, history);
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
        history?.Add(confirmed);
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
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, sourceVersion),
            ExpectedRevision = sourceVersion,
        };
}
