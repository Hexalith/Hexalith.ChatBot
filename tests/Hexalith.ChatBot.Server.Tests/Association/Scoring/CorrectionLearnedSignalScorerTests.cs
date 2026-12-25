using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Tests.Governance.Policy;
using Hexalith.ChatBot.Server.Tests.Operations;
using Microsoft.Extensions.DependencyInjection;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Association.Scoring;

/// <summary>
/// Story 2.10 M1 correction-derived learned-signal dataset, store, scorer, and policy workflow tests.
/// Covers default-off M0 parity, bounded calibrated contribution with full provenance, never auto-associating
/// on learned signals alone, all six zero-influence exclusion/conflict outcomes, and policy calibration gating.
/// </summary>
public sealed class CorrectionLearnedSignalScorerTests
{
    private const string Tenant = "tenant-alpha";
    private const string OtherTenant = "tenant-beta";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ProjectA = "project-001";
    private const string ProjectB = "project-002";
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PolicyDisabledDefaultKeepsM0VerbatimAndRecordsDisabledLearnedEvaluationsWithZeroInfluence()
    {
        AssociationScoringInput input = ScoringInput(ProjectA, 0.72);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        CorrectionLearnedSignalRecord signal = ValidLearnedSignal(ProjectA);

        AssociationScoringComputation result = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: false,
            [signal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA, ProjectB },
            Now);

