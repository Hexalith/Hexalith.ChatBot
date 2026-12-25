using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Tests.Governance.Policy;
using Hexalith.ChatBot.Server.Tests.Observability;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Shouldly;

using GeneratedCommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using GeneratedRequestSchemaVersion = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequestRequestSchemaVersion;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Stages;

public sealed class AssociationScoringOrchestratorTests(ITestOutputHelper output)
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAB";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string Tenant = "tenant-alpha";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset DetectedAt = new(2026, 5, 31, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ScoreAsyncShouldUseGatewayTenantDefaultPolicyClockAndAuthorizedCandidates()
    {
        RecordingProjectDirectory directory = new(EchoVerified);
        AssociationScoringOrchestrator orchestrator = Create(directory);

        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            Command(new AssociationThresholdPolicySnapshot(0.80, 0.50, "caller-policy", "caller-evaluation")),
            await AdmittedContextAsync(),
            TestContext.Current.CancellationToken);

        directory.Request.ShouldNotBeNull();
        directory.Request.TenantId.ShouldBe(Tenant);
        directory.Request.CorrelationId.ShouldBe(CorrelationId);
        directory.Request.SourceConversationId.ShouldBe("conversation-001");
        directory.Request.SourceThreadId.ShouldBe("thread-001");
        AssociationDeterministicSignal signal = directory.Request.Signals.ShouldHaveSingleItem();
        signal.ProjectId.ShouldBe("project-001");
        signal.EvidenceFingerprint.ShouldNotBe(Signal().EvidenceFingerprint);
        signal.EvidenceReference.ShouldStartWith("association-source:");
        signal.Weight.ShouldBe(0.90);
        signal.RequiredForAutoAssociation.ShouldBeFalse();

        scored.ThresholdPolicy.ShouldBe(AssociationThresholdPolicySnapshot.DefaultM0);
        scored.Candidates.ShouldNotBeNull().ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        scored.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Auto);
        scored.Result.ConfidenceScore.ShouldBe(0.9);
        scored.Result.DetectedAt.ShouldBe(DetectedAt);
        scored.Result.CorrelationId.ShouldBe(CorrelationId);
        scored.ScoringKernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
    }

    [Fact]
    public async Task ScoreAsyncDoesNotUseDefaultsWhenCurrentPolicyCannotBeVerified()
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: new AssociationPolicyResolution(false, null))
            .ScoreAsync(Command(AssociationThresholdPolicySnapshot.DefaultM0), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        directory.Request.ShouldBeNull();
        scored.ThresholdPolicy!.PolicyVersion.ShouldBe("association-policy-unavailable");
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.Result.RoutingReason.ShouldBe("association-policy-unavailable");
        scored.ScoringKernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        scored.DeterministicSignals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(MailboxRoutingRuleKind.SourceContext, "intake", true)]
    [InlineData(MailboxRoutingRuleKind.MailboxSource, "controlled-mailbox-001", true)]
    [InlineData(MailboxRoutingRuleKind.SourceContext, "some-other-context", false)]
    [InlineData(MailboxRoutingRuleKind.MailboxSource, "some-other-mailbox", false)]
    public async Task MailboxRuleRequiresExactSourceMatchAndCurrentApprovedPolicy(
        MailboxRoutingRuleKind kind, string selector, bool matches)
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue:
            [Rule(kind, selector), Rule(MailboxRoutingRuleKind.SourceContext, "another-context", "project-without-grant")]));
        ScoreMailboxMessageAssociation command = Command(null) with
        {
            DeterministicSignals = [Signal() with { SignalClass = AssociationSignalClass.MailboxRoutingRule }],
        };
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            command, await AdmittedContextAsync(command: command), TestContext.Current.CancellationToken);

        scored.ThresholdPolicy.ShouldNotBeNull().PolicyVersion.ShouldBe("approved-policy-v2");
        if (matches)
        {
            AssociationDeterministicSignal signal = directory.Request.ShouldNotBeNull().Signals.ShouldHaveSingleItem();
            signal.SignalClass.ShouldBe(AssociationSignalClass.MailboxRoutingRule);
            signal.ProjectId.ShouldBe("project-001");
            signal.EvidenceFingerprint.ShouldNotBe(command.DeterministicSignals[0].EvidenceFingerprint);
            scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        }
        else
        {
            directory.Request.ShouldBeNull();
            scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
            scored.DeterministicSignals.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task ExplicitProjectHintCannotContributeWithoutOwnerExtractionProof()
    {
        RecordingProjectDirectory directory = new(EchoVerified);
        ScoreMailboxMessageAssociation command = Command(null) with
        {
            DeterministicSignals = [Signal() with { SignalClass = AssociationSignalClass.ExplicitProjectIdentifier }],
        };
        ScoreMailboxMessageAssociation scored = await Create(directory).ScoreAsync(
            command, await AdmittedContextAsync(command: command), TestContext.Current.CancellationToken);

        directory.Request.ShouldBeNull();
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.DeterministicSignals.ShouldBeEmpty();
    }

    [Fact]
    public async Task ConfiguredRequiredEvidenceCannotBeSuppliedByCallerFlags()
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.AssociationRequiredEvidence,
            RequiredAssociationEvidenceValue: [AssociationSignalClass.MailboxRoutingRule, AssociationSignalClass.ConversationThreadIdentifier]));
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        scored.Candidates.ShouldNotBeNull().ShouldHaveSingleItem().RequiredEvidenceComplete.ShouldBeFalse();
        scored.Result.ReasonCodes.ShouldContain(AssociationReasonCode.MissingRequiredEvidence);
    }

    [Theory]
    [InlineData(0.60, AssociationThresholdBand.Ambiguous)]
    [InlineData(0.91, AssociationThresholdBand.FailClosed)]
    public async Task LowThresholdOnlyChangesPresentationForAnIdenticalNonAutomaticScore(double low, AssociationThresholdBand band)
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.95),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationTLow, NumberValue: low));
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            Command(new AssociationThresholdPolicySnapshot(0.80, 0.50, "forged-policy", "forged-run")),
            await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        scored.Result.ShouldNotBeNull().ConfidenceScore.ShouldBe(0.90);
        scored.Result.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        scored.Result.ThresholdBand.ShouldBe(band);
    }

    [Fact]
    public async Task RuleTargetWithoutCurrentProjectOwnerGrantCannotReachDirectory()
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue:
            [Rule(MailboxRoutingRuleKind.SourceContext, "intake", "project-without-grant")]));
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy,
            allows: request => request is not { Owner: "Projects", ResourceId: "project-without-grant" }).ScoreAsync(
            Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        directory.Request.ShouldBeNull();
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.Result.ReasonCodes.ShouldBe([AssociationReasonCode.AuthorizationEvidenceUnavailable]);
        scored.Candidates.ShouldNotBeNull().ShouldBeEmpty();
        JsonSerializer.Serialize(scored).ShouldNotContain("project-without-grant");
    }

    [Fact]
    public async Task RuleCanAssociateWithoutCallerNominationAndRetainsExactProjectGrant()
    {
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Transform = evidence => evidence.Request.Owner == "Projects"
                ? evidence with { ExpiresAt = DetectedAt.AddSeconds(1) } : evidence,
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue:
            [Rule(MailboxRoutingRuleKind.SourceContext, "intake")]));
        var orchestrator = new AssociationScoringOrchestrator(directory, clock,
            mailboxContext: MailboxAssociationProjectionTests.CurrentReader(), authorizer: authorizer,
            policyResolver: new(new ObservedPolicySource(policy), clock));
        ScoreMailboxMessageAssociation command = Command(null) with { DeterministicSignals = [] };
        CancellationToken token = TestContext.Current.CancellationToken;
        ChatBotAuthorityDecision admitted = await authorizer.AuthorizeAsync(TrustedAuthorityFixture.Context(Tenant),
            nameof(ScoreMailboxMessageAssociation), false, command, token);
        ChatBotAuthorityPrincipal principal = admitted.Principal.ShouldNotBeNull();
        owner.Requests.ShouldNotContain(static request => request.Owner == "Projects");

        var context = Context(principal);
        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(command, context, token);
        var capture = (await MailboxAssociationProjectionTests.CurrentReader().ReadScoringAsync(Tenant, command.IntakeId, CorrelationId, token)).Current.ShouldNotBeNull();
        var effective = context.ScoringPreparation!.Policy.ShouldNotBeNull();
        var rule = scored.DeterministicSignals.Single();
        AssociationScoringOrchestrator.MatchesCurrentSignals(capture, effective, [rule]).ShouldBeTrue();
        AssociationScoringOrchestrator.MatchesCurrentSignals(capture, effective, [rule with { EvidenceFingerprint = "changed" }]).ShouldBeFalse();
        AssociationScoringOrchestrator.MatchesCurrentSignals(capture, effective, [rule with { SignalClass = AssociationSignalClass.ExplicitProjectIdentifier }]).ShouldBeFalse();

        ChatBotOwnerAuthorityRequest project = owner.Requests.Where(static request => request.Owner == "Projects").ShouldHaveSingleItem();
        project.ResourceId.ShouldBe("project-001");
        project.RequireCurrent.ShouldBeTrue();
        directory.Request.ShouldNotBeNull().CheckConversationAmbiguity.ShouldBeTrue();
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        scored.DeterministicSignals.ShouldHaveSingleItem().SignalClass.ShouldBe(AssociationSignalClass.MailboxRoutingRule);
        principal.IsCurrent(DetectedAt.AddSeconds(2)).ShouldBeFalse();
    }

    [Fact]
    public async Task SameSourceContextInAnotherMailboxCannotBorrowAnApprovedRule()
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        MailboxRoutingRule rule = Rule(MailboxRoutingRuleKind.SourceContext, "intake");
        AssociationPolicyResolution policy = PolicyWithBindings([new(rule.RoutingRuleId, "another-mailbox", "intake")],
            new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: [rule]));
        ScoreMailboxMessageAssociation command = Command(null) with { DeterministicSignals = [] };

        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            command, await AdmittedContextAsync(command: command), TestContext.Current.CancellationToken);

        directory.Request.ShouldBeNull();
        scored.ThresholdPolicy.ShouldNotBeNull().PolicyVersion.ShouldBe("approved-policy-v2");
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.DeterministicSignals.ShouldBeEmpty();
    }

    [Fact]
    public async Task OwnerAmbiguityForcesReviewWithoutExposingUnrequestedProjects()
    {
        var directory = new RecordingProjectDirectory(request => EchoVerified(request) with { ConversationAmbiguous = true });
        ScoreMailboxMessageAssociation scored = await Create(directory).ScoreAsync(
            Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        scored.Result.ReasonCodes.ShouldContain(AssociationReasonCode.ConflictingDeterministicEvidence);
        scored.Result.ReasonCodes.ShouldNotContain(AssociationReasonCode.MultipleAuthorizedCandidates);
        scored.Candidates.ShouldNotBeNull().ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        scored.Exclusions.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public async Task ConflictingMatchesFromSourceAndMailboxSelectorsCannotAutoAssociate()
    {
        var directory = new RecordingProjectDirectory(EchoVerified);
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue:
        [
            Rule(MailboxRoutingRuleKind.SourceContext, "intake"),
            Rule(MailboxRoutingRuleKind.MailboxSource, "controlled-mailbox-001", "project-002"),
        ]));
        ScoreMailboxMessageAssociation command = Command(null) with
        {
            DeterministicSignals = [Signal(), Signal() with { ProjectId = "project-002" }],
        };
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            command, await AdmittedContextAsync(command: command), TestContext.Current.CancellationToken);

        directory.Request.ShouldBeNull();
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.Result.ReasonCodes.ShouldBe([AssociationReasonCode.ConflictingDeterministicEvidence]);
        scored.Candidates.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public async Task RuleWithoutCurrentProjectsResponseCannotBeBypassedByAnotherThreadMatch()
    {
        var directory = new RecordingProjectDirectory(request => EchoVerified(request with
        {
            Signals = [.. request.Signals.Where(static signal => signal.ProjectId == "project-002")],
        }));
        AssociationPolicyResolution policy = Policy(new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue:
            [Rule(MailboxRoutingRuleKind.SourceContext, "intake")]));
        ScoreMailboxMessageAssociation command = Command(null) with
        {
            DeterministicSignals = [Signal(), Signal() with { ProjectId = "project-002" }],
        };
        ScoreMailboxMessageAssociation scored = await Create(directory, policy: policy).ScoreAsync(
            command, await AdmittedContextAsync(command: command), TestContext.Current.CancellationToken);

        directory.Request.ShouldNotBeNull().Signals.ShouldContain(static signal => signal.SignalClass == AssociationSignalClass.MailboxRoutingRule);
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.Result.ReasonCodes.ShouldBe([AssociationReasonCode.AuthorizationEvidenceUnavailable]);
        scored.Candidates.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public async Task ScoreAsyncShouldFailClosedWhenAuthorizationEvidenceIsUnavailable()
    {
        AssociationExclusion exclusion = new(
            "project-001",
            AssociationExclusionState.Unavailable,
            AssociationReasonCode.AuthorizationEvidenceUnavailable,
            "mailbox:project-id",
            "hash-project");
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable([exclusion]));
        AssociationScoringOrchestrator orchestrator = Create(directory);

        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            Command(thresholdPolicy: AssociationThresholdPolicySnapshot.DefaultM0),
            await AdmittedContextAsync(),
            TestContext.Current.CancellationToken);

        scored.Candidates.ShouldNotBeNull().ShouldBeEmpty();
        scored.Exclusions.ShouldNotBeNull().ShouldBeEmpty();
        scored.DeterministicSignals.ShouldBeEmpty();
        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        scored.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        scored.Result.ConfidenceScore.ShouldBe(0.0);
        scored.Result.ReasonCodes.ShouldBe([AssociationReasonCode.AuthorizationEvidenceUnavailable]);
        scored.Result.DetectedAt.ShouldBe(DetectedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DependencyErrorsAndMalformedResultsBecomeEmptyMetadataOnlyReview(bool malformed)
    {
        var directory = new RecordingProjectDirectory(_ => malformed
            ? new ProjectDirectoryAssociationResult(true, null!, [])
            : throw new InvalidOperationException("private-lookup@example.test"));
        var score = await Create(directory).ScoreAsync(Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);
        score.Result!.Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        score.Result.ReasonCodes.ShouldBe([AssociationReasonCode.ScorerError]);
        score.Candidates.ShouldBeEmpty();
        score.DeterministicSignals.ShouldBeEmpty();
        JsonSerializer.Serialize(score).ShouldNotContain("private-lookup");
    }

    [Fact]
    public async Task CallerCancellationDuringCaptureCannotBecomePendingReview()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var directory = new RecordingProjectDirectory(EchoVerified);
        var context = await AdmittedContextAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => Create(directory, observeRead: caller.Cancel)
            .ScoreAsync(Command(null), context, caller.Token).AsTask());
        context.ScoringPreparation.ShouldBeNull();
        directory.Request.ShouldBeNull();
    }

    [Fact]
    public async Task ScoreAsyncShouldRecordAssociationLatencyOnceForTheBoundTenant()
    {
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable([]));
        RecordingChatBotMetrics metrics = new();
        AssociationScoringOrchestrator orchestrator = Create(directory, metrics);

        _ = await orchestrator.ScoreAsync(Command(thresholdPolicy: null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        (string operationClass, string tenantId, double milliseconds) = metrics.Latencies.ShouldHaveSingleItem();
        operationClass.ShouldBe(ChatBotOperationClasses.Association);
        tenantId.ShouldBe(Tenant);
        milliseconds.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task MissingStaleOrMismatchedCaptureContextNeverInvokesTheDirectory(bool present, bool mismatched, bool stale)
    {
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable([]));
        AssociationScoringOrchestrator orchestrator = Create(directory, present: present, stale: stale,
            allows: request => request.Operation == nameof(ScoreMailboxMessageAssociation));
        ScoreMailboxMessageAssociation command = Command(null);
        if (mismatched) { command = command with { SourceConversationId = "caller-selected-conversation" }; }
        ChatBotGatewayContext context = await AdmittedContextAsync();
        var unavailable = await Should.ThrowAsync<MailboxAssociationContextUnavailableException>(() => orchestrator.ScoreAsync(command, context, TestContext.Current.CancellationToken).AsTask());
        unavailable.AuthorizedStatus.ShouldBeNull();
        directory.Request.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationGrantAloneDoesNotReadIntakeAndAnExactIntakeGrantCanScore(bool exactIntakeGrant)
    {
        int sourceReads = 0;
        RecordingProjectDirectory directory = new(EchoVerified);
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request => request.Operation == nameof(ScoreMailboxMessageAssociation) &&
                (request.Owner != "ChatBot" || request.ResourceId == AssociationId || (exactIntakeGrant && request.ResourceId == IntakeId)),
            Transform = evidence => evidence.Request.ResourceId == IntakeId
                ? evidence with { ExpiresAt = clock.UtcNow.AddSeconds(5) } : evidence,
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ScoreMailboxMessageAssociation command = Command(null);
        CancellationToken token = TestContext.Current.CancellationToken;
        ChatBotAuthorityDecision admitted = await authorizer.AuthorizeAsync(TrustedAuthorityFixture.Context(Tenant), nameof(ScoreMailboxMessageAssociation),
            false, command, token);
        ChatBotAuthorityPrincipal principal = admitted.Principal.ShouldNotBeNull();
        owner.Requests.Where(static request => request.Owner == "ChatBot").ShouldHaveSingleItem().ResourceId.ShouldBe(AssociationId);

        AssociationScoringOrchestrator orchestrator = new(directory, clock,
            mailboxContext: MailboxAssociationProjectionTests.CurrentReader(observeRead: () => sourceReads++), authorizer: authorizer,
            policyResolver: new(new ObservedPolicySource(AssociationPolicyResolution.Missing), clock));
        if (exactIntakeGrant)
        {
            (await orchestrator.ScoreAsync(command, Context(principal), token)).Result!.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
            sourceReads.ShouldBe(1);
            directory.Request.ShouldNotBeNull();
            principal.IsCurrent(clock.UtcNow.AddSeconds(6)).ShouldBeFalse(); // Intake permission expires before the admission grant.
        }
        else
        {
            (await Should.ThrowAsync<MailboxAssociationContextUnavailableException>(
                () => orchestrator.ScoreAsync(command, Context(principal), token).AsTask())).AuthorizedStatus.ShouldBeNull();
            sourceReads.ShouldBe(0);
            directory.Request.ShouldBeNull();
        }

        owner.Requests.ShouldContain(static request => request.Owner == "ChatBot" && request.ResourceId == IntakeId &&
            request.Operation == nameof(ScoreMailboxMessageAssociation) && request.RequireCurrent);
    }

    [Fact]
    public async Task BlockedScoreCarriesTypedFreshnessOnlyWithASeparateCurrentHumanIntakeGrant()
    {
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable([]));
        var clock = new FixedClock();
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        AssociationScoringOrchestrator orchestrator = new(directory, clock, mailboxContext: MailboxAssociationProjectionTests.CurrentReader(stale: true), authorizer: authorizer);
        foreach (string actorClass in new[] { "human", "service" })
        {
            ChatBotGatewayContext context = await AdmittedContextAsync(actorClass);
            var unavailable = await Should.ThrowAsync<MailboxAssociationContextUnavailableException>(
                () => orchestrator.ScoreAsync(Command(null), context, TestContext.Current.CancellationToken).AsTask());
            if (actorClass == "human")
            {
                unavailable.AuthorizedStatus!.State.ShouldBe(MailboxAssociationContextState.Stale);
                unavailable.AuthorizedStatus.SourceVersion.ShouldBe(2);
                unavailable.AuthorizedStatus.NextSafeAction.ShouldBe(MailboxAssociationContextNextAction.WaitForProjection);
            }
            else
            {
                unavailable.AuthorizedStatus.ShouldBeNull();
            }
        }

        directory.Request.ShouldBeNull();
    }

    [Theory]
    [InlineData(AssociationExclusionState.TenantMismatch, AssociationReasonCode.AuthorizationEvidenceUnavailable)]
    [InlineData(AssociationExclusionState.Stale, AssociationReasonCode.NoAuthorizedCandidate)]
    [InlineData(AssociationExclusionState.Ambiguous, AssociationReasonCode.MultipleAuthorizedCandidates)]
    [InlineData(AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate)]
    public async Task ContradictoryOwnerExclusionCannotBeHiddenByAnEligibleCandidate(
        AssociationExclusionState state, AssociationReasonCode reason)
    {
        var directory = new RecordingProjectDirectory(request =>
        {
            var signal = request.Signals.Single();
            return EchoVerified(request) with { Exclusions = [new(signal.ProjectId, state, reason,
                signal.EvidenceReference, signal.EvidenceFingerprint)] };
        });
        var score = await Create(directory).ScoreAsync(Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);
        score.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.FailedClosed);
        score.Candidates.ShouldNotBeNull().ShouldBeEmpty();
        score.Exclusions.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public async Task CallerCancellationDuringOwnerRefreshCannotBecomePendingReview()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int reads = 0;
        var directory = new RecordingProjectDirectory(EchoVerified, () =>
        {
            if (++reads == 2) { caller.Cancel(); }
        });
        var context = await AdmittedContextAsync();
        var metrics = new RecordingChatBotMetrics();
        var score = await Create(directory, metrics).ScoreAsync(Command(null), context, caller.Token);
        metrics.Latencies.ShouldBeEmpty();
        score.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        var verify = context.ScoringPreparation.ShouldNotBeNull().VerifyOwnerAsync.ShouldNotBeNull();
        await Should.ThrowAsync<OperationCanceledException>(() => verify(_ => Task.CompletedTask, caller.Token));
        metrics.Latencies.ShouldHaveSingleItem().TenantId.ShouldBe(Tenant);
        reads.ShouldBe(2);
    }

    [Fact]
    public async Task ExcludedRowsCannotAffectPreparedPayload()
    {
        AssociationDeterministicSignal allowed = Signal();
        AssociationDeterministicSignal foreign = allowed with { ProjectId = "tenant-beta:project-002", Weight = double.NaN };
        AssociationDeterministicSignal unauthorized = allowed with { ProjectId = "project-002" };
        AssociationDeterministicSignal unrequested = allowed with { ProjectId = "project-003" };
        AssociationDeterministicSignal learned = allowed with { SignalClass = AssociationSignalClass.Correction, Weight = double.NaN };
        AssociationDeterministicSignal mismatched = allowed with { EvidenceFingerprint = "different-fingerprint", Weight = 1.0 };
        RecordingProjectDirectory clean = new(EchoVerified);
        RecordingProjectDirectory mixed = new(request => new ProjectDirectoryAssociationResult(true,
            [
                new(allowed.ProjectId, "Roadmap", [mismatched, unrequested, foreign, learned, ..request.Signals, ..request.Signals]),
                new(foreign.ProjectId, "Foreign", [foreign]),
                new(unauthorized.ProjectId, "Unauthorized", [unauthorized]),
                new(foreign.ProjectId, "Foreign", null!),
                new(unrequested.ProjectId, "Unrequested", null!),
                new(unrequested.ProjectId, "Unrequested", [unrequested]),
            ], [
                new(allowed.ProjectId, AssociationExclusionState.Stale, AssociationReasonCode.AuthorizationEvidenceUnavailable,
                    allowed.EvidenceReference, mismatched.EvidenceFingerprint),
                new(foreign.ProjectId, AssociationExclusionState.Stale, AssociationReasonCode.AuthorizationEvidenceUnavailable,
                    foreign.EvidenceReference, foreign.EvidenceFingerprint),
                new(unauthorized.ProjectId, AssociationExclusionState.Unauthorized, AssociationReasonCode.UnauthorizedCandidateSuppressed,
                    unauthorized.EvidenceReference, unauthorized.EvidenceFingerprint),
            ]));

        CancellationToken token = TestContext.Current.CancellationToken;
        ScoreMailboxMessageAssociation baseline = await Create(clean).ScoreAsync(Command(null), await AdmittedContextAsync(), token);
        var context = await AdmittedContextAsync();
        ScoreMailboxMessageAssociation score = await Create(mixed).ScoreAsync(Command(null) with
        {
            DeterministicSignals = [foreign, allowed, unauthorized, learned, allowed],
            ScoringKernelVersion = DeterministicAssociationScorer.LegacyKernelVersion,
        }, context, token);

        var verify = context.ScoringPreparation.ShouldNotBeNull().VerifyOwnerAsync.ShouldNotBeNull();
        (await verify(_ => Task.CompletedTask, token)).ShouldBe(true);
        mixed.Request.ShouldNotBeNull().Signals.ShouldHaveSingleItem().ShouldBe(clean.Request!.Signals[0]);
        JsonSerializer.Serialize(score).ShouldBe(JsonSerializer.Serialize(baseline));
        score.ScoringKernelVersion.ShouldBe("association-deterministic.kernel.m0.v3");
    }

    [Fact]
    public async Task LapsedOwnerEvidenceCannotExposeDirectoryCandidates()
    {
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Transform = evidence => evidence.Request.Owner == "Projects"
                ? evidence with { ExpiresAt = DetectedAt.AddSeconds(1) } : evidence,
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ScoreMailboxMessageAssociation command = Command(null);
        CancellationToken token = TestContext.Current.CancellationToken;
        ChatBotAuthorityDecision admitted = await authorizer.AuthorizeAsync(TrustedAuthorityFixture.Context(Tenant),
            nameof(ScoreMailboxMessageAssociation), false, command, token);
        var directory = new RecordingProjectDirectory(EchoVerified, () => clock.UtcNow = DetectedAt.AddSeconds(2));
        var orchestrator = new AssociationScoringOrchestrator(directory, clock,
            mailboxContext: MailboxAssociationProjectionTests.CurrentReader(), authorizer: authorizer,
            policyResolver: new(new ObservedPolicySource(AssociationPolicyResolution.Missing), clock));

        await Should.ThrowAsync<ChatBotAuthorityLapsedException>(() => orchestrator.ScoreAsync(
            command, Context(admitted.Principal.ShouldNotBeNull()), token).AsTask());
        directory.Request.ShouldNotBeNull();
    }

    [Fact]
    public async Task ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload()
    {
        AssociationDeterministicSignal first = Signal();
        AssociationDeterministicSignal second = first with
        {
            ProjectId = "project-002",
            EvidenceReference = "mailbox:thread", EvidenceFingerprint = "hash-thread",
        };
        ScoreMailboxMessageAssociation command = Command(null) with { DeterministicSignals = [first, second] };
        RecordingProjectDirectory directory = new(EchoVerified);
        RecordingChatBotMetrics metrics = new();
        AssociationScoringOrchestrator orchestrator = Create(directory, metrics);
        CancellationToken token = TestContext.Current.CancellationToken;

        for (int i = 0; i < 101; i++)
        {
            ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(command, await AdmittedContextAsync(command: command), token);
            scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
            scored.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Auto);
            scored.Candidates.ShouldNotBeNull().Count.ShouldBe(2);
        }

        double p95 = metrics.Latencies.Skip(1).Select(static sample => sample.Milliseconds).Order().ElementAt(94);
        output.WriteLine($"Association candidate generation p95 = {p95:F3} ms against 10000 ms, 100 warm sequential synthetic runs, two authorized Projects with equally scored owner thread evidence, in-memory intake and directory.");
        p95.ShouldBeLessThan(10_000);
    }

    private static ScoreMailboxMessageAssociation Command(AssociationThresholdPolicySnapshot? thresholdPolicy)
        => new(
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            [Signal()],
            thresholdPolicy,
            [],
            [],
            null,
            string.Empty);

    private static AssociationDeterministicSignal Signal()
        => new(
            AssociationSignalClass.ConversationThreadIdentifier,
            "project-001",
            "caller:source",
            "caller-fingerprint",
            1.0,
            RequiredForAutoAssociation: true);

    private static MailboxRoutingRule Rule(MailboxRoutingRuleKind kind, string selector, string project = "project-001")
        => new($"rule:{project}", kind, selector, project, 10, "association-routing");

    private static AssociationPolicyResolution Policy(params TenantPolicyValue[] overrides)
        => PolicyWithBindings(null, overrides);

    private static AssociationPolicyResolution PolicyWithBindings(IReadOnlyList<AssociationPolicyApprovedRuleBinding>? bindings,
        params TenantPolicyValue[] overrides)
    {
        TenantPolicyChangeSet values = new([.. TenantPolicySchema.DefaultM0Values.Where(value =>
            !overrides.Any(replacement => replacement.KnobId == value.KnobId)), .. overrides]);
        IReadOnlyList<MailboxRoutingRule> rules = overrides.SingleOrDefault(static value => value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules)
            ?.AssociationRulesValue ?? [];
        bindings ??= [.. rules.Select(static rule => new AssociationPolicyApprovedRuleBinding(rule.RoutingRuleId,
            rule.Kind == MailboxRoutingRuleKind.MailboxSource ? rule.SourceContext : "controlled-mailbox-001",
            rule.Kind == MailboxRoutingRuleKind.SourceContext ? rule.SourceContext : "intake"))];
        return AssociationPolicyFixture.Create(Tenant, "approved-policy-v2", DetectedAt, values, bindings,
            overrides.Any(value => value.KnobId == TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled && value.BoolValue == true)
                ? "eval-run-m1-2026-06" : null);
    }

    private static ProjectDirectoryAssociationResult EchoVerified(ProjectDirectoryAssociationRequest request)
        => new(true, [.. request.Signals.GroupBy(static signal => signal.ProjectId, StringComparer.Ordinal)
            .Select(static group => new ProjectAssociationCandidateEvidence(group.Key, "Roadmap", [.. group]))], []);

    private static async Task<ChatBotGatewayContext> AdmittedContextAsync(string actorClass = "human", ScoreMailboxMessageAssociation? command = null)
    {
        var clock = new FixedClock();
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        ChatBotAuthorityDecision admitted = await authorizer.AuthorizeAsync(TrustedAuthorityFixture.Context(Tenant, actorClass),
            nameof(ScoreMailboxMessageAssociation), false, command ?? Command(null), TestContext.Current.CancellationToken).ConfigureAwait(false);
        return Context(admitted.Principal.ShouldNotBeNull());
    }

    private static ChatBotGatewayContext Context(ChatBotAuthorityPrincipal principal)
    {
        ChatBotCommandSubmission submission = new(
            principal,
            new GeneratedCommandSubmissionRequest
            {
                CommandId = IntakeId,
                CommandType = nameof(ScoreMailboxMessageAssociation),
                Command = JsonDocument.Parse("{}").RootElement.Clone(),
                RequestSchemaVersion = GeneratedRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            ChatBotSurfaceOrigin.Mailbox);

        return new ChatBotGatewayContext(
            submission,
            new ChatBotAuthenticatedActor(principal.Context.SubjectId, principal),
            new ChatBotTenantBinding(Tenant));
    }

    private static AssociationScoringOrchestrator Create(RecordingProjectDirectory directory, IChatBotMetrics? metrics = null,
        bool present = true, bool stale = false, Func<ChatBotOwnerAuthorityRequest, bool>? allows = null, Action? observeRead = null,
        AssociationPolicyResolution? policy = null, ICorrectionLearnedSignalStore? learnedSignalStore = null)
    {
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        if (allows is not null) { owner.Allows = allows; }
        return new(directory, clock, metrics, MailboxAssociationProjectionTests.CurrentReader(present, stale, observeRead),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            policyResolver: new(new ObservedPolicySource(policy ?? AssociationPolicyResolution.Missing), clock),
            learnedSignalStore: learnedSignalStore,
            calibrationSource: policy?.Snapshot is { AssociationAudit.EvaluationRunReference: not null } snapshot
                ? new CurrentCalibrationSource(snapshot) : null);
    }

    [Fact]
    public async Task LearnedSignalTargetNotInInitialAuthorityIsAuthorizedViaRuleAuthorityCheckAndAutoAssociatedVerifyOwnerSucceeds()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryCorrectionLearnedSignalStore learnedStore = new();
        // Part 1: Deterministic AutoAssociated (rule -> project-001) + reinforcing learned signal -> VerifyOwnerAsync must succeed!
        await learnedStore.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-reinforce",
            Tenant,
            "project-001",
            "project-099",
            $"{AssociationId}:correction:3",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB1",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.15,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-reinforce"), token);

        AssociationPolicyResolution enabledRulePolicy = Policy(
            new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: [Rule(MailboxRoutingRuleKind.MailboxSource, "controlled-mailbox-001", "project-001")]),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true));
        RecordingProjectDirectory autoDirectory = new(EchoVerified);
        AssociationScoringOrchestrator autoOrchestrator = Create(autoDirectory, policy: enabledRulePolicy, learnedSignalStore: learnedStore);
        ScoreMailboxMessageAssociation emptySignalsCommand = Command(null) with { DeterministicSignals = [] };
        ChatBotGatewayContext autoContext = await AdmittedContextAsync("service", emptySignalsCommand);

        ScoreMailboxMessageAssociation autoScored = await autoOrchestrator.ScoreAsync(emptySignalsCommand, autoContext, token);
        autoScored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        autoScored.Result.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        autoScored.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        autoContext.ScoringPreparation.ShouldNotBeNull().VerifyOwnerAsync.ShouldNotBeNull();
        bool? verified = await autoContext.ScoringPreparation!.VerifyOwnerAsync!(_ => Task.CompletedTask, token);
        verified.ShouldBe(true);

        // Part 2: Learned target "project-009" is NOT in initial authority.HasProject (only authorized via HasAssociationRuleProjectAuthoritiesAsync).
        InMemoryCorrectionLearnedSignalStore extraTargetStore = new();
        await extraTargetStore.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-extra-target",
            Tenant,
            "project-009",
            "project-001",
            $"{AssociationId}:correction:4",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB2",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.20,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-extra-target"), token);

        AssociationPolicyResolution enabledNoRulePolicy = Policy(
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true));
        List<ChatBotOwnerAuthorityRequest> authorityChecks = [];
        RecordingProjectDirectory activeDirectory = new(EchoVerified);
        AssociationScoringOrchestrator extraOrchestrator = Create(
            activeDirectory,
            allows: req =>
            {
                authorityChecks.Add(req);
                return true;
            },
            policy: enabledNoRulePolicy,
            learnedSignalStore: extraTargetStore);
        ChatBotGatewayContext extraContext = await AdmittedContextAsync("service", emptySignalsCommand);

        ScoreMailboxMessageAssociation extraScored = await extraOrchestrator.ScoreAsync(emptySignalsCommand, extraContext, token);
        extraScored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        extraScored.Result.KernelVersion.ShouldBe(CorrectionLearnedSignalScorer.CurrentM1KernelVersion);
        extraScored.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-009");
        authorityChecks.ShouldContain(req => req.Owner == "Projects" && req.ResourceId == "project-009");
    }

    [Fact]
    public async Task DisabledPolicySkipsLearnedAuthorityRpcsAndIsolatesM0FromLearnedStoreExceptions()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryCorrectionLearnedSignalStore learnedStore = new();
        await learnedStore.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-disabled-extra",
            Tenant,
            "project-unseen-009",
            "project-001",
            $"{AssociationId}:correction:7",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB7",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.20,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-disabled-extra"), token);

        List<ChatBotOwnerAuthorityRequest> authorityChecks = [];
        RecordingProjectDirectory directory = new(EchoVerified);
        AssociationScoringOrchestrator disabledOrchestrator = Create(
            directory,
            allows: req =>
            {
                authorityChecks.Add(req);
                return true;
            },
            learnedSignalStore: learnedStore);
        ScoreMailboxMessageAssociation scored = await disabledOrchestrator.ScoreAsync(
            Command(null), await AdmittedContextAsync(), token);

        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        scored.Result.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        authorityChecks.ShouldNotContain(req => req.Owner == "Projects" && req.ResourceId == "project-unseen-009");

        // Throwing learned-signal store must not degrade M0 scoring when CorrectionEvidenceEnabled is false.
        AssociationScoringOrchestrator throwingStoreOrchestrator = Create(
            new RecordingProjectDirectory(EchoVerified),
            learnedSignalStore: new FaultingCorrectionLearnedSignalStore());
        ScoreMailboxMessageAssociation insulated = await throwingStoreOrchestrator.ScoreAsync(
            Command(null), await AdmittedContextAsync(), token);
        insulated.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        insulated.Result.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
    }

    /// <summary>A disabled learned store cannot exhaust the deterministic scoring budget.</summary>
    [Fact]
    public async Task DisabledPolicyPreservesAutomaticRoutingWhenTheLearnedStoreStallsAsync()
    {
        var baseline = await Create(new RecordingProjectDirectory(EchoVerified)).ScoreAsync(
            Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);
        var store = new FaultingCorrectionLearnedSignalStore(stall: true);
        AssociationScoringOrchestrator orchestrator = Create(new RecordingProjectDirectory(EchoVerified), learnedSignalStore: store);

        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            Command(null), await AdmittedContextAsync(), TestContext.Current.CancellationToken);

        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        scored.Result.KernelVersion.ShouldBe(DeterministicAssociationScorer.CurrentKernelVersion);
        scored.Candidates.ShouldNotBeNull().ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        var excluded = scored.Result.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        excluded.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalDisabled);
        excluded.TargetProjectId.ShouldBeNull();
        excluded.SourceCorrectionId.ShouldBe("redacted");
        excluded.AuthorizationEvidenceRef.ShouldBe("redacted");
        excluded.CalibrationRunReference.ShouldBeNull();
        excluded.RawWeight.ShouldBe(0.0);
        excluded.AppliedContribution.ShouldBe(0.0);
        store.LookupAttempted.ShouldBeFalse();

        var deterministic = scored with { Result = scored.Result with { LearnedSignalEvaluations = null } };
        JsonSerializer.Serialize(deterministic).ShouldBe(JsonSerializer.Serialize(baseline));
    }

    [Fact]
    public async Task LearnedAuthorityFallbackAndDirectoryVerificationExcludeUnauthorizedAndArchivedTargets()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryCorrectionLearnedSignalStore store = new();
        // Three learned targets not in initial authority:
        // - project-allowed-active: authorized by per-target fallback AND active in directory -> applied
        // - project-denied-auth: denied by authority -> CorrectionLearnedSignalUnauthorized (redacted)
        // - project-archived: authorized by authority BUT archived in directory -> CorrectionLearnedSignalUnauthorized (redacted)
        await store.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-allowed",
            Tenant,
            "project-allowed-active",
            "project-001",
            $"{AssociationId}:correction:10",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FC1",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.20,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-allowed"), token);
        await store.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-denied",
            Tenant,
            "project-denied-auth",
            "project-001",
            $"{AssociationId}:correction:11",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FC2",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.20,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-denied"), token);
        await store.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-archived",
            Tenant,
            "project-archived",
            "project-001",
            $"{AssociationId}:correction:12",
            AssociationId,
            "controlled-mailbox-001",
            "thread-001",
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            "approved-policy-v2",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FC3",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.20,
            "eval-run-m1-2026-06",
            IsCalibrated: true,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            DetectedAt.AddDays(-1),
            DetectedAt.AddDays(30),
            "fp-sig-archived"), token);

        AssociationPolicyResolution enabledPolicy = Policy(
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true));
        RecordingProjectDirectory directory = new(request =>
        {
            List<ProjectAssociationCandidateEvidence> candidates = [];
            List<AssociationExclusion> exclusions = [];
            foreach (IGrouping<string, AssociationDeterministicSignal> group in request.Signals.GroupBy(static s => s.ProjectId, StringComparer.Ordinal))
            {
                if (group.Key == "project-archived")
                {
                    AssociationDeterministicSignal first = group.First();
                    exclusions.Add(new AssociationExclusion(group.Key, AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate, first.EvidenceReference, first.EvidenceFingerprint));
                }
                else
                {
                    candidates.Add(new ProjectAssociationCandidateEvidence(group.Key, "Active", [.. group]));
                }
            }

            return new ProjectDirectoryAssociationResult(true, candidates, exclusions);
        });

        AssociationScoringOrchestrator orchestrator = Create(
            directory,
            allows: req => !(req.Owner == "Projects" && req.ResourceId == "project-denied-auth"),
            policy: enabledPolicy,
            learnedSignalStore: store);

        ScoreMailboxMessageAssociation emptyCommand = Command(null) with { DeterministicSignals = [] };
        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            emptyCommand, await AdmittedContextAsync("service", emptyCommand), token);

        scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        scored.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-allowed-active");
        IReadOnlyList<AssociationLearnedSignalProvenance> evals = scored.Result.LearnedSignalEvaluations.ShouldNotBeNull();
        evals.Count.ShouldBe(3);
        evals.Count(static e => e.ReasonCode == AssociationReasonCode.CorrectionLearnedSignalApplied && e.AppliedContribution > 0.0).ShouldBe(1);
        AssociationLearnedSignalProvenance[] denied = evals
            .Where(static e => e.ReasonCode == AssociationReasonCode.CorrectionLearnedSignalUnauthorized)
            .ToArray();
        denied.Length.ShouldBe(2);
        denied.ShouldAllBe(static e => e.AppliedContribution == 0.0 && e.SourceCorrectionId == "redacted" && e.FeatureKey == "redacted");
    }

    /// <summary>When M1 learned targets push routing scope past 32 Projects, paranoid M0 fail-closed reasons must not be replaced by AuthorizationEvidenceUnavailable.</summary>
    [Fact]
    public async Task LearnedScopeOverflowPreservesParanoidFailClosedReasonCodesAsync()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryCorrectionLearnedSignalStore store = new();
        for (int index = 1; index <= Hexalith.ChatBot.Server.Projections.AssociationRoutingScope.MaximumProjects + 2; index++)
        {
            await store.RecordAsync(new CorrectionLearnedSignalRecord(
                $"sig-overflow-{index:D2}",
                Tenant,
                $"project-overflow-{index:D2}",
                "project-001",
                $"{AssociationId}:correction:{index}",
                AssociationId,
                "controlled-mailbox-001",
                "thread-001",
                CorrectionLearnedSignalRecord.CurrentDatasetVersion,
                "approved-policy-v2",
                $"correction-decision:01ARZ3NDEKTSV4RRFFQ69G5F{index:D2}",
                "conversation-thread-correction",
                "thread-001",
                "bounded-m1-candidate",
                0.20,
                "eval-run-m1-2026-06",
                true,
                DeterministicAssociationScorer.MetadataOnlyRedactionState,
                "human-project-reassignment",
                DetectedAt.AddDays(-1),
                DetectedAt.AddDays(30),
                $"fp-overflow-{index:D2}"), token);
        }

        AssociationPolicyResolution enabledPolicy = Policy(
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true));
        RecordingProjectDirectory directory = new(new ProjectDirectoryAssociationResult(true, [], []));

        // Build a real captured intake with Paranoid authenticity strictness and an external unresolved sender.
        var paranoidCapture = new Hexalith.ChatBot.Server.Association.Intake.MailboxMessageIntakeCaptured(
            IntakeId,
            "provider",
            "source@example.invalid",
            "conversation-001",
            "thread-001",
            "controlled-mailbox-001",
            new MailboxParticipantIdentity("external@outside.invalid", null),
            [],
            DetectedAt,
            null,
            null,
            [],
            "UTC",
            "intake",
            "mail-provenance",
            "source-derivation",
            "metadata-only",
            "source-email",
            1,
            IntakeOutcomeState: MailboxIntakeOutcomeState.Captured,
            ExternalSender: new MailboxExternalSenderPosture(
                ExternalSender: true,
                MailboxPartyResolutionState.Unresolved,
                ResolvedPartyRef: null,
                ["external-sender:true", "party-resolution:unresolved"]),
            Authenticity: new MailboxAuthenticityMetadata(
                new MailboxAuthenticationResultSnapshot(
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.NotSupplied,
                    null,
                    []),
                new MailboxHeaderInspectionSnapshot(
                    [],
                    [],
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.Supplied,
                    []),
                new MailboxAuthenticityStrictnessPolicySnapshot(
                    MailboxAuthenticityStrictness.Paranoid,
                    "strictness-paranoid-v1",
                    "external-strict")));
        var capturedDto = new Hexalith.EventStore.Contracts.Projections.ProjectionEventDto(
            typeof(Hexalith.ChatBot.Server.Association.Intake.MailboxMessageIntakeCaptured).FullName!,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(paranoidCapture, System.Text.Json.JsonSerializerOptions.Web),
            "json",
            2,
            DetectedAt,
            CorrelationId,
            "01ARZ3NDEKTSV4RRFFQ69G5FB1");
        Hexalith.EventStore.Contracts.Projections.ProjectionEventDto[] intakeEvents =
        [
            new("fixture.initial", "{}"u8.ToArray(), "json", 1, DetectedAt, CorrelationId, "01ARZ3NDEKTSV4RRFFQ69G5FB0"),
            capturedDto,
        ];
        var binding = new Hexalith.ChatBot.Server.Projections.MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        var contextStore = new MailboxAssociationProjectionTestStore(binding)
        {
            Entry = new(Hexalith.ChatBot.Server.Projections.MailboxAssociationContextFold.Normalize(Tenant, IntakeId, capturedDto), "projection"),
        };
        var contextReader = new Hexalith.ChatBot.Server.Projections.MailboxAssociationContextReader(
            new([binding]),
            new(new MailboxAssociationProjectionTestSource(intakeEvents)),
            new(Microsoft.Extensions.Logging.Abstractions.NullLogger<Hexalith.ChatBot.Server.Projections.MailboxAssociationProjectionDiagnostics>.Instance),
            contextStore);

        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        AssociationScoringOrchestrator orchestrator = new(
            directory,
            clock,
            metrics: null,
            contextReader,
            TrustedAuthorityFixture.Authorizer(clock, owner),
            policyResolver: new(new ObservedPolicySource(enabledPolicy), clock),
            learnedSignalStore: store);

        ScoreMailboxMessageAssociation paranoidCommand = Command(null) with { DeterministicSignals = [] };
        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            paranoidCommand, await AdmittedContextAsync("service", paranoidCommand), token);

        scored.Result.ShouldNotBeNull();
        scored.Result.ReasonCodes.ShouldContain(AssociationReasonCode.ExternalSenderParanoidFailClosed);
        scored.Result.ReasonCodes.ShouldNotContain(AssociationReasonCode.AuthorizationEvidenceUnavailable);
    }

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DetectedAt;
    }

    private sealed class ObservedPolicySource(AssociationPolicyResolution resolution) : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            tenantId.ShouldBe(Tenant);
            return ValueTask.FromResult(resolution);
        }
    }

    private sealed class RecordingProjectDirectory(Func<ProjectDirectoryAssociationRequest, ProjectDirectoryAssociationResult> resolve, Action? onLookup = null) : IProjectDirectory
    {
        internal RecordingProjectDirectory(ProjectDirectoryAssociationResult result) : this(_ => result) { }

        public ProjectDirectoryAssociationRequest? Request { get; private set; }

        public ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
            ProjectDirectoryAssociationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            onLookup?.Invoke();
            return ValueTask.FromResult(resolve(request));
        }
    }
}
