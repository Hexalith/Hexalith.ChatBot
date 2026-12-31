using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;

using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Queries;

/// <summary>
/// Story 3.4 server tests covering automatic deterministic explanation facts (AC1, AC3), dynamic evidence
/// freshness expiry (AC2), human-confirmed/corrected lineage and continued AI-context block (AC4), and
/// pre-response project-scoped redaction and existence neutrality (AC5).
/// </summary>
public sealed class Story34WhyThisProjectExplanationTests
{
    private const string Tenant = "tenant-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ProjectAlpha = "project-alpha";
    private const string ProjectBeta = "project-beta";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AutomaticAssociationShouldExposeDeterministicEvidenceActiveTHighVersionsAndSuppressUnparticipatedLearnedSignals()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        AssociationEvidenceReference evidence = new(
            "explicit:project-alpha",
            new string('a', 64),
            "explicit-project-identifier",
            "explicit-project-identifier",
            "PRJ-ALPHA",
            "available",
            "metadata_only",
            "fresh",
            0.94)
        {
            ObservedAtUtc = BaseTimeUtc,
            ExpiresAtUtc = BaseTimeUtc.AddMinutes(30),
            RetentionClass = "collaboration_input",
        };
        AssociationConfidenceInput confidenceInput = new(
            AssociationSignalClass.ExplicitProjectIdentifier,
            AssociationReasonCode.ExplicitProjectIdentifierMatched,
            0.94,
            evidence.EvidenceReference,
            evidence.EvidenceFingerprint);
        AssociationRoutingAudit routingAudit = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FA1",
            "01ARZ3NDEKTSV4RRFFQ69G5FA2",
            Tenant,
            "worker-auto",
            "service",
            "worker",
            CorrelationId,
            0,
            1,
            new string('b', 64),
            new string('c', 64),
            [AssociationSignalClass.ExplicitProjectIdentifier],
            new string('d', 64),
            "automatic-association",
            false);

        MailboxEmailAssociatedToProject autoEvent = new(
            AssociationId,
            IntakeId,
            Tenant,
            ProjectAlpha,
            "Project Alpha",
            "mailbox-001",
            "conv-001",
            "thread-001",
            [evidence],
            [confidenceInput],
            0.94,
            AssociationThresholdBand.Auto,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            "association-thresholds.custom.v2",
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            "metadata_only",
            "collaboration_input",
            1,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId,
            "worker-auto",
            "service",
            "associate",
            "worker",
            BaseTimeUtc,
            RoutingReason: "automatic-association",
            RoutingAudit: routingAudit)
        {
            ActiveHighThreshold = 0.88,
            LearnedSignalEvaluations =
            [
                new AssociationLearnedSignalProvenance(
                    CorrectionLearnedSignalRecord.CurrentDatasetVersion,
                    "corr-001",
                    AssociationId,
                    "association-thresholds.custom.v2",
                    "auth-ref-1",
                    "thread-correction",
                    "feat-1",
                    "bounded-m1",
                    0.10,
                    0.0,
                    "eval-run-1",
                    "metadata_only",
                    AssociationReasonCode.CorrectionLearnedSignalDisabled,
                    BaseTimeUtc.AddHours(-1),
                    BaseTimeUtc.AddDays(1))
                {
                    TargetProjectId = ProjectAlpha,
                },
            ],
        };

        InMemoryAssociationProjectionStore store = new();
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(5) };
        AssociationProjectionHandler projectionHandler = new(store, clock);
        ProjectionEventDto delivery = Delivery(1, typeof(MailboxEmailAssociatedToProject).FullName!, autoEvent);
        PublishedAssociationEvent published = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(
                new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery]),
                delivery)
            .ShouldNotBeNull();
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull();
        (await projectionHandler.HandleAsync(notification, runSideEffects: false, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        MailboxAssociationProjectionTestSource source = new([]);
        source.SetAssociationEvent(AssociationId, delivery);
        SyntheticOwnerAuthorityProvider owner = new(clock);
        AssociationRoutingStatusQueryHandler queryHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);

        QueryResult result = await queryHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                queryHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectAlpha)),
                CorrelationId,
                "actor-alpha"),
            token);

        result.Success.ShouldBeTrue();
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        status.ActiveHighThreshold.ShouldBe(0.88);
        status.RequiredEvidenceClasses.ShouldBe([AssociationSignalClass.ExplicitProjectIdentifier]);
        status.EvidenceConflictFree.ShouldBe(true);
        status.ExplanationAiInferenceUsed.ShouldBe(false);
        status.CorrectionInfluenceParticipated.ShouldBe(false);
        status.LearnedSignalEvaluations.ShouldBeNull();
        status.ThresholdPolicyVersion.ShouldBe("association-thresholds.custom.v2");
        status.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        status.CandidateVisibilityRule.ShouldBe("current-project-only");
        status.EvidenceRefs.ShouldHaveSingleItem().FreshnessState.ShouldBe("fresh");
        status.DisabledActionReasonCodes.ShouldNotContain("evidence-expired");
    }

    [Fact]
    public async Task ExpiredEvidenceReferenceShouldTransitionToExpiredAndDisableDependentDecisions()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        AssociationEvidenceReference evidence = new(
            "explicit:project-alpha",
            new string('a', 64),
            "explicit-project-identifier",
            "explicit-project-identifier",
            "PRJ-ALPHA",
            "available",
            "metadata_only",
            "fresh",
            0.94)
        {
            ObservedAtUtc = BaseTimeUtc,
            ExpiresAtUtc = BaseTimeUtc.AddMinutes(15),
            RetentionClass = "collaboration_input",
        };
        MailboxEmailAssociatedToProject autoEvent = new(
            AssociationId,
            IntakeId,
            Tenant,
            ProjectAlpha,
            "Project Alpha",
            "mailbox-001",
            "conv-001",
            "thread-001",
            [evidence],
            [new(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.94, evidence.EvidenceReference, evidence.EvidenceFingerprint)],
            0.94,
            AssociationThresholdBand.Auto,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            "metadata_only",
            "collaboration_input",
            1,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId)
        {
            ActiveHighThreshold = 0.90,
        };

        InMemoryAssociationProjectionStore store = new();
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(20) }; // Past 15-minute expiry.
        ProjectionEventDto delivery = Delivery(1, typeof(MailboxEmailAssociatedToProject).FullName!, autoEvent);
        AssociationProjectionHandler projectionHandler = new(store, clock);
        PublishedAssociationEvent published = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(
                new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery]),
                delivery)
            .ShouldNotBeNull();
        await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull(), runSideEffects: false, token);

        MailboxAssociationProjectionTestSource source = new([]);
        source.SetAssociationEvent(AssociationId, delivery);
        SyntheticOwnerAuthorityProvider owner = new(clock);
        AssociationRoutingStatusQueryHandler queryHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);

        QueryResult result = await queryHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                queryHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectAlpha)),
                CorrelationId,
                "actor-alpha"),
            token);

        result.Success.ShouldBeTrue();
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.EvidenceRefs.ShouldHaveSingleItem().FreshnessState.ShouldBe("expired");
        status.EvidenceRefs[0].ObservedAtUtc.ShouldBe(BaseTimeUtc);
        status.EvidenceRefs[0].ExpiresAtUtc.ShouldBe(BaseTimeUtc.AddMinutes(15));
        status.DisabledActionReasonCodes.ShouldContain("evidence-expired");
    }

    [Fact]
    public async Task CorrectedAssociationShouldPreserveOriginalExplanationShowAiContextBlockAndRedactUnauthorizedPriorProject()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        AssociationEvidenceReference alphaEvidence = new(
            "explicit:project-alpha",
            new string('a', 64),
            "explicit-project-identifier",
            "explicit-project-identifier",
            "PRJ-ALPHA",
            "available",
            "metadata_only",
            "fresh",
            0.94)
        {
            ObservedAtUtc = BaseTimeUtc,
            RetentionClass = "collaboration_input",
        };
        AssociationEvidenceReference betaEvidence = new(
            "routing:project-beta",
            new string('b', 64),
            "mailbox-routing-rule",
            "mailbox-routing-rule",
            "PRJ-BETA",
            "available",
            "metadata_only",
            "fresh",
            0.85)
        {
            ObservedAtUtc = BaseTimeUtc.AddMinutes(5),
            RetentionClass = "collaboration_input",
        };

        MailboxEmailAssociatedToProject autoEvent = new(
            AssociationId,
            IntakeId,
            Tenant,
            ProjectAlpha,
            "Project Alpha",
            "mailbox-001",
            "conv-001",
            "thread-001",
            [alphaEvidence],
            [new(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.94, alphaEvidence.EvidenceReference, alphaEvidence.EvidenceFingerprint)],
            0.94,
            AssociationThresholdBand.Auto,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            "metadata_only",
            "collaboration_input",
            1,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId)
        {
            ActiveHighThreshold = 0.90,
        };

        MailboxEmailAssociationCorrected correctedEvent = new(
            AssociationId,
            IntakeId,
            Tenant,
            "reviewer-1",
            "human",
            "mailbox-001",
            "conv-001",
            "thread-001",
            AssociationCorrectionKind.ProjectReassignment,
            ProjectAlpha,
            ProjectBeta,
            "Project Beta",
            AssociationId,
            AssociationId,
            [ProjectBeta],
            [betaEvidence],
            [new(AssociationSignalClass.MailboxRoutingRule, AssociationReasonCode.MailboxRoutingRuleMatched, 0.85, betaEvidence.EvidenceReference, betaEvidence.EvidenceFingerprint)],
            0.85,
            AssociationThresholdBand.Ambiguous,
            [AssociationReasonCode.MailboxRoutingRuleMatched],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            BaseTimeUtc.AddMinutes(5),
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            2,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId,
            "ui",
            "Confirmed with billing lead that this thread belongs to Project Beta.",
            "metadata_only",
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            "pending")
        {
            CorrectionId = "legacy-corr-1",
            Candidates =
            [
                new AssociationCandidate(
                    ProjectBeta,
                    "Project Beta",
                    0.85,
                    1,
                    [AssociationReasonCode.MailboxRoutingRuleMatched],
                    [betaEvidence],
                    [new(AssociationSignalClass.MailboxRoutingRule, AssociationReasonCode.MailboxRoutingRuleMatched, 0.85, betaEvidence.EvidenceReference, betaEvidence.EvidenceFingerprint)],
                    true),
            ],
        };

        ProjectionEventDto delivery1 = Delivery(1, typeof(MailboxEmailAssociatedToProject).FullName!, autoEvent);
        ProjectionEventDto delivery2 = Delivery(2, typeof(MailboxEmailAssociationCorrected).FullName!, correctedEvent);

        InMemoryAssociationProjectionStore store = new();
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(6) };
        AssociationProjectionHandler projectionHandler = new(store, clock);
        ProjectionRequest replay = new(Tenant, "chatbot", AssociationId, [delivery1, delivery2]);
        foreach (ProjectionEventDto item in replay.Events)
        {
            PublishedAssociationEvent published = ChatBotProjectionPayload
                .TryCreatePublishedEvent<PublishedAssociationEvent>(replay, item)
                .ShouldNotBeNull();
            await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull(), runSideEffects: false, token);
        }

        // Verify metadata-only read model STILL stripped CorrectionRationale to null (REVIEW.md §3).
        AssociationCandidateView persisted = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        persisted.CorrectionRationale.ShouldBeNull();
        persisted.OriginalDecisionSummary.ShouldNotBeNull();
        persisted.OriginalDecisionSummary.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);

        MailboxAssociationProjectionTestSource source = new(MailboxAssociationProjectionTests.Events());
        source.SetAssociationEvent(AssociationId, delivery1, delivery2);
        SyntheticOwnerAuthorityProvider owner = new(clock);
        AssociationRoutingStatusQueryHandler queryHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);

        // 1. Machine caller authorized for BOTH projects -> sees lineage, preserved original decision, AI-context block,
        //    but NEVER receives human-only PermittedRationaleSummary (marks rationale redacted).
        QueryResult machineResult = await queryHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                queryHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId,
                "actor-alpha"),
            token);
        machineResult.Success.ShouldBeTrue();
        AssociationRoutingStatus machineStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(machineResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        machineStatus.AiContextBlocked.ShouldBe(true);
        machineStatus.PriorProjectId.ShouldBe(ProjectAlpha);
        machineStatus.CorrectedProjectId.ShouldBe(ProjectBeta);
        machineStatus.PermittedRationaleSummary.ShouldBeNull();
        machineStatus.CorrectionRationaleRedactionState.ShouldBe("redacted");
        machineStatus.OriginalDecisionSummary.ShouldNotBeNull();
        machineStatus.OriginalDecisionSummary.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        machineStatus.OriginalDecisionSummary.ProjectId.ShouldBe(ProjectAlpha);

        // 1b. Authorized HUMAN caller with current mailbox context -> receives PermittedRationaleSummary.
        MailboxAssociationContextReader contextReader = BuildCurrentContextReader(source);
        AssociationRoutingStatusQueryHandler humanQueryHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "human")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxContext: contextReader,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);
        QueryResult humanResult = await humanQueryHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                humanQueryHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId,
                "actor-alpha"),
            token);
        humanResult.Success.ShouldBeTrue();
        AssociationRoutingStatus humanStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(humanResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        humanStatus.PermittedRationaleSummary.ShouldBe("Confirmed with billing lead that this thread belongs to Project Beta.");

        // 2. Authorized ONLY for ProjectBeta (lacks authority for ProjectAlpha) -> omits ProjectAlpha & rationale, stays coherent & existence-neutral.
        // Re-bind service principal because HttpContextAccessor uses a shared AsyncLocal in the test context.
        AssociationRoutingStatusQueryHandler restrictedMachineHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);
        owner.Allows = request => request.Owner != "Projects" || request.ResourceId != ProjectAlpha;
        QueryResult restrictedResult = await restrictedMachineHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                restrictedMachineHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId,
                "actor-alpha"),
            token);
        restrictedResult.Success.ShouldBeTrue();
        string restrictedJson = System.Text.Encoding.UTF8.GetString(restrictedResult.PayloadBytes!);
        restrictedJson.ShouldNotContain(ProjectAlpha);
        restrictedJson.ShouldNotContain("Confirmed with billing lead");
        AssociationRoutingStatus restrictedStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(restrictedJson, JsonSerializerOptions.Web).ShouldNotBeNull();
        restrictedStatus.PriorProjectId.ShouldBeNull();
        restrictedStatus.CorrectedProjectId.ShouldBe(ProjectBeta);
        restrictedStatus.PermittedRationaleSummary.ShouldBeNull();
        restrictedStatus.CorrectionRationaleRedactionState.ShouldBe("redacted");
        restrictedStatus.CandidateVisibilityRule.ShouldBe("current-project-only");
        restrictedStatus.AiContextBlocked.ShouldBe(true);
        restrictedStatus.OriginalDecisionSummary.ShouldNotBeNull();
        restrictedStatus.OriginalDecisionSummary.ProjectId.ShouldBeNull();
        restrictedStatus.OriginalDecisionSummary.RedactionState.ShouldBe("redacted");

        // 2b. Authorized ONLY for ProjectAlpha (prior project; destination ProjectBeta is unauthorized) -> strips destination correction fields.
        owner.Allows = request => request.Owner != "Projects" || request.ResourceId != ProjectBeta;
        QueryResult priorOnlyResult = await restrictedMachineHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                restrictedMachineHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectAlpha)),
                CorrelationId,
                "actor-alpha"),
            token);
        priorOnlyResult.Success.ShouldBeTrue();
        string priorOnlyJson = System.Text.Encoding.UTF8.GetString(priorOnlyResult.PayloadBytes!);
        priorOnlyJson.ShouldNotContain(ProjectBeta);
        priorOnlyJson.ShouldNotContain("legacy-corr-1");
        AssociationRoutingStatus priorOnlyStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(priorOnlyJson, JsonSerializerOptions.Web).ShouldNotBeNull();
        priorOnlyStatus.CorrectedProjectId.ShouldBeNull();
        priorOnlyStatus.CorrectionProgress.ShouldBeNull();
        priorOnlyStatus.PropagationStatus.ShouldBeNull();
        priorOnlyStatus.DownstreamImpactStatus.ShouldBeNull();
        priorOnlyStatus.ConfidenceScore.ShouldBe(0);
        priorOnlyStatus.PermittedRationaleSummary.ShouldBeNull();
        priorOnlyStatus.CorrectionRationaleRedactionState.ShouldBe("redacted");

        // 3. Denied for ProjectBeta -> fails closed SafeNotFound BEFORE revealing correction state.
        QueryResult deniedResult = await restrictedMachineHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                restrictedMachineHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId,
                "actor-alpha"),
            token);
        deniedResult.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task AnnotatedHumanConfirmationAndExistenceNeutralCandidateRedactionAndConflictCheckShouldHold()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        const string projectGamma = "project-gamma";
        const string envelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FA9";

        AssociationEvidenceReference betaEvidence = new(
            "explicit:project-beta",
            new string('b', 64),
            "explicit-project-identifier",
            "explicit-project-identifier",
            "PRJ-BETA",
            "available",
            "metadata_only",
            "fresh",
            0.85)
        {
            RetentionClass = "collaboration_input",
        };
        AssociationEvidenceReference alphaEvidence = new(
            "routing:project-alpha",
            new string('a', 64),
            "mailbox-routing-rule",
            "mailbox-routing-rule",
            "RULE-ALPHA",
            "available",
            "metadata_only",
            "fresh",
            0.70)
        {
            RetentionClass = "collaboration_input",
        };
        AssociationEvidenceReference gammaEvidence = new(
            "thread:project-gamma",
            new string('c', 64),
            "conversation-thread-identifier",
            "conversation-thread-identifier",
            "THREAD-GAMMA",
            "available",
            "metadata_only",
            "fresh",
            0.60)
        {
            RetentionClass = "collaboration_input",
        };

        // Case A: NeedsReview with 3 candidates (unauthorized beta ranked #1 at 0.85, authorized alpha #2 at 0.70, authorized gamma #3 at 0.60).
        MailboxAssociationCandidatesGenerated generated = new(
            AssociationId,
            IntakeId,
            Tenant,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [
                new AssociationCandidate(ProjectBeta, "Project Beta", 0.85, 1, [AssociationReasonCode.ExplicitProjectIdentifierMatched], [betaEvidence], [new(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.85, betaEvidence.EvidenceReference, betaEvidence.EvidenceFingerprint)], true),
                new AssociationCandidate(ProjectAlpha, "Project Alpha", 0.70, 2, [AssociationReasonCode.MailboxRoutingRuleMatched], [alphaEvidence], [new(AssociationSignalClass.MailboxRoutingRule, AssociationReasonCode.MailboxRoutingRuleMatched, 0.70, alphaEvidence.EvidenceReference, alphaEvidence.EvidenceFingerprint)], true),
                new AssociationCandidate(projectGamma, "Project Gamma", 0.60, 3, [AssociationReasonCode.ConversationThreadMatched], [gammaEvidence], [new(AssociationSignalClass.ConversationThreadIdentifier, AssociationReasonCode.ConversationThreadMatched, 0.60, gammaEvidence.EvidenceReference, gammaEvidence.EvidenceFingerprint)], false),
            ],
            [],
            LifecycleState.NeedsReview,
            0.85,
            AssociationThresholdBand.Ambiguous,
            AssociationScoringOutcome.CandidatesGenerated,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.MultipleAuthorizedCandidates, AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            "metadata_only",
            "collaboration_input",
            1,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId);

        ProjectionEventDto delivery1 = Delivery(1, typeof(MailboxAssociationCandidatesGenerated).FullName!, generated);
        InMemoryAssociationProjectionStore store = new();
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(2) };
        InMemoryProjectConversationProjectionStore conversations = new();
        AssociationProjectionHandler projectionHandler = new(store, clock, conversations);
        PublishedAssociationEvent pub1 = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery1]), delivery1)
            .ShouldNotBeNull();
        await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(pub1).ShouldNotBeNull(), runSideEffects: false, token);

        MailboxAssociationProjectionTestSource source = new(MailboxAssociationProjectionTests.Events());
        source.SetAssociationEvent(AssociationId, delivery1);
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => request.Owner != "Projects" || request.ResourceId != ProjectBeta,
        };
        AssociationRoutingStatusQueryHandler queryHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);

        QueryResult redactedCandidatesResult = await queryHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant,
                "chatbot",
                AssociationId,
                queryHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectAlpha)),
                CorrelationId,
                "actor-alpha"),
            token);
        redactedCandidatesResult.Success.ShouldBeTrue();
        string redactedJson = System.Text.Encoding.UTF8.GetString(redactedCandidatesResult.PayloadBytes!);
        redactedJson.ShouldNotContain(ProjectBeta);
        redactedJson.ShouldNotContain("PRJ-BETA");
        AssociationRoutingStatus redactedStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(redactedJson, JsonSerializerOptions.Web).ShouldNotBeNull();
        // Existence-neutral: candidateVisibilityRule reflects visible count (2 -> authorized-candidates-only), NOT hasOmittedProjects.
        redactedStatus.CandidateVisibilityRule.ShouldBe("authorized-candidates-only");
        redactedStatus.Candidates.Select(static c => (c.ProjectId, c.Rank)).ShouldBe([(ProjectAlpha, 1), (projectGamma, 2)]);
        redactedStatus.ConfidenceScore.ShouldBe(0.70);
        redactedStatus.ReasonCodes.ShouldNotContain(AssociationReasonCode.ExplicitProjectIdentifierMatched);
        redactedStatus.ReasonCodes.ShouldNotContain(AssociationReasonCode.MultipleAuthorizedCandidates);
        // Real scored evidence defaults ObservedAtUtc from DetectedAt.
        redactedStatus.EvidenceRefs.ShouldAllBe(e => e.ObservedAtUtc == BaseTimeUtc);

        // Verify CorrectionLearnedSignalDeterministicConflict flips EvidenceConflictFree to false.
        AssociationCandidateView fullView = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(fullView, CorrelationId, clock.UtcNow)
            .EvidenceConflictFree.ShouldBe(false);

        // Case B: Human confirmation + separate MailboxAssociationAnnotated event supplies PermittedRationaleSummary to authorized human.
        AssociationDecisionAudit decisionAudit = new(
            envelopeId,
            "reviewer-human",
            "human",
            "ui",
            CorrelationId,
            new string('0', 64),
            AssociationDecisionSlot.ForRound(AssociationId, 1),
            1,
            new string('d', 64),
            new string('e', 64),
            new string('f', 64),
            new string('1', 64),
            1,
            new string('2', 64),
            BaseTimeUtc.AddMinutes(3),
            BaseTimeUtc.AddMinutes(30),
            nameof(AssociateEmailToProject),
            "view-project",
            null,
            null,
            $"annotation:{envelopeId}",
            null);
        MailboxEmailAssociationConfirmed confirmed = new(
            AssociationId,
            IntakeId,
            Tenant,
            "reviewer-human",
            "human",
            "mailbox-001",
            "conv-001",
            "thread-001",
            AssociationDecisionKind.Associate,
            ProjectAlpha,
            "Project Alpha",
            [ProjectAlpha],
            [alphaEvidence],
            [new(AssociationSignalClass.MailboxRoutingRule, AssociationReasonCode.MailboxRoutingRuleMatched, 0.70, alphaEvidence.EvidenceReference, alphaEvidence.EvidenceFingerprint)],
            0.70,
            AssociationThresholdBand.Ambiguous,
            [AssociationReasonCode.MailboxRoutingRuleMatched],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc,
            BaseTimeUtc.AddMinutes(3),
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            2,
            DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId,
            "ui",
            null,
            "metadata_only",
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion,
            DecisionAudit: decisionAudit);
        MailboxAssociationAnnotated annotated = new(
            AssociationId,
            IntakeId,
            Tenant,
            envelopeId,
            $"annotation:{envelopeId}",
            "Confirmed by delivery lead from annotated human decision.",
            "reviewer-human",
            BaseTimeUtc.AddMinutes(3),
            CorrelationId,
            "collaboration_input",
            "metadata_only",
            3,
            decisionAudit);

        ProjectionEventDto delivery2 = Delivery(2, typeof(MailboxEmailAssociationConfirmed).FullName!, confirmed);
        ProjectionEventDto delivery3 = Delivery(3, typeof(MailboxAssociationAnnotated).FullName!, annotated);
        PublishedAssociationEvent pub2 = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery1, delivery2]), delivery2)
            .ShouldNotBeNull();
        await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(pub2).ShouldNotBeNull(), runSideEffects: false, token);
        PublishedAssociationEvent pub3 = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery1, delivery2, delivery3]), delivery3)
            .ShouldNotBeNull();
        (await projectionHandler.ApplyAnnotationAsync(pub3, token)).ShouldBeTrue();

        source.SetAssociationEvent(AssociationId, delivery1, delivery2, delivery3);
        owner.Allows = _ => true;
        AssociationRoutingStatusQueryHandler humanHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "human")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            store,
            mailboxContext: BuildCurrentContextReader(source),
            mailboxSource: new MailboxAssociationSourceReader(source),
            clock: clock);
        QueryResult annotatedResult = await humanHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant, "chatbot", AssociationId, humanHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectAlpha)),
                CorrelationId, "actor-alpha"),
            token);
        annotatedResult.Success.ShouldBeTrue();
        AssociationRoutingStatus annotatedStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(annotatedResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        annotatedStatus.PermittedRationaleSummary.ShouldBe("Confirmed by delivery lead from annotated human decision.");

        // The same verified stream supplies the history, without persisting the protected note.
        ProjectConversationQueryHandler conversationHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "human")),
            TrustedAuthorityFixture.Authorizer(clock, owner), conversations,
            new Hexalith.ChatBot.Server.Lifecycle.Attachments.DefaultProjectAiContextPackageAssembler(),
            new EventStore.Client.Queries.QueryCursorCodec(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), "history"),
            clock: clock, mailboxSource: new MailboxAssociationSourceReader(source));
        QueryEnvelope conversationQuery = new(Tenant, "chatbot", ProjectAlpha, conversationHandler.QueryType,
            JsonSerializer.SerializeToUtf8Bytes(new ProjectConversationQuery(ProjectAlpha, null, 25, null)), CorrelationId, "actor-alpha");
        var historyResult = await conversationHandler.ExecuteAsync(conversationQuery, token);
        historyResult.Success.ShouldBeTrue();
        var conversation = JsonSerializer.Deserialize<ProjectConversationResponse>(historyResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        var history = conversation.Items.Single(item => item.Kind == ProjectConversationItemKind.SystemDecision).ReviewHistory.ShouldNotBeNull();
        var recorded = history.Single(entry => entry.ActionCode == "association-decision");
        recorded.DecisionSlotId.ShouldBe(decisionAudit.DecisionSlotId);
        recorded.ReviewedResourceId.ShouldBe(AssociationId);
        recorded.ActorLabel.ShouldBe("reviewer-human");
        recorded.OperationId.ShouldBe(envelopeId);
        recorded.DecisionCode.ShouldBe("associate");
        recorded.ReviewedAtUtc.ShouldBe(confirmed.DecidedAt);
        history.Single(entry => entry.ActionCode == "review-note").Rationale.ShouldBe(annotated.Rationale);
        JsonSerializer.Serialize(await conversations.ReadPageAsync(Tenant, ProjectAlpha, null, 25, token)).ShouldNotContain(annotated.Rationale!);
        owner.Allows = request => request.ResourceId != IntakeId;
        var limited = await conversationHandler.ExecuteAsync(conversationQuery, token);
        limited.Success.ShouldBeTrue();
        string limitedJson = System.Text.Encoding.UTF8.GetString(limited.PayloadBytes!);
        limitedJson.ShouldNotContain(annotated.Rationale!);
        limitedJson.ShouldNotContain("reviewer-human");
        limitedJson.ShouldNotContain(envelopeId);
        owner.Allows = _ => true;

        // Case C: Later correction WITHOUT a rationale must reset and NOT leak the earlier confirmation's rationale.
        MailboxEmailAssociationCorrected laterCorrectionNoNote = new(
            AssociationId, IntakeId, Tenant, "reviewer-human", "human", "mailbox-001", "conv-001", "thread-001",
            AssociationCorrectionKind.ProjectReassignment, ProjectAlpha, ProjectBeta, "Project Beta",
            AssociationId, AssociationId, [ProjectBeta], [betaEvidence],
            [new(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.85, betaEvidence.EvidenceReference, betaEvidence.EvidenceFingerprint)],
            0.85, AssociationThresholdBand.Ambiguous, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
            BaseTimeUtc, BaseTimeUtc.AddMinutes(5), AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only", "collaboration_input", 4, DeterministicAssociationScorer.ResultSchemaVersion,
            CorrelationId, "ui", null, "metadata_only", AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion, "pending")
        {
            CorrectionId = "legacy-corr-4",
            Candidates = [new AssociationCandidate(ProjectBeta, "Project Beta", 0.85, 1, [AssociationReasonCode.ExplicitProjectIdentifierMatched], [betaEvidence], [new(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.85, betaEvidence.EvidenceReference, betaEvidence.EvidenceFingerprint)], true)],
        };
        ProjectionEventDto delivery4 = Delivery(4, typeof(MailboxEmailAssociationCorrected).FullName!, laterCorrectionNoNote);
        PublishedAssociationEvent pub4 = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery1, delivery2, delivery3, delivery4]), delivery4)
            .ShouldNotBeNull();
        await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(pub4).ShouldNotBeNull(), runSideEffects: false, token);
        source.SetAssociationEvent(AssociationId, delivery1, delivery2, delivery3, delivery4);

        var correctedPage = await conversations.ReadPageAsync(Tenant, ProjectAlpha, null, 25, token);
        var correctedHistory = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(ProjectAlpha, Tenant, correctedPage, null, CorrelationId, null)
            .Items.First(item => item.Kind == ProjectConversationItemKind.SystemDecision).ReviewHistory.ShouldNotBeNull();
        correctedHistory.Single(entry => entry.ActionCode == "association-correction").DecisionSlotId.ShouldBeNull();
        correctedHistory.Count(entry => entry.ActionCode == "association-decision").ShouldBe(1);
        QueryResult noNoteResult = await humanHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant, "chatbot", AssociationId, humanHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId, "actor-alpha"),
            token);
        noNoteResult.Success.ShouldBeTrue();
        AssociationRoutingStatus noNoteStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(noNoteResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        noNoteStatus.PermittedRationaleSummary.ShouldBeNull();

        // Case D: Rationale containing an email address ('@') is withheld and marked 'redacted' even for an authorized human.
        MailboxEmailAssociationCorrected correctionWithEmailInRationale = laterCorrectionNoNote with
        {
            CorrectionRationale = "Escalated by alice@example.com for Project Beta.",
            SourceVersion = 5,
            CorrectionId = "legacy-corr-5",
        };
        ProjectionEventDto delivery5 = Delivery(5, typeof(MailboxEmailAssociationCorrected).FullName!, correctionWithEmailInRationale);
        PublishedAssociationEvent pub5 = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(new ProjectionRequest(Tenant, "chatbot", AssociationId, [delivery1, delivery2, delivery3, delivery4, delivery5]), delivery5)
            .ShouldNotBeNull();
        await projectionHandler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(pub5).ShouldNotBeNull(), runSideEffects: false, token);
        source.SetAssociationEvent(AssociationId, delivery1, delivery2, delivery3, delivery4, delivery5);

        QueryResult emailRationaleResult = await humanHandler.ExecuteAsync(
            new QueryEnvelope(
                Tenant, "chatbot", AssociationId, humanHandler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, ProjectId: ProjectBeta)),
                CorrelationId, "actor-alpha"),
            token);
        emailRationaleResult.Success.ShouldBeTrue();
        AssociationRoutingStatus emailRationaleStatus = JsonSerializer.Deserialize<AssociationRoutingStatus>(emailRationaleResult.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        emailRationaleStatus.PermittedRationaleSummary.ShouldBeNull();
        emailRationaleStatus.CorrectionRationaleRedactionState.ShouldBe("redacted");
    }

    private static MailboxAssociationContextReader BuildCurrentContextReader(MailboxAssociationProjectionTestSource source)
    {
        var binding = new MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        ProjectionEventDto[] intakeEvents = MailboxAssociationProjectionTests.Events();
        MailboxAssociationContextView capture = MailboxAssociationContextFold.Normalize(Tenant, IntakeId, intakeEvents[1]);
        var contextStore = new MailboxAssociationProjectionTestStore(binding) { Entry = new(capture, "current") };
        return new MailboxAssociationContextReader(
            new MailboxAssociationProjectionBindings([binding]),
            new MailboxAssociationSourceReader(source),
            new MailboxAssociationProjectionDiagnostics(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance),
            contextStore);
    }

    private static ProjectionEventDto Delivery<T>(long revision, string eventType, T payload)
        => new(eventType, JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web), "json", revision, BaseTimeUtc, CorrelationId, $"evt-{revision}");
}