        result.Result.KernelVersion.ShouldBe(m0.Result.KernelVersion);
        result.Result.ConfidenceScore.ShouldBe(m0.Result.ConfidenceScore);
        result.Result.Outcome.ShouldBe(m0.Result.Outcome);
        result.Candidates.ShouldBe(m0.Candidates);
        result.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalDisabled);
        AssociationLearnedSignalProvenance provenance = result.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        provenance.AppliedContribution.ShouldBe(0.0);
        provenance.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalDisabled);
        provenance.DatasetVersion.ShouldBe(CorrectionLearnedSignalRecord.CurrentDatasetVersion);
    }

    [Fact]
    public void PolicyEnabledCalibratedAuthorizedSignalAppliesBoundedContributionWithoutAutoAssociatingAlone()
    {
        // Deterministic score 0.80 is in Ambiguous band (< T_high 0.85). Adding a calibrated learned signal
        // (raw weight 0.50 -> capped at 0.25) must stay strictly below T_high so learned evidence alone
        // can NEVER push a non-auto candidate into silent AutoAssociated.
        AssociationScoringInput input = ScoringInput(ProjectA, 0.80);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);

        CorrectionLearnedSignalRecord signal = ValidLearnedSignal(ProjectA, weight: 0.50);

        AssociationScoringComputation result = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            [signal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);

        result.Result.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        result.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        result.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        result.Result.ConfidenceScore.ShouldBeGreaterThan(m0.Result.ConfidenceScore);
        result.Result.ConfidenceScore.ShouldBeLessThan(AssociationThresholdPolicySnapshot.DefaultM0.THigh);
        result.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalApplied);

        AssociationCandidate candidate = result.Candidates.ShouldHaveSingleItem();
        candidate.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalApplied);
        AssociationConfidenceInput learnedInput = candidate.ConfidenceInputs
            .Single(static item => item.SignalClass == AssociationSignalClass.Correction);
        learnedInput.LearnedProvenance.ShouldNotBeNull();
        learnedInput.LearnedProvenance!.DatasetVersion.ShouldBe(CorrectionLearnedSignalRecord.CurrentDatasetVersion);
        learnedInput.LearnedProvenance.SourceCorrectionId.ShouldBe(signal.SourceCorrectionId);
        learnedInput.LearnedProvenance.CalibrationRunReference.ShouldBe(signal.CalibrationRunReference);
        learnedInput.LearnedProvenance.AppliedContribution.ShouldBeGreaterThan(0.0);
        learnedInput.LearnedProvenance.AppliedContribution.ShouldBeLessThanOrEqualTo(CorrectionLearnedSignalScorer.MaxLearnedContribution);
    }

    [Theory]
    [InlineData("stale", AssociationReasonCode.CorrectionLearnedSignalStale)]
    [InlineData("unauthorized", AssociationReasonCode.CorrectionLearnedSignalUnauthorized)]
    [InlineData("cross-tenant", AssociationReasonCode.CorrectionLearnedSignalUnauthorized)]
    [InlineData("uncalibrated", AssociationReasonCode.CorrectionLearnedSignalUncalibrated)]
    [InlineData("unexplained", AssociationReasonCode.CorrectionLearnedSignalUnexplained)]
    [InlineData("unredacted", AssociationReasonCode.CorrectionLearnedSignalUnexplained)]
    public void ExcludedLearnedSignalsMustContributeZeroAndRecordTypedExclusionReason(
        string failureKind,
        AssociationReasonCode expectedReason)
    {
        AssociationScoringInput input = ScoringInput(ProjectA, 0.72);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        CorrectionLearnedSignalRecord signal = failureKind switch
        {
            "stale" => ValidLearnedSignal(ProjectA) with { ExpiresAtUtc = Now.AddMinutes(-1) },
            "unauthorized" => ValidLearnedSignal(ProjectB),
            "cross-tenant" => ValidLearnedSignal(ProjectA) with { TenantId = OtherTenant },
            "uncalibrated" => ValidLearnedSignal(ProjectA) with { IsCalibrated = false, CalibrationRunReference = null },
            "unexplained" => ValidLearnedSignal(ProjectA) with { ExplanationSummary = null },
            "unredacted" => ValidLearnedSignal(ProjectA) with { RedactionState = "raw_body" },
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind)),
        };

        AssociationScoringComputation result = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            [signal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);

        result.Result.ConfidenceScore.ShouldBe(m0.Result.ConfidenceScore);
        result.Result.Outcome.ShouldBe(m0.Result.Outcome);
        result.Result.ReasonCodes.ShouldContain(expectedReason);
        AssociationLearnedSignalProvenance provenance = result.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        provenance.AppliedContribution.ShouldBe(0.0);
        provenance.ReasonCode.ShouldBe(expectedReason);
    }

    [Fact]
    public void LearnedSignalConflictingWithDeterministicAutoAssociationMustFailClosedToNeedsReview()
    {
        // ProjectA qualifies for deterministic AutoAssociated (0.92 >= T_high 0.85).
        // A valid, authorized learned signal points to a DIFFERENT project (ProjectB).
        // M1 must fail closed to NeedsReview with CorrectionLearnedSignalDeterministicConflict and zero boost.
        AssociationScoringInput input = ScoringInput(ProjectA, 0.92);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);

        CorrectionLearnedSignalRecord conflictingSignal = ValidLearnedSignal(ProjectB);

        AssociationScoringComputation result = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            [conflictingSignal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA, ProjectB },
            Now);

        result.Result.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        result.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        result.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        result.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
        AssociationLearnedSignalProvenance provenance = result.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        provenance.AppliedContribution.ShouldBe(0.0);
        provenance.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
    }

    [Fact]
    public async Task InMemoryStoreIsolatesTenantsAndFiltersByMailboxAndThread()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryCorrectionLearnedSignalStore store = new();
        CorrectionLearnedSignalRecord alphaSignal = ValidLearnedSignal(ProjectA);
        CorrectionLearnedSignalRecord betaSignal = ValidLearnedSignal(ProjectB) with { SignalId = "sig-beta", TenantId = OtherTenant };

        await store.RecordAsync(alphaSignal, token);
        await store.RecordAsync(betaSignal, token);

        IReadOnlyList<CorrectionLearnedSignalRecord> alphaMatches = await store.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token);
        alphaMatches.ShouldHaveSingleItem().SignalId.ShouldBe(alphaSignal.SignalId);

        IReadOnlyList<CorrectionLearnedSignalRecord> wrongMailbox = await store.FindMatchingAsync(Tenant, "mailbox-other", "thread-001", token);
        wrongMailbox.ShouldBeEmpty();
    }

    [Fact]
    public void EnablingCorrectionEvidencePolicyKnobRequiresCalibrationAndChangesPolicyFingerprint()
    {
        EffectiveAssociationPolicy defaultPolicy = EffectiveAssociationPolicy.DefaultM0;
        defaultPolicy.CorrectionEvidenceEnabled.ShouldBeFalse();

        TenantPolicyChangeSet disabledChangeSet = new(
        [
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.85),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationTLow, NumberValue: 0.45),
            new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: []),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationRequiredEvidence, RequiredAssociationEvidenceValue: []),
        ]);
        TenantPolicyChangeSet enabledChangeSet = new(
        [
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.85),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationTLow, NumberValue: 0.45),
            new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: []),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationRequiredEvidence, RequiredAssociationEvidenceValue: []),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true),
        ]);

        EffectiveAssociationPolicy disabledPolicy = AssociationPolicyValues.Read(disabledChangeSet, "policy-m0-v1", null);
        EffectiveAssociationPolicy enabledPolicy = AssociationPolicyValues.Read(enabledChangeSet, "policy-m1-v1", "eval-run-m1-2026-06");

        disabledPolicy.CorrectionEvidenceEnabled.ShouldBeFalse();
        enabledPolicy.CorrectionEvidenceEnabled.ShouldBeTrue();
        AssociationPolicyValues.RequiresCalibration(disabledPolicy, enabledPolicy).ShouldBeTrue();
        AssociationPolicyValues.RequiresCalibration(enabledPolicy, disabledPolicy).ShouldBeFalse();

        AssociationPolicyValues.Fingerprint(enabledChangeSet)
            .ShouldNotBe(AssociationPolicyValues.Fingerprint(disabledChangeSet));
        AssociationRoutingAudit.PolicyFingerprint(enabledPolicy)
            .ShouldNotBe(AssociationRoutingAudit.PolicyFingerprint(disabledPolicy));
    }

    [Fact]
    public async Task EndToEndCorrectionRecordsMetadataOnlyLearnedSignalProjectsEvaluationsAndAllowsHumanDecisionOnM1Workflow()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new(Now);
        InMemoryAssociationProjectionStore projectionStore = new();
        InMemoryCorrectionLearnedSignalStore learnedSignalStore = new();
        AssociationProjectionHandler projectionHandler = new(
            projectionStore,
            clock,
            learnedSignalStore: learnedSignalStore);

        // (a) Project MailboxEmailAssociationCorrected and verify a metadata_only, uncalibrated (fail-closed)
        //     M1 learned-signal record is recorded into ICorrectionLearnedSignalStore.
        string correctionId = $"{AssociationId}:correction:3";
        PublishedAssociationEvent correctedPublished = CorrectionEvent();

        AssociationNotification correctedNotification = AssociationProjectionTranslator
            .TryCreateNotification(correctedPublished)
            .ShouldNotBeNull();
        AssociationProjectionHandler.ProjectionOutcome correctionOutcome = await projectionHandler
            .HandleAsync(correctedNotification, token);
        correctionOutcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        IReadOnlyList<CorrectionLearnedSignalRecord> recordedSignals = await learnedSignalStore
            .FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token);
        CorrectionLearnedSignalRecord recorded = recordedSignals.ShouldHaveSingleItem();
        recorded.DatasetVersion.ShouldBe(CorrectionLearnedSignalRecord.CurrentDatasetVersion);
        recorded.SourceCorrectionId.ShouldBe(correctionId);
        recorded.SourceAssociationId.ShouldBe(AssociationId);
        recorded.TargetProjectId.ShouldBe(ProjectB);
        recorded.PriorProjectId.ShouldBe(ProjectA);
        recorded.PolicySnapshotVersion.ShouldBe("policy-m1-2026-06");
        recorded.AuthorizationEvidenceRef.ShouldStartWith("correction-decision:");
        recorded.FeatureKind.ShouldBe("conversation-thread-correction");
        recorded.FeatureKey.ShouldBe("thread-001");
        recorded.WeightClass.ShouldBe("bounded-m1-candidate");
        recorded.RedactionState.ShouldBe(DeterministicAssociationScorer.MetadataOnlyRedactionState);
        recorded.ExplanationSummary.ShouldBe("human-project-reassignment");
        recorded.IsCalibrated.ShouldBeFalse();
        recorded.CalibrationRunReference.ShouldBeNull();
        recorded.HasValidProvenance().ShouldBeTrue();

        // Exercise the non-effectful path with an actual, initially empty store.
        InMemoryCorrectionLearnedSignalStore replayStore = new();
        AssociationProjectionHandler replayHandler = new(new InMemoryAssociationProjectionStore(), clock, learnedSignalStore: replayStore);
        _ = await replayHandler.HandleAsync(correctedNotification, runSideEffects: false, token);
        (await replayStore.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldBeEmpty();

        // (b) Score a subsequent workflow with M1 using a calibrated copy of the recorded signal,
        //     emit MailboxAssociationCandidatesGenerated via GovernedOperationAggregate, project it,
        //     and verify AssociationRoutingStatus.LearnedSignalEvaluations is populated.
        const string NextAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
        const string NextIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FB2";
        const string NextCorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FB3";
        const string NextDeliveryId = "01ARZ3NDEKTSV4RRFFQ69G5FB4";

        CorrectionLearnedSignalRecord calibratedSignal = recorded with
        {
            IsCalibrated = true,
            CalibrationRunReference = "eval-run-m1-2026-06",
            RecordedAtUtc = Now.AddMinutes(-1),
            ExpiresAtUtc = Now.AddDays(30),
        };

        AssociationDeterministicSignal deterministicSignal = new(
            AssociationSignalClass.ExplicitProjectIdentifier,
            ProjectB,
            "ref:explicit-project-b",
            "fp-explicit-project-b",
            0.70,
            true);
        AssociationScoringInput nextInput = new(
            NextAssociationId,
            NextIntakeId,
            "mailbox-001",
            "conv-002",
            "thread-001",
            [deterministicSignal],
            [new ProjectAssociationCandidateEvidence(ProjectB, "Project Beta", [deterministicSignal])],
            [],
            M1Thresholds,
            Now,
            NextCorrelationId,
            RequiredEvidence: [AssociationSignalClass.ExplicitProjectIdentifier]);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(nextInput);
        AssociationScoringComputation m1 = ApplyWithCalibration(
            m0,
            nextInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [calibratedSignal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectB },
            Now);

        m1.Result.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        m1.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        m1.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();

        ScoreMailboxMessageAssociation scoreCommand = new(
            NextAssociationId,
            NextIntakeId,
            "mailbox-001",
            "conv-002",
            "thread-001",
            m1.Signals,
            M1Thresholds,
            m1.Candidates,
            m1.Exclusions,
            m1.Result,
            m1.Result.KernelVersion);

        AssociationRoutingAudit routingAudit = new(
            NextDeliveryId,
            NextDeliveryId,
            Tenant,
            "system-scorer",
            "system",
            "worker",
            NextCorrelationId,
            ExpectedRevision: 0,
            CaptureVersion: 1,
            CaptureDigest: new string('c', 64),
            PolicyDigest: new string('a', 64),
            RequiredEvidence: [AssociationSignalClass.ExplicitProjectIdentifier],
            ScoreDigest: AssociationRoutingAudit.Digest(scoreCommand),
            Reason: AssociationRoutingAudit.ReasonFor(m1.Result),
            Pending: false);
        CommandEnvelope scoreEnvelope = new(
            NextDeliveryId,
            Tenant,
            ChatBotEventStore.DomainName,
            NextAssociationId,
            nameof(ScoreMailboxMessageAssociation),
            JsonSerializer.SerializeToUtf8Bytes(routingAudit.Bind(scoreCommand)),
            NextCorrelationId,
            null,
            "system-scorer",
            new Dictionary<string, string>
            {
                ["actorType"] = "system",
                ["surfaceOrigin"] = "worker",
            });

        DomainResult scoreDomainResult = GovernedOperationAggregate.Handle(scoreCommand, null, scoreEnvelope);
        scoreDomainResult.IsSuccess.ShouldBeTrue();
        MailboxAssociationCandidatesGenerated generated = scoreDomainResult.Events
            .ShouldHaveSingleItem()
            .ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        generated.DerivationKernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        generated.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem()
            .SourceCorrectionId.ShouldBe(correctionId);

        // Project through JSON round-trip (matching EventStore / DAPR projection fan-out) -> Handler -> ReadQueryResultMapper.
        JsonSerializerOptions webJson = new(JsonSerializerDefaults.Web);
        Dictionary<string, JsonElement> rawEvent = JsonSerializer
            .Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(generated, webJson), webJson)!;
        rawEvent["domain"] = JsonSerializer.SerializeToElement(ChatBotEventStore.DomainName, webJson);
        rawEvent["aggregateId"] = JsonSerializer.SerializeToElement(NextAssociationId, webJson);
        rawEvent["eventTypeName"] = JsonSerializer.SerializeToElement(AssociationProjectionTranslator.CandidatesGeneratedEventType, webJson);
        rawEvent["sequenceNumber"] = JsonSerializer.SerializeToElement(generated.SourceVersion, webJson);
        rawEvent["timestamp"] = JsonSerializer.SerializeToElement(Now, webJson);
        PublishedAssociationEvent publishedGenerated = JsonSerializer
            .Deserialize<PublishedAssociationEvent>(JsonSerializer.Serialize(rawEvent, webJson), webJson)
            .ShouldNotBeNull();

        AssociationNotification generatedNotification = AssociationProjectionTranslator
            .TryCreateNotification(publishedGenerated)
            .ShouldNotBeNull();
        generatedNotification.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();

        (await projectionHandler.HandleAsync(generatedNotification, token))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView storedView = (await projectionStore.GetAsync(Tenant, NextAssociationId, token))
            .ShouldNotBeNull();
        AssociationRoutingStatus routingStatus = ChatBotReadQueryResultMapper
            .BuildAssociationRoutingStatus(storedView, NextCorrelationId);

        routingStatus.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        AssociationLearnedSignalProvenance projectedProvenance = routingStatus.LearnedSignalEvaluations
            .ShouldNotBeNull()
            .ShouldHaveSingleItem();
        projectedProvenance.DatasetVersion.ShouldBe(CorrectionLearnedSignalRecord.CurrentDatasetVersion);
        projectedProvenance.SourceCorrectionId.ShouldBe(correctionId);
        projectedProvenance.CalibrationRunReference.ShouldBe("eval-run-m1-2026-06");
        projectedProvenance.AppliedContribution.ShouldBeGreaterThan(0.0);
        projectedProvenance.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalApplied);

        // (c) Verify a human AssociateEmailToProject decision succeeds on the M1-scored workflow state.
        GovernedOperationState m1State = new();
        m1State.Apply(generated);
        string expectedFingerprint = generated.Candidates.Single().EvidenceRefs
            .First(static r => r.EvidenceReference == "ref:explicit-project-b")
            .EvidenceFingerprint;
        AssociateEmailToProject confirmCommand = new(
            NextAssociationId,
            NextIntakeId,
            ProjectB,
            AssociationDecisionKind.Associate,
            "Confirmed after reviewing deterministic and calibrated M1 correction evidence.",
            expectedFingerprint,
            1,
            "chatbot.association-decision-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound(NextAssociationId, 1),
            ExpectedRevision = 1,
        };
        AssociationDecisionInput decisionInput = AssociationDecisionInput.From(confirmCommand);
        AssociationDecisionSourceSnapshot decisionSource = m1State.AssociationDecisionSource.ShouldNotBeNull();
        string confirmDeliveryId = ChatBotCommandId.New().Value;
        DateTimeOffset decisionTime = Now.AddMinutes(1);
        AssociationDecisionAudit decisionProof = AssociationDecisionAudit.Create(
            decisionInput,
            decisionSource,
            confirmDeliveryId,
            "reviewer-alpha",
            "human",
            "ui",
            NextCorrelationId,
            new string('a', 64),
            new string('b', 64),
            decisionTime,
            decisionTime.AddMinutes(2));
        CommandEnvelope confirmEnvelope = new(
            confirmDeliveryId,
            Tenant,
            ChatBotEventStore.DomainName,
            NextAssociationId,
            nameof(AssociateEmailToProject),
            JsonSerializer.SerializeToUtf8Bytes(decisionProof.Bind(decisionInput, decisionSource)),
            NextCorrelationId,
            null,
            "reviewer-alpha",
            new Dictionary<string, string>
            {
                ["actorType"] = "human",
                ["surfaceOrigin"] = "ui",
                ["decidedAt"] = decisionTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            });

        DomainResult confirmResult = GovernedOperationAggregate.Handle(confirmCommand, m1State, confirmEnvelope);
        confirmResult.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationConfirmed confirmed = confirmResult.Events
            .OfType<MailboxEmailAssociationConfirmed>()
            .ShouldHaveSingleItem();
        confirmed.ProjectId.ShouldBe(ProjectB);
        confirmed.DerivationKernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);

        // Verify M0 AutoAssociated remains strictly M0-deterministic (rejects M1 kernel / Correction signal).
        ScoreMailboxMessageAssociation illegalM1Auto = scoreCommand with
        {
            Result = m1.Result with
            {
                ConfidenceScore = 0.90,
                ThresholdBand = AssociationThresholdBand.Auto,
                Outcome = AssociationScoringOutcome.AutoAssociated,
                ReasonCodes = [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            },
            Candidates = [m1.Candidates[0] with { ConfidenceScore = 0.90 }],
        };
        AssociationRoutingAudit illegalAudit = routingAudit with
        {
            ScoreDigest = AssociationRoutingAudit.Digest(illegalM1Auto),
            Reason = AssociationRoutingAudit.ReasonFor(illegalM1Auto.Result),
        };
        DomainResult illegalAutoResult = GovernedOperationAggregate.Handle(
            illegalM1Auto,
            null,
            scoreEnvelope with { Payload = JsonSerializer.SerializeToUtf8Bytes(illegalAudit.Bind(illegalM1Auto)) });
        illegalAutoResult.IsRejection.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeterministicAutoAssociatedWithDisabledOrReinforcingLearnedSignalsKeepsM0VerbatimAndPassesAggregateVerification(
        bool correctionEvidenceEnabled)
    {
        AssociationDeterministicSignal deterministicSignal = new(
            AssociationSignalClass.ExplicitProjectIdentifier,
            ProjectA,
            "ref:explicit-project",
            "fp-explicit-project",
            0.92,
            true);
        AssociationScoringInput input = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [deterministicSignal],
            [new ProjectAssociationCandidateEvidence(ProjectA, "Project Alpha", [deterministicSignal])],
            [],
            M1Thresholds,
            Now,
            CorrelationId,
            RequiredEvidence: [AssociationSignalClass.ExplicitProjectIdentifier]);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);

        CorrectionLearnedSignalRecord reinforcingSignal = ValidLearnedSignal(ProjectA, weight: 0.20);
        AssociationScoringComputation applied = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled,
            [reinforcingSignal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);

        applied.Result.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        applied.Result.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        applied.Result.ReasonCodes.ShouldBe(m0.Result.ReasonCodes);
        applied.Candidates.ShouldBe(m0.Candidates);
        applied.Candidates.Single().ConfidenceInputs.ShouldNotContain(static item => item.SignalClass == AssociationSignalClass.Correction);
        AssociationLearnedSignalProvenance eval = applied.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        eval.AppliedContribution.ShouldBe(0.0);
        eval.ReasonCode.ShouldBe(correctionEvidenceEnabled
            ? AssociationReasonCode.CorrectionLearnedSignalApplied
            : AssociationReasonCode.CorrectionLearnedSignalDisabled);

        ScoreMailboxMessageAssociation scoreCommand = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            applied.Signals,
            M1Thresholds,
            applied.Candidates,
            applied.Exclusions,
            applied.Result,
            applied.Result.KernelVersion);
        const string DeliveryId = "01ARZ3NDEKTSV4RRFFQ69G5FC1";
        AssociationRoutingAudit routingAudit = new(
            DeliveryId,
            DeliveryId,
            Tenant,
            "system-scorer",
            "system",
            "worker",
            CorrelationId,
            ExpectedRevision: 0,
            CaptureVersion: 1,
            CaptureDigest: new string('c', 64),
            PolicyDigest: new string('a', 64),
            RequiredEvidence: [AssociationSignalClass.ExplicitProjectIdentifier],
            ScoreDigest: AssociationRoutingAudit.Digest(scoreCommand),
            Reason: AssociationRoutingAudit.ReasonFor(applied.Result),
            Pending: false);
        CommandEnvelope envelope = new(
            DeliveryId,
            Tenant,
            ChatBotEventStore.DomainName,
            AssociationId,
            nameof(ScoreMailboxMessageAssociation),
            JsonSerializer.SerializeToUtf8Bytes(routingAudit.Bind(scoreCommand)),
            CorrelationId,
            null,
            "system-scorer",
            new Dictionary<string, string>
            {
                ["actorType"] = "system",
                ["surfaceOrigin"] = "worker",
            });

        DomainResult domainResult = GovernedOperationAggregate.Handle(scoreCommand, null, envelope);
        domainResult.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociatedToProject associated = domainResult.Events
            .ShouldHaveSingleItem()
            .ShouldBeOfType<MailboxEmailAssociatedToProject>();
        associated.DerivationKernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        associated.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
    }

    [Fact]
    public void MultipleLearnedSignalsForSameTargetAreDeduplicatedAndCappedCumulatively()
    {
        AssociationScoringInput input = ScoringInput(ProjectA, 0.50);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);

        CorrectionLearnedSignalRecord first = ValidLearnedSignal(ProjectA, weight: 0.15) with
        {
            SignalId = "sig-1",
            SourceCorrectionId = $"{AssociationId}:correction:3",
            EvidenceFingerprint = "fp-learned-1",
        };
        CorrectionLearnedSignalRecord duplicateCorrectionId = ValidLearnedSignal(ProjectA, weight: 0.15) with
        {
            SignalId = "sig-2",
            SourceCorrectionId = $"{AssociationId}:correction:3",
            EvidenceFingerprint = "fp-learned-2",
        };
        CorrectionLearnedSignalRecord duplicateFingerprint = ValidLearnedSignal(ProjectA, weight: 0.15) with
        {
            SignalId = "sig-3",
            SourceCorrectionId = $"{AssociationId}:correction:4",
            EvidenceFingerprint = "fp-learned-1",
        };
        CorrectionLearnedSignalRecord secondDistinct = ValidLearnedSignal(ProjectA, weight: 0.20) with
        {
            SignalId = "sig-4",
            SourceCorrectionId = $"{AssociationId}:correction:5",
            EvidenceFingerprint = "fp-learned-5",
        };
        CorrectionLearnedSignalRecord thirdExceedingCap = ValidLearnedSignal(ProjectA, weight: 0.20) with
        {
            SignalId = "sig-5",
            SourceCorrectionId = $"{AssociationId}:correction:6",
            EvidenceFingerprint = "fp-learned-6",
        };

        AssociationScoringComputation result = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            [first, duplicateCorrectionId, duplicateFingerprint, secondDistinct, thirdExceedingCap],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);

        AssociationCandidate candidate = result.Candidates.ShouldHaveSingleItem();
        // Base 0.50 + capped cumulative learned contribution 0.25 = 0.75 (duplicates skipped, third capped to 0).
        candidate.ConfidenceScore.ShouldBe(0.75);
        AssociationConfidenceInput[] learnedInputs = candidate.ConfidenceInputs
            .Where(static item => item.SignalClass == AssociationSignalClass.Correction)
            .ToArray();
        learnedInputs.Length.ShouldBe(2);
        learnedInputs.Sum(static item => item.Weight).ShouldBe(CorrectionLearnedSignalScorer.MaxLearnedContribution);
        candidate.EvidenceRefs.Select(static r => r.EvidenceReference).Distinct(StringComparer.Ordinal).Count()
            .ShouldBe(candidate.EvidenceRefs.Count);
        candidate.EvidenceRefs.Select(static r => r.EvidenceFingerprint).Distinct(StringComparer.Ordinal).Count()
            .ShouldBe(candidate.EvidenceRefs.Count);
    }

    [Fact]
    public async Task ProjectionHandlerStripsUnsafeSourceThreadIdAndHasValidProvenanceRejectsUnsafeThread()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CorrectionLearnedSignalRecord unsafeThread = ValidLearnedSignal(ProjectA) with
        {
            SourceThreadId = "sender@example.invalid",
        };
        unsafeThread.HasValidProvenance().ShouldBeFalse();

        InMemoryAssociationProjectionStore projectionStore = new();
        InMemoryCorrectionLearnedSignalStore learnedSignalStore = new();
        AssociationProjectionHandler handler = new(projectionStore, new FixedClock(Now), learnedSignalStore: learnedSignalStore);

        PublishedAssociationEvent corrected = CorrectionEvent() with { SourceThreadId = unsafeThread.SourceThreadId };

        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(corrected).ShouldNotBeNull();
        (await handler.HandleAsync(notification, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        IReadOnlyList<CorrectionLearnedSignalRecord> stored = await learnedSignalStore
            .FindMatchingAsync(Tenant, "mailbox-001", "any-thread", token);
        CorrectionLearnedSignalRecord record = stored.ShouldHaveSingleItem();
        record.FeatureKind.ShouldBe("mailbox-source-correction");
        record.FeatureKey.ShouldBe("mailbox-001");
        record.SourceThreadId.ShouldBeNull();
        record.HasValidProvenance().ShouldBeTrue();
    }

    [Fact]
    public async Task ReadModelCorrectionLearnedSignalStorePersistsAndIsolatesByTenantAndMailbox()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FakeReadModelStore readModelStore = new();
        ReadModelCorrectionLearnedSignalStore store = new(readModelStore);

        CorrectionLearnedSignalRecord alpha = ValidLearnedSignal(ProjectA) with { SignalId = "sig-rm-alpha" };
        CorrectionLearnedSignalRecord beta = ValidLearnedSignal(ProjectB) with { SignalId = "sig-rm-beta", TenantId = OtherTenant };
        CorrectionLearnedSignalRecord mailboxWide = ValidLearnedSignal(ProjectB) with
        {
            SignalId = "sig-rm-mailbox",
            SourceThreadId = null,
            RecordedAtUtc = Now.AddMinutes(-10),
        };

        await store.RecordAsync(alpha, token);
        await store.RecordAsync(beta, token);
        await store.RecordAsync(mailboxWide, token);

        IReadOnlyList<CorrectionLearnedSignalRecord> alphaMatches = await store
            .FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token);
        alphaMatches.Select(static r => r.SignalId).ShouldBe(["sig-rm-mailbox", "sig-rm-alpha"]);

        IReadOnlyList<CorrectionLearnedSignalRecord> otherThread = await store
            .FindMatchingAsync(Tenant, "mailbox-001", "thread-other", token);
        otherThread.ShouldHaveSingleItem().SignalId.ShouldBe("sig-rm-mailbox");

        IReadOnlyList<CorrectionLearnedSignalRecord> betaMatches = await store
            .FindMatchingAsync(OtherTenant, "mailbox-001", "thread-001", token);
        betaMatches.ShouldHaveSingleItem().SignalId.ShouldBe("sig-rm-beta");
    }

    [Theory]
    [InlineData(AssociationReasonCode.ScorerError)]
    [InlineData(AssociationReasonCode.AuthorizationEvidenceUnavailable)]
    [InlineData(AssociationReasonCode.ExternalSenderParanoidFailClosed)]
    [InlineData(AssociationReasonCode.AuthenticityParanoidFailClosed)]
    [InlineData(AssociationReasonCode.ConflictingDeterministicEvidence)]
    public void FailClosedM0ReasonsWithLearnedSignalsPreserveFailClosedRedactUnauthorizedAndSkipNulls(
        AssociationReasonCode failClosedReason)
    {
        AssociationScoringInput input = failClosedReason switch
        {
            AssociationReasonCode.ScorerError => ScoringInput(ProjectA, 0.72) with { MalformedClaims = true },
            AssociationReasonCode.AuthorizationEvidenceUnavailable => ScoringInput(ProjectA, 0.72) with { DirectoryAvailable = false },
            AssociationReasonCode.ExternalSenderParanoidFailClosed => ScoringInput(ProjectA, 0.72) with
            {
                ExternalSender = new MailboxExternalSenderPosture(
                    true,
                    MailboxPartyResolutionState.ResolvedExternal,
                    null,
                    ["external-domain"]),
                StrictnessPolicy = new MailboxAuthenticityStrictnessPolicySnapshot(MailboxAuthenticityStrictness.Paranoid, "policy-strict-v1", "paranoid"),
            },
            AssociationReasonCode.AuthenticityParanoidFailClosed => ScoringInput(ProjectA, 0.72) with
            {
                Authenticity = new MailboxAuthenticityMetadata(
                    new MailboxAuthenticationResultSnapshot(
                        MailboxAuthenticationVerdictKind.Fail,
                        MailboxAuthenticationVerdictKind.Pass,
                        MailboxAuthenticationVerdictKind.Pass,
                        MailboxAuthenticationVerdictKind.Fail,
                        "spf-fail",
                        []),
                    new MailboxHeaderInspectionSnapshot(
                        [],
                        [],
                        MailboxHeaderValueState.Supplied,
                        MailboxHeaderValueState.NotSupplied,
                        MailboxHeaderValueState.NotSupplied,
                        MailboxHeaderValueState.NotSupplied,
                        [])),
                StrictnessPolicy = new MailboxAuthenticityStrictnessPolicySnapshot(MailboxAuthenticityStrictness.Paranoid, "policy-strict-v1", "paranoid"),
            },
            AssociationReasonCode.ConflictingDeterministicEvidence => ScoringInput(ProjectA, 0.72) with
            {
                PreparationFailure = AssociationReasonCode.ConflictingDeterministicEvidence,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(failClosedReason)),
        };

        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        m0.Result.ReasonCodes.ShouldContain(failClosedReason);

        CorrectionLearnedSignalRecord authorized = ValidLearnedSignal(ProjectA);
        CorrectionLearnedSignalRecord crossTenant = ValidLearnedSignal(ProjectA) with
        {
            SignalId = "sig-cross",
            TenantId = OtherTenant,
            SourceCorrectionId = "secret-other-tenant-correction",
            FeatureKey = "other-tenant-thread",
        };
        CorrectionLearnedSignalRecord[] signalsWithNull = [null!, authorized, crossTenant];

        AssociationScoringComputation applied = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            signalsWithNull,
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);

        applied.Result.Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        applied.Candidates.ShouldBeEmpty();
        applied.Result.ReasonCodes.ShouldContain(failClosedReason);
        applied.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalUnexplained);
        IReadOnlyList<AssociationLearnedSignalProvenance> evals = applied.Result.LearnedSignalEvaluations.ShouldNotBeNull();
        evals.Count.ShouldBe(2);
        evals.ShouldAllBe(static eval => eval.AppliedContribution == 0.0 && eval.ReasonCode == AssociationReasonCode.CorrectionLearnedSignalUnexplained);
        evals[0].SourceCorrectionId.ShouldBe(authorized.SourceCorrectionId);
        evals[1].SourceCorrectionId.ShouldBe("redacted");
        evals[1].FeatureKey.ShouldBe("redacted");
        evals[1].SourceAssociationId.ShouldBe(AssociationId);
        AssociationWorkflowId.TryParse(evals[1].SourceAssociationId, out _).ShouldBeTrue();
    }

    [Fact]
    public void LearnedOnlyCandidateRemovesNoAuthorizedCandidateAndPassesAggregateCommitValidation()
    {
        AssociationScoringInput emptyInput = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [],
            [],
            [],
            M1Thresholds,
            Now,
            CorrelationId,
            RequiredEvidence: []);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(emptyInput);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        m0.Result.ReasonCodes.ShouldContain(AssociationReasonCode.NoAuthorizedCandidate);

        CorrectionLearnedSignalRecord learnedSignal = ValidLearnedSignal(ProjectB, weight: 0.22);
        AssociationScoringComputation m1 = ApplyWithCalibration(
            m0,
            emptyInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [learnedSignal],
            new HashSet<string>(StringComparer.Ordinal) { ProjectB },
            Now);

        m1.Result.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        m1.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        m1.Result.ReasonCodes.ShouldNotContain(AssociationReasonCode.NoAuthorizedCandidate);
        m1.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalApplied);
        m1.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe(ProjectB);
        m1.Candidates[0].ConfidenceScore.ShouldBeLessThan(AssociationThresholdPolicySnapshot.DefaultM0.THigh);

        ScoreMailboxMessageAssociation scoreCommand = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            m1.Signals,
            M1Thresholds,
            m1.Candidates,
            m1.Exclusions,
            m1.Result,
            m1.Result.KernelVersion);
        const string DeliveryId = "01ARZ3NDEKTSV4RRFFQ69G5FD1";
        AssociationRoutingAudit audit = new(
            DeliveryId,
            DeliveryId,
            Tenant,
            "system-scorer",
            "system",
            "worker",
            CorrelationId,
            ExpectedRevision: 0,
            CaptureVersion: 1,
            CaptureDigest: new string('c', 64),
            PolicyDigest: new string('a', 64),
            RequiredEvidence: [],
            ScoreDigest: AssociationRoutingAudit.Digest(scoreCommand),
            Reason: AssociationRoutingAudit.ReasonFor(m1.Result),
            Pending: false);
        CommandEnvelope envelope = new(
            DeliveryId,
            Tenant,
            ChatBotEventStore.DomainName,
            AssociationId,
            nameof(ScoreMailboxMessageAssociation),
            JsonSerializer.SerializeToUtf8Bytes(audit.Bind(scoreCommand)),
            CorrelationId,
            null,
            "system-scorer",
            new Dictionary<string, string>
            {
                ["actorType"] = "system",
                ["surfaceOrigin"] = "worker",
            });

        DomainResult result = GovernedOperationAggregate.Handle(scoreCommand, null, envelope);
        result.IsSuccess.ShouldBeTrue();
        MailboxAssociationCandidatesGenerated generated = result.Events
            .ShouldHaveSingleItem()
            .ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        generated.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe(ProjectB);

        DomainResult Commit(ScoreMailboxMessageAssociation command)
        {
            var proof = audit with
            {
                ScoreDigest = AssociationRoutingAudit.Digest(command),
                Reason = AssociationRoutingAudit.ReasonFor(command.Result!),
            };
            return GovernedOperationAggregate.Handle(command, null,
                envelope with { Payload = JsonSerializer.SerializeToUtf8Bytes(proof.Bind(command)) });
        }

        var evaluation = m1.Result.LearnedSignalEvaluations!.Single();
        var candidate = generated.Candidates.Single();
        foreach (var invalid in new[]
        {
            scoreCommand with { Result = m1.Result with { LearnedSignalEvaluations = [null!] } },
            scoreCommand with { Result = m1.Result with { LearnedSignalEvaluations = [evaluation with { TargetProjectId = ProjectA }] } },
            scoreCommand with { Result = m1.Result with { LearnedSignalEvaluations = [evaluation with { FeatureKey = "personal@example.test" }] } },
            scoreCommand with { Result = m1.Result with { LearnedSignalEvaluations = [evaluation, evaluation] } },
            scoreCommand with { Candidates = [candidate with { RequiredEvidenceComplete = true }] },
            scoreCommand with { Candidates = [candidate with { ConfidenceInputs = [null!] }] },
            scoreCommand with { Candidates = [candidate with { ConfidenceInputs = [candidate.ConfidenceInputs[0] with { LearnedProvenance = null }] }] },
        })
        {
            Commit(invalid).IsRejection.ShouldBeTrue();
        }

        var unqualified = CorrectionLearnedSignalScorer.Apply(m0, emptyInput, Tenant, true, [learnedSignal],
            new HashSet<string> { ProjectB }, Now);
        var fallback = Commit(scoreCommand with { Candidates = [], Result = unqualified.Result });
        var failed = fallback.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        failed.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem().ReasonCode
            .ShouldBe(AssociationReasonCode.CorrectionLearnedSignalUncalibrated);
        var published = JsonSerializer.Deserialize<PublishedAssociationEvent>(
            JsonSerializer.Serialize(failed, JsonSerializerOptions.Web), JsonSerializerOptions.Web).ShouldNotBeNull() with
        {
            Domain = ChatBotEventStore.DomainName, AggregateId = AssociationId, SequenceNumber = failed.SourceVersion,
            EventTypeName = AssociationProjectionTranslator.FailedClosedEventType,
        };
        AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull()
            .LearnedSignalEvaluations.ShouldBe(failed.LearnedSignalEvaluations);
        AssociationProjectionTranslator.TryCreateNotification(published with { LearnedSignalEvaluations = [null!] }).ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeterministicConflictOutsideAutoAssociatedFailsClosedUnderDefaultAndExplicitRequiredEvidence(bool useExplicitRequiredEvidence)
    {
        AssociationDeterministicSignal deterministicSignal = new(
            AssociationSignalClass.ConversationThreadIdentifier,
            ProjectA,
            "ref:thread-a",
            "fp-thread-a",
            0.72,
            RequiredForAutoAssociation: useExplicitRequiredEvidence);
        AssociationScoringInput input = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [deterministicSignal],
            [new ProjectAssociationCandidateEvidence(ProjectA, "Project Alpha", [deterministicSignal])],
            [],
            M1Thresholds,
            Now,
            CorrelationId,
            RequiredEvidence: useExplicitRequiredEvidence ? [AssociationSignalClass.ConversationThreadIdentifier] : []);
        AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
        m0.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        m0.Candidates.ShouldHaveSingleItem().RequiredEvidenceComplete.ShouldBeTrue();

        CorrectionLearnedSignalRecord conflicting = ValidLearnedSignal(ProjectB);
        AssociationScoringComputation m1 = ApplyWithCalibration(
            m0,
            input,
            Tenant,
            correctionEvidenceEnabled: true,
            [conflicting],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA, ProjectB },
            Now);

        m1.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        m1.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
        m1.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe(ProjectA);
        AssociationLearnedSignalProvenance eval = m1.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        eval.AppliedContribution.ShouldBe(0.0);
        eval.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
    }

    [Fact]
    public void ZeroContributionNoOpAllNullSignalsAndAutoConflictPreScanRespectM1InvariantsAndReasonPrecedence()
    {
        // (1) All-null learnedSignals on non-AutoAssociated M0 must preserve M0 verbatim (no M1 kernel upgrade).
        AssociationScoringInput reviewInput = ScoringInput(ProjectA, 0.72);
        AssociationScoringComputation m0Review = DeterministicAssociationScorer.Score(reviewInput);
        AssociationScoringComputation allNullResult = ApplyWithCalibration(
            m0Review,
            reviewInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [null!],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);
        allNullResult.Result.KernelVersion.ShouldBe(m0Review.Result.KernelVersion);
        allNullResult.Result.LearnedSignalEvaluations.ShouldBeNull();

        // Disabled path with null elements and cross-tenant signal must not throw and must redact unauthorized metadata.
        CorrectionLearnedSignalRecord crossTenant = ValidLearnedSignal(ProjectB) with
        {
            TenantId = OtherTenant,
            SourceCorrectionId = "leak-id",
            FeatureKey = "leak-key",
        };
        AssociationScoringComputation disabledWithNull = ApplyWithCalibration(
            m0Review,
            reviewInput,
            Tenant,
            correctionEvidenceEnabled: false,
            [null!, crossTenant],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);
        AssociationLearnedSignalProvenance disabledEval = disabledWithNull.Result.LearnedSignalEvaluations
            .ShouldNotBeNull()
            .ShouldHaveSingleItem();
        disabledEval.SourceCorrectionId.ShouldBe("redacted");
        disabledEval.FeatureKey.ShouldBe("redacted");
        disabledEval.SourceAssociationId.ShouldBe(AssociationId);

        // (2) 0.0 contribution no-op (baseScore already at T_high - 0.01 ceiling = 0.89 for DefaultM0 T_high=0.90)
        //     must NOT emit CorrectionLearnedSignalApplied in ReasonCodes or bump KernelVersion to M1.
        AssociationScoringInput ceilingInput = ScoringInput(ProjectA, 0.89);
        AssociationScoringComputation m0Ceiling = DeterministicAssociationScorer.Score(ceilingInput);
        m0Ceiling.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        AssociationScoringComputation noOpResult = ApplyWithCalibration(
            m0Ceiling,
            ceilingInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [ValidLearnedSignal(ProjectA, weight: 0.20)],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA },
            Now);
        noOpResult.Result.KernelVersion.ShouldBe(m0Ceiling.Result.KernelVersion);
        noOpResult.Result.ReasonCodes.ShouldNotContain(AssociationReasonCode.CorrectionLearnedSignalApplied);
        noOpResult.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem().AppliedContribution.ShouldBe(0.0);

        // (3) AutoAssociated with [sameProjectSignal, conflictingProjectSignal]: pre-scan detects conflict before
        //     same-project evaluation, downgrades to CandidatesGenerated without emitting CorrectionLearnedSignalApplied.
        AssociationScoringInput autoInput = ScoringInput(ProjectA, 0.92);
        AssociationScoringComputation m0Auto = DeterministicAssociationScorer.Score(autoInput);
        m0Auto.Result.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        CorrectionLearnedSignalRecord sameProject = ValidLearnedSignal(ProjectA) with { SignalId = "sig-same", EvidenceFingerprint = "fp-same" };
        CorrectionLearnedSignalRecord conflicting = ValidLearnedSignal(ProjectB) with { SignalId = "sig-conflict", EvidenceFingerprint = "fp-conflict" };
        AssociationScoringComputation conflictResult = ApplyWithCalibration(
            m0Auto,
            autoInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [sameProject, conflicting],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA, ProjectB },
            Now);
        conflictResult.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        conflictResult.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        conflictResult.Result.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
        conflictResult.Result.ReasonCodes.ShouldNotContain(AssociationReasonCode.CorrectionLearnedSignalApplied);

        // (4) Candidate re-ranking and MergeReasons preserve DeterministicAssociationScorer.ReasonPrecedence.
        AssociationDeterministicSignal threadA = new(AssociationSignalClass.ConversationThreadIdentifier, ProjectA, "ref:thread-a", "fp-thread-a", 0.55, false);
        AssociationDeterministicSignal ruleB = new(AssociationSignalClass.MailboxRoutingRule, ProjectB, "ref:rule-b", "fp-rule-b", 0.70, false);
        AssociationScoringInput tieInput = new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [threadA, ruleB],
            [
                new ProjectAssociationCandidateEvidence(ProjectA, "Alpha", [threadA]),
                new ProjectAssociationCandidateEvidence(ProjectB, "Beta", [ruleB]),
            ],
            [],
            M1Thresholds,
            Now,
            CorrelationId,
            RequiredEvidence: []);
        AssociationScoringComputation m0Tie = DeterministicAssociationScorer.Score(tieInput);
        // Boost ProjectA from 0.55 + 0.15 = 0.70 to tie with ProjectB (0.70, MailboxRoutingRule).
        // MailboxRoutingRule (precedence 1) must beat ConversationThreadIdentifier (precedence 2) despite ProjectA < ProjectB lexicographically!
        AssociationScoringComputation m1Tie = ApplyWithCalibration(
            m0Tie,
            tieInput,
            Tenant,
            correctionEvidenceEnabled: true,
            [ValidLearnedSignal(ProjectA, weight: 0.15)],
            new HashSet<string>(StringComparer.Ordinal) { ProjectA, ProjectB },
            Now);
        m1Tie.Candidates.Count.ShouldBe(2);
        m1Tie.Candidates[0].ProjectId.ShouldBe(ProjectB);
        m1Tie.Candidates[1].ProjectId.ShouldBe(ProjectA);
        m1Tie.Result.ReasonCodes.ShouldBe(DeterministicAssociationScorer.DistinctReasons(m1Tie.Result.ReasonCodes));
    }

    [Fact]
    public async Task HasValidProvenanceAndStoresEnforceTokenBoundsImmutabilityAndBoundedO1Reads()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CorrectionLearnedSignalRecord baseline = ValidLearnedSignal(ProjectA);
        baseline.HasValidProvenance().ShouldBeTrue();

        (baseline with { CalibrationRunReference = "bad@run" }).HasValidProvenance().ShouldBeFalse();
        (baseline with { CalibrationRunReference = new string('a', 161) }).HasValidProvenance().ShouldBeFalse();
        (baseline with { PriorProjectId = $"{OtherTenant}:project-999" }).HasValidProvenance().ShouldBeFalse();
        (baseline with { SourceAssociationId = "not-a-ulid" }).HasValidProvenance().ShouldBeFalse();
        (baseline with { FeatureKind = new string('f', 121) }).HasValidProvenance().ShouldBeFalse();
        (baseline with { WeightClass = new string('w', 121) }).HasValidProvenance().ShouldBeFalse();
        (baseline with { EvidenceFingerprint = new string('e', 129) }).HasValidProvenance().ShouldBeFalse();
        (baseline with { AuthorizationEvidenceRef = "user@example.test" }).HasValidProvenance().ShouldBeFalse();

        // Immutability & validation in InMemoryCorrectionLearnedSignalStore.
        InMemoryCorrectionLearnedSignalStore inMemory = new();
        await Should.ThrowAsync<ArgumentException>(() => inMemory.RecordAsync(baseline with { DatasetVersion = "" }, token).AsTask());
        await Should.ThrowAsync<ArgumentException>(() => inMemory.RecordAsync(baseline with { SourceMailboxId = "" }, token).AsTask());
        await inMemory.RecordAsync(baseline, token);
        await inMemory.RecordAsync(baseline with { Weight = 0.99 }, token);
        (await inMemory.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token))
            .ShouldHaveSingleItem().Weight.ShouldBe(baseline.Weight);

        // Immutability, bounded mailbox index (MaxMailboxIndexEntries), and O(1) single read in ReadModelCorrectionLearnedSignalStore.
        FakeReadModelStore readModel = new();
        ReadModelCorrectionLearnedSignalStore persistent = new(readModel);
        await Should.ThrowAsync<ArgumentException>(() => persistent.RecordAsync(baseline with { DatasetVersion = "" }, token).AsTask());
        await persistent.RecordAsync(baseline, token);
        await persistent.RecordAsync(baseline with { Weight = 0.99 }, token);
        (await persistent.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token))
            .ShouldHaveSingleItem().Weight.ShouldBe(baseline.Weight);

        for (int i = 0; i < ReadModelCorrectionLearnedSignalStore.MaxMailboxIndexEntries + 10; i++)
        {
            await persistent.RecordAsync(
                baseline with
                {
                    SignalId = $"sig-bounded-{i:D3}",
                    SourceCorrectionId = $"{AssociationId}:correction:{100 + i}",
                    EvidenceFingerprint = $"fp-bounded-{i:D3}",
                    RecordedAtUtc = Now.AddMinutes(-100 + i),
                    ExpiresAtUtc = Now.AddDays(30),
                },
                token);
        }

        int readsBefore = readModel.GetCount;
        IReadOnlyList<CorrectionLearnedSignalRecord> bounded = await persistent
            .FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token);
        bounded.Count.ShouldBe(ReadModelCorrectionLearnedSignalStore.MaxMailboxIndexEntries);
        (readModel.GetCount - readsBefore).ShouldBe(1);
    }

    private sealed class FakeReadModelStore : IReadModelStore
    {
        private readonly ConcurrentDictionary<string, (string Json, string ETag)> _entries = new(StringComparer.Ordinal);
        private int _version;
        private int _getCount;

        internal int GetCount => Volatile.Read(ref _getCount);

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _getCount);
            if (!_entries.TryGetValue($"{storeName}:{key}", out (string Json, string ETag) entry))
            {
                return Task.FromResult(new ReadModelEntry<TValue>(null, null));
            }

            TValue? value = JsonSerializer.Deserialize<TValue>(entry.Json, JsonSerializerOptions.Web);
            return Task.FromResult(new ReadModelEntry<TValue>(value, entry.ETag));
        }

        public Task<ReadModelEntry<TValue>> GetCompactedAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
            => GetAsync<TValue>(storeName, key, cancellationToken);

        public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
            where TValue : class
            => throw new NotSupportedException("ReadModelWritePolicy must use optimistic TrySaveAsync.");

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            string composite = $"{storeName}:{key}";
            string expected = etag ?? string.Empty;
            string currentEtag = _entries.TryGetValue(composite, out (string Json, string ETag) existing) ? existing.ETag : string.Empty;
            if (!string.Equals(currentEtag, expected, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            string nextEtag = Interlocked.Increment(ref _version).ToString(CultureInfo.InvariantCulture);
            _entries[composite] = (JsonSerializer.Serialize(value, JsonSerializerOptions.Web), nextEtag);
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task NarrowingADecisionDropsAlternativeProvenanceAndPreservesAuthorizedSparseReads()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new FixedClock(Now));
        var input = ScoringInput(ProjectA, 0.72);
        var scored = ApplyWithCalibration(DeterministicAssociationScorer.Score(input), input, Tenant, true,
            [ValidLearnedSignal(ProjectB)], new HashSet<string> { ProjectA, ProjectB }, Now);
        var evaluation = scored.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        evaluation.TargetProjectId.ShouldBe(ProjectB);
        var hidden = CorrectionLearnedSignalScorer.ForAuthorizedScope([evaluation], AssociationId, M1Thresholds.PolicyVersion,
            new HashSet<string> { ProjectA }).ShouldNotBeNull().ShouldHaveSingleItem();
        hidden.SourceCorrectionId.ShouldBe("redacted");
        hidden.TargetProjectId.ShouldBeNull();
        hidden.AuthorizationEvidenceRef.ShouldBe("redacted");
        hidden.ReasonCode.ShouldBe(evaluation.ReasonCode);

        var correction = AssociationProjectionTranslator.TryCreateNotification(CorrectionEvent()).ShouldNotBeNull();
        var before = correction with
        {
            SourceVersion = 1, CorrectionId = null, WorkflowInstanceId = null, PropagationStatus = null,
            CorrectionProgress = null, PropagationGeneration = null, OperationId = null,
            LifecycleState = LifecycleState.NeedsReview, IsCorrectedContextStale = false,
            CorrectedProjectId = null, PriorProjectId = null, CorrectionKind = null, ProjectId = null,
            DecisionEnvelopeId = null, CorrectionEvidenceEnabled = false, LearnedSignalEvaluations = [evaluation],
        };
        await handler.HandleAsync(before, token);
        await handler.HandleAsync(before with { SourceVersion = 2, LearnedSignalEvaluations = null }, token);
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().LearnedSignalEvaluations
            .ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(evaluation);
        await handler.HandleAsync(correction, token);
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().LearnedSignalEvaluations.ShouldBeNull();
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("other-policy")]
    [InlineData("other-snapshot")]
    [InlineData("other-run")]
    [InlineData("other-kernel")]
    public void UnverifiedCalibrationCannotBoostScoresOrOverrideDeterministicAutoAssociation(string fault)
    {
        EffectiveAssociationPolicy current = new(M1Thresholds, [], []) { CorrectionEvidenceEnabled = true };
        AssociationCalibrationRun approved = ApprovedRun(current);
        AssociationCalibrationRun? proof = fault switch
        {
            "missing" => null,
            "expired" => approved with { ExpiresAtUtc = Now },
            "revoked" => approved with { Status = "invalidated" },
            "other-policy" => approved with { PolicyFingerprint = "unrelated" },
            "other-kernel" => approved with { ScorerVersion = DeterministicAssociationScorer.CurrentKernelVersion },
            _ => approved,
        };
        foreach (bool automatic in new[] { false, true })
        {
            AssociationScoringInput input = ScoringInput(ProjectA, automatic ? 0.95 : 0.72);
            AssociationScoringComputation m0 = DeterministicAssociationScorer.Score(input);
            var signal = ValidLearnedSignal(automatic ? ProjectB : ProjectA) with
            {
                PolicySnapshotVersion = fault == "other-snapshot" ? "obsolete" : M1Thresholds.PolicyVersion,
                CalibrationRunReference = fault == "other-run" ? "wrong-run" : approved.RunReference,
            };
            var result = CorrectionLearnedSignalScorer.Apply(m0, input, Tenant, true, [signal],
                new HashSet<string> { ProjectA, ProjectB }, Now, current, proof);
            result.Result.Outcome.ShouldBe(m0.Result.Outcome);
            result.Result.ConfidenceScore.ShouldBe(m0.Result.ConfidenceScore);
            var excluded = result.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
            excluded.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalUncalibrated);
            excluded.AppliedContribution.ShouldBe(0);
        }
    }

    [Fact]
    public void CorrectionTranslationRequiresBoundProofAndSafeEvidenceAndIgnoresPrematureLifecycle()
    {
        var published = CorrectionEvent() with { LifecycleState = LifecycleState.Corrected };
        published.ImpactManifest.ShouldNotBeNull();
        var accepted = AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull();
        accepted.CorrectionEvidenceEnabled.ShouldBeTrue();
        accepted.LifecycleState.ShouldBe(LifecycleState.Correcting);
        accepted.ResponsibleOwnerRole.ShouldBe("operations");
        accepted.SafeNextAction.ShouldBe("wait-for-propagation");
        var audit = published.DecisionAudit.ShouldNotBeNull();
        var historical = published with { ImpactManifest = null, DecisionAudit = audit with { ImpactManifestDigest = null } };
        AssociationProjectionTranslator.TryCreateNotification(historical).ShouldNotBeNull().ResponsibleOwnerRole.ShouldBe("project-owner");
        foreach (var invalid in new[]
        {
            published with { DecisionAudit = null },
            published with { ActorId = "different" },
            published with { ActorType = "service" },
            published with { CorrectedAt = audit.CheckedAt.AddSeconds(1) },
            published with { CorrelationId = IntakeId },
            published with { PayloadSourceVersion = 2 },
            published with { PayloadAssociationId = CorrelationId },
            published with { PolicySnapshotVersion = "another-policy" },
            published with { CorrectionEvidenceEnabled = false },
            published with { CorrectionId = "wrong" },
            published with { RedactionState = "none" },
            published with { RetentionClass = "other" },
            published with { DecisionAudit = audit with { NoteReference = "another-note" } },
            published with { DecisionAudit = audit with { ExpiresAt = audit.CheckedAt } },
            published with { DecisionAudit = audit with { PolicyDigest = "malformed" } },
            published with { DecisionAudit = audit with { CaptureDigest = "malformed" } },
            published with { DecisionAudit = audit with { InputDigest = "malformed" } },
            published with { DecisionAudit = audit with { InputDigest = new string('a', 64) } },
            published with { CorrectionRationale = "Changed rationale" },
            published with { EvidenceRefs = [published.EvidenceRefs![0] with { EvidenceFingerprint = "personal@example.test" }] },
            published with { EvidenceRefs = [published.EvidenceRefs![0] with { MatchedValueDisplayToken = "personal@example.test" }] },
        })
        {
            AssociationProjectionTranslator.TryCreateNotification(invalid).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData("opt-out")]
    [InlineData("retention")]
    [InlineData("redaction")]
    [InlineData("non-projectable")]
    public async Task IneligibleCorrectionsNeverCreateRecords(string reason)
    {
        var token = TestContext.Current.CancellationToken;
        var effects = new CorrectionEffectRecorder();
        var handler = new AssociationProjectionHandler(new InMemoryAssociationProjectionStore(), new FixedClock(Now),
            learnedSignalStore: effects);
        var correction = AssociationProjectionTranslator.TryCreateNotification(CorrectionEvent(reason != "opt-out")).ShouldNotBeNull();
        await handler.HandleAsync(reason switch
        {
            "retention" => correction with { RetentionClass = "other" },
            "redaction" => correction with { RedactionState = "raw" },
            "non-projectable" => correction with { ProjectId = null },
            _ => correction,
        }, token);
        (await effects.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldBeEmpty();
    }

    /// <summary>A temporarily unavailable proposal owner cannot suppress learned evidence.</summary>
    [Fact]
    public async Task FailedInvalidationStillPersistsLearnedSignalBeforeRedelivery()
    {
        var token = TestContext.Current.CancellationToken;
        var effects = new CorrectionEffectRecorder { FailInvalidation = true };
        var bytes = new FakeReadModelStore();
        var handler = new AssociationProjectionHandler(new InMemoryAssociationProjectionStore(), new FixedClock(Now),
            aiActionProposalInvalidationCoordinator: effects, learnedSignalStore: new ReadModelCorrectionLearnedSignalStore(bytes));
        var correction = AssociationProjectionTranslator.TryCreateNotification(CorrectionEvent()).ShouldNotBeNull();
        await Should.ThrowAsync<IOException>(() => handler.HandleAsync(correction, token));

        var reloaded = new ReadModelCorrectionLearnedSignalStore(bytes);
        (await reloaded.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldHaveSingleItem()
            .SourceCorrectionId.ShouldBe(correction.CorrectionId);
        effects.FailInvalidation = false;
        await handler.HandleAsync(correction, token);
        effects.Invalidations.ShouldHaveSingleItem().ShouldBe((correction.CorrectionId, 3L));
        (await reloaded.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("fan-out")]
    [InlineData("later-start")]
    [InlineData("later-generation")]
    [InlineData("failed-write")]
    public async Task RedeliveryRepairsOnlyOriginalCorrectionEffectsWithoutRegressingHead(string ordering)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var effects = new CorrectionEffectRecorder { FailNextWrite = ordering == "failed-write" };
        var handler = new AssociationProjectionHandler(store, new FixedClock(Now),
            aiActionProposalInvalidationCoordinator: effects, learnedSignalStore: effects);
        var correction = AssociationProjectionTranslator.TryCreateNotification(CorrectionEvent()).ShouldNotBeNull();
        if (effects.FailNextWrite)
        {
            await Should.ThrowAsync<IOException>(() => handler.HandleAsync(correction, token));
        }
        else
        {
            await handler.HandleAsync(correction, runSideEffects: false, token);
            effects.Invalidations.ShouldBeEmpty();
        }
        if (ordering == "later-start")
        {
            await handler.HandleAsync(correction with
            {
                SourceVersion = 4,
                PropagationStatus = CorrectionPropagationStatuses.Correcting,
                PropagationGeneration = 3,
                DecisionEnvelopeId = null,
            }, runSideEffects: false, token);
        }
        else if (ordering == "later-generation")
        {
            await handler.HandleAsync(correction with
            {
                SourceVersion = 8, CorrectionId = $"{AssociationId}:correction:8", DecisionEnvelopeId = CorrelationId,
                PriorProjectId = ProjectB, CorrectedProjectId = ProjectA, ProjectId = ProjectA, CorrectionEvidenceEnabled = false,
            }, runSideEffects: false, token);
        }

        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        (await effects.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldBeEmpty();
        for (int i = 0; i < 2; ++i)
        {
            (await handler.HandleAsync(correction, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        }

        var recovered = (await effects.FindMatchingAsync(Tenant, "mailbox-001", "thread-001", token)).ShouldHaveSingleItem();
        recovered.SourceCorrectionId.ShouldBe(correction.CorrectionId);
        recovered.TargetProjectId.ShouldBe(ProjectB);
        recovered.RecordedAtUtc.ShouldBe(correction.CorrectedAt!.Value);
        effects.Invalidations.ShouldHaveSingleItem().ShouldBe((correction.CorrectionId, 3L));
        var after = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        after.SourceVersion.ShouldBe(before.SourceVersion);
        after.CorrectionEvidenceEnabled.ShouldBe(before.CorrectionEvidenceEnabled);
        after.CorrectionId.ShouldBe(before.CorrectionId);
    }

    [Fact]
    public void LearnedSignalStoreRegistrationUsesTheEventStoreReadModelInDaprMode()
    {
        ServiceCollection services = new();
        services.AddChatBotCommandGateway();
        Type? Registered() => services.Where(descriptor => descriptor.ServiceType == typeof(ICorrectionLearnedSignalStore))
            .ShouldHaveSingleItem().ImplementationType;
        Registered().ShouldBe(typeof(InMemoryCorrectionLearnedSignalStore));
        services.AddChatBotDaprStateStores();
        Registered().ShouldBe(typeof(ReadModelCorrectionLearnedSignalStore));
    }

    private static readonly AssociationThresholdPolicySnapshot M1Thresholds = AssociationThresholdPolicySnapshot.DefaultM0 with
    {
        PolicyVersion = "policy-m1-2026-06",
        EvaluationRunReference = "eval-run-m1-2026-06",
    };

    private static PublishedAssociationEvent CorrectionEvent(bool enabled = true)
    {
        var correction = AssociationAggregateTests.CorrectionWithProgressAndNote("start")[2];
        var published = JsonSerializer.Deserialize<PublishedAssociationEvent>(correction.Payload, JsonSerializerOptions.Web).ShouldNotBeNull();
        return published with
        {
            EventTypeName = correction.EventTypeName,
            Domain = ChatBotEventStore.DomainName,
            SequenceNumber = correction.SequenceNumber,
            AggregateId = AssociationId,
            SourceMailboxId = "mailbox-001",
            SourceThreadId = "thread-001",
            PolicySnapshotVersion = M1Thresholds.PolicyVersion,
            CorrectionEvidenceEnabled = enabled,
            DecisionAudit = published.DecisionAudit! with
            {
                CorrectionEvidenceEnabled = enabled,
                CorrectionPolicyVersion = M1Thresholds.PolicyVersion,
            },
        };
    }

    private static AssociationScoringComputation ApplyWithCalibration(
        AssociationScoringComputation deterministic, AssociationScoringInput input, string tenantId,
        bool correctionEvidenceEnabled, IReadOnlyList<CorrectionLearnedSignalRecord>? learnedSignals,
        IReadOnlySet<string>? authorizedProjectIds, DateTimeOffset now)
    {
        EffectiveAssociationPolicy current = new(input.ThresholdPolicy, [], input.RequiredEvidence ?? [])
        {
            CorrectionEvidenceEnabled = correctionEvidenceEnabled,
        };
        var run = ApprovedRun(current);
        return CorrectionLearnedSignalScorer.Apply(deterministic, input, tenantId, correctionEvidenceEnabled,
            learnedSignals, authorizedProjectIds, now, current, run);
    }

    private static AssociationCalibrationRun ApprovedRun(EffectiveAssociationPolicy current)
        => AssociationCalibrationRunFixture.Create(Tenant, M1Thresholds.EvaluationRunReference!,
            AssociationPolicyValues.EffectiveFingerprint(current), TenantPolicySchemaVersions.M1Preview,
            CorrectionLearnedSignalScorer.CurrentM1KernelVersion, Now);

    private static AssociationScoringInput ScoringInput(string projectId, double weight)
    {
        AssociationDeterministicSignal signal = new(
            AssociationSignalClass.ExplicitProjectIdentifier,
            projectId,
            "ref:explicit-project",
            "fp-explicit-project",
            weight,
            true);
        return new(
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            [signal],
            [new ProjectAssociationCandidateEvidence(projectId, "Project Alpha", [signal])],
            [],
            M1Thresholds,
            Now,
            CorrelationId);
    }

    private static CorrectionLearnedSignalRecord ValidLearnedSignal(string targetProjectId, double weight = 0.15)
        => new(
            "sig-corr-001",
            Tenant,
            targetProjectId,
            ProjectB == targetProjectId ? ProjectA : ProjectB,
            $"{AssociationId}:correction:3",
            AssociationId,
            "mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            M1Thresholds.PolicyVersion,
            $"auth-proof:{targetProjectId}",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-low",
            weight,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            "metadata_only",
            "prior-human-correction-reassignment",
            Now.AddDays(-1),
            Now.AddDays(30),
            "fp-learned-signal-001");

    private sealed record FixedClock(DateTimeOffset UtcNow) : ISystemClock;
}
