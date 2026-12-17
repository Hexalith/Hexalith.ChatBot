using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Observability;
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
        RecordingProjectDirectory directory = new(new ProjectDirectoryAssociationResult(
            true,
            [new ProjectAssociationCandidateEvidence("project-001", "Roadmap", [Signal()])],
            []));
        AssociationScoringOrchestrator orchestrator = Create(directory);

        ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(
            Command(thresholdPolicy: null),
            await AdmittedContextAsync(),
            TestContext.Current.CancellationToken);

        directory.Request.ShouldNotBeNull();
        directory.Request.TenantId.ShouldBe(Tenant);
        directory.Request.CorrelationId.ShouldBe(CorrelationId);
        directory.Request.SourceConversationId.ShouldBe("conversation-001");
        directory.Request.SourceThreadId.ShouldBe("thread-001");
        directory.Request.Signals.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");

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
        RecordingProjectDirectory directory = new(new ProjectDirectoryAssociationResult(true,
            [new ProjectAssociationCandidateEvidence("project-001", "Roadmap", [Signal()])], []));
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
            mailboxContext: MailboxAssociationProjectionTests.CurrentReader(observeRead: () => sourceReads++), authorizer: authorizer);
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

    [Fact]
    public async Task ExcludedRowsCannotAffectPreparedPayload()
    {
        AssociationDeterministicSignal allowed = Signal();
        AssociationDeterministicSignal foreign = allowed with { ProjectId = "tenant-beta:project-002", Weight = double.NaN };
        AssociationDeterministicSignal unauthorized = allowed with { ProjectId = "project-002" };
        AssociationDeterministicSignal unrequested = allowed with { ProjectId = "project-003" };
        AssociationDeterministicSignal learned = allowed with { SignalClass = AssociationSignalClass.Correction, Weight = double.NaN };
        AssociationDeterministicSignal mismatched = allowed with { EvidenceFingerprint = "different-fingerprint", Weight = 1.0 };
        ProjectAssociationCandidateEvidence permittedRow = new(allowed.ProjectId, "Roadmap", [allowed]);

        RecordingProjectDirectory clean = new(new ProjectDirectoryAssociationResult(true, [permittedRow], []));
        RecordingProjectDirectory mixed = new(new ProjectDirectoryAssociationResult(true,
            [
                permittedRow with { Signals = [mismatched, unrequested, foreign, learned, allowed, allowed] },
                new(foreign.ProjectId, "Foreign", [foreign]),
                new(unauthorized.ProjectId, "Unauthorized", [unauthorized]),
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
        ScoreMailboxMessageAssociation score = await Create(mixed).ScoreAsync(Command(null) with
        {
            DeterministicSignals = [foreign, allowed, unauthorized, learned, allowed],
            ScoringKernelVersion = DeterministicAssociationScorer.LegacyKernelVersion,
        }, await AdmittedContextAsync(), token);

        mixed.Request.ShouldNotBeNull().Signals.ShouldHaveSingleItem().ShouldBe(allowed);
        JsonSerializer.Serialize(score).ShouldBe(JsonSerializer.Serialize(baseline));
        score.ScoringKernelVersion.ShouldBe("association-deterministic.kernel.m0.v2");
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
        var directory = new RecordingProjectDirectory(new ProjectDirectoryAssociationResult(true,
            [new("project-001", null, [Signal()])], []), () => clock.UtcNow = DetectedAt.AddSeconds(2));
        var orchestrator = new AssociationScoringOrchestrator(directory, clock,
            mailboxContext: MailboxAssociationProjectionTests.CurrentReader(), authorizer: authorizer);

        await Should.ThrowAsync<ChatBotAuthorityLapsedException>(() => orchestrator.ScoreAsync(
            command, Context(admitted.Principal.ShouldNotBeNull()), token).AsTask());
        directory.Request.ShouldNotBeNull();
    }

    [Fact]
    public async Task ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload()
    {
        AssociationDeterministicSignal mailbox = Signal() with
        {
            SignalClass = AssociationSignalClass.MailboxRoutingRule, Weight = 0.75, RequiredForAutoAssociation = false,
        };
        AssociationDeterministicSignal thread = mailbox with
        {
            ProjectId = "project-002", SignalClass = AssociationSignalClass.ConversationThreadIdentifier,
            EvidenceReference = "mailbox:thread", EvidenceFingerprint = "hash-thread",
        };
        ScoreMailboxMessageAssociation command = Command(null) with { DeterministicSignals = [mailbox, thread] };
        RecordingProjectDirectory directory = new(new ProjectDirectoryAssociationResult(true,
            [new(mailbox.ProjectId, null, [mailbox]), new(thread.ProjectId, null, [thread])], []));
        RecordingChatBotMetrics metrics = new();
        AssociationScoringOrchestrator orchestrator = Create(directory, metrics);
        CancellationToken token = TestContext.Current.CancellationToken;

        for (int i = 0; i < 101; i++)
        {
            ScoreMailboxMessageAssociation scored = await orchestrator.ScoreAsync(command, await AdmittedContextAsync(command: command), token);
            scored.Result.ShouldNotBeNull().Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
            scored.Result.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
            scored.Candidates.ShouldNotBeNull().Count.ShouldBe(2);
        }

        double p95 = metrics.Latencies.Skip(1).Select(static sample => sample.Milliseconds).Order().ElementAt(94);
        output.WriteLine($"Association candidate generation p95 = {p95:F3} ms against 10000 ms, 100 warm sequential synthetic runs, two authorized Projects with equally scored mailbox and thread claims, in-memory intake and directory.");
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
            AssociationSignalClass.ExplicitProjectIdentifier,
            "project-001",
            "mailbox:project-id",
            "hash-project",
            0.9,
            RequiredForAutoAssociation: true);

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
        bool present = true, bool stale = false, Func<ChatBotOwnerAuthorityRequest, bool>? allows = null, Action? observeRead = null)
    {
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        if (allows is not null) { owner.Allows = allows; }
        return new(directory, clock, metrics, MailboxAssociationProjectionTests.CurrentReader(present, stale, observeRead),
            TrustedAuthorityFixture.Authorizer(clock, owner));
    }

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DetectedAt;
    }

    private sealed class RecordingProjectDirectory(ProjectDirectoryAssociationResult result, Action? onLookup = null) : IProjectDirectory
    {
        public ProjectDirectoryAssociationRequest? Request { get; private set; }

        public ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
            ProjectDirectoryAssociationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            onLookup?.Invoke();
            return ValueTask.FromResult(result);
        }
    }
}
