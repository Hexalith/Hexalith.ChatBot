using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Gateway;
using Hexalith.ChatBot.Server.Tests.TrustedAuthority;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

public sealed class AssociationRoutingStatusReceivedFallbackTests
{
    private const string Tenant = MailboxAssociationProjectionTests.Tenant;
    private const string IntakeId = MailboxAssociationProjectionTests.Intake;
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string OtherIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FB9";
    private const string CorrelationId = MailboxAssociationProjectionTests.Correlation;
    private const string Incarnation = "01ARZ3NDEKTSV4RRFFQ69G5FC0";

    [Fact]
    public async Task AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, captureView, expectedCapturedAt, _, _) = CreateFixture();

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeTrue();
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.AssociationId.ShouldBe(AssociationId);
        status.IntakeId.ShouldBe(IntakeId);
        status.LifecycleState.ShouldBe(LifecycleState.Received);
        status.SourceMailboxId.ShouldBe(captureView.MailboxId);
        status.SourceConversationId.ShouldBe(captureView.ConversationId);
        status.SourceThreadId.ShouldBe(captureView.ThreadId);
        status.SourceVersion.ShouldBe(captureView.SourceVersion);
        status.DecisionEvidenceFingerprint.ShouldBe(captureView.CaptureDigest);
        status.DetectedAt.ShouldBe(expectedCapturedAt);
        status.MailboxAssociationContext.ShouldNotBeNull().State.ShouldBe(MailboxAssociationContextState.Current);
        status.Candidates.ShouldBeEmpty();
        status.DisabledActionReasonCodes.ShouldBeEmpty();
        status.CanResume.ShouldBeFalse();
        status.ScoringPending.ShouldBeFalse();

        // Revision-zero SkipEmailAssociation matches the immutable capture proof independently of UI state.
        SkipEmailAssociation skip = new(
            AssociationId,
            IntakeId,
            status.DecisionEvidenceFingerprint!,
            status.SourceVersion,
            "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound(AssociationId, 0),
            0,
            "duplicate",
            "intake:dup-proof-01");
        AssociationDecisionInput input = AssociationDecisionInput.From(skip).ShouldNotBeNull();
        AssociationDecisionSourceSnapshot sourceSnapshot = new(
            AssociationId,
            IntakeId,
            Tenant,
            captureView.MailboxId,
            captureView.ConversationId,
            captureView.ThreadId,
            [],
            [],
            LifecycleState.Received,
            0,
            AssociationThresholdBand.FailClosed,
            [AssociationReasonCode.NoAuthorizedCandidate],
            "association-thresholds.m0.default.v1",
            Server.Association.Scoring.DeterministicAssociationScorer.CurrentKernelVersion,
            expectedCapturedAt,
            Server.Association.Scoring.DeterministicAssociationScorer.MetadataOnlyRedactionState,
            Server.Association.Scoring.DeterministicAssociationScorer.CollaborationRetentionClass,
            captureView.SourceVersion,
            skip.SchemaVersion,
            CorrelationId,
            captureView.CaptureDigest,
            captureView.SourceVersion,
            "policy-digest");
        GovernedOperationAggregate.MatchesDecision(input, null, sourceSnapshot, Tenant, "actor-alpha", expectedCapturedAt.AddMinutes(1))
            .ShouldBeTrue();
    }

    [Fact]
    public async Task LegacyPersistedV1ContextRowRemainsEqualAndServesReceivedCapturedAtInMemory()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, captureView, expectedCapturedAt, contextStore, _) = CreateFixture();

        // Simulate a historical persisted v1 row serialized before Story 2.9 (no CapturedAtUtc property).
        string legacyJson = JsonSerializer.Serialize(new
        {
            captureView.TenantId,
            captureView.IntakeId,
            captureView.SourceVersion,
            captureView.SourceEventId,
            captureView.SourceProvenance,
            captureView.SourceDerivationVersion,
            captureView.SourceSchemaVersion,
            captureView.SchemaVersion,
            captureView.DerivationVersion,
            captureView.RedactionState,
            captureView.RetentionClass,
            captureView.CorrelationId,
            captureView.Status,
            captureView.CaptureDigest,
            captureView.MailboxId,
            captureView.ConversationId,
            captureView.ThreadId,
        }, JsonSerializerOptions.Web);
        legacyJson.ShouldNotContain("capturedAt", Case.Insensitive);

        MailboxAssociationContextView persistedLegacy = JsonSerializer
            .Deserialize<MailboxAssociationContextView>(legacyJson, JsonSerializerOptions.Web)
            .ShouldNotBeNull();
        persistedLegacy.ShouldBe(captureView);
        contextStore.Entry = new(persistedLegacy, "legacy-v1-etag");

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeTrue();
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.LifecycleState.ShouldBe(LifecycleState.Received);
        status.DetectedAt.ShouldBe(expectedCapturedAt);
        status.DecisionEvidenceFingerprint.ShouldBe(captureView.CaptureDigest);
    }

    [Theory]
    [InlineData("non-authoritative")]
    [InlineData("null-proof-at-head-zero")]
    [InlineData("retained-floor-above-one-empty")]
    [InlineData("erased-proof")]
    [InlineData("corrupt-proof-digest")]
    [InlineData("corrupt-proof-head")]
    [InlineData("corrupt-empty-with-events")]
    [InlineData("non-empty-retained-floor-above-one")]
    public async Task NonAuthoritativeErasedOrCorruptAssociationStreamFailsClosedWithSafeNotFound(string streamFault)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, _, _, _, _) = CreateFixture(associationStreamFault: streamFault);

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeFalse();
        result.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    [Fact]
    public async Task MachineCallerCannotUseRevisionZeroReceivedFallback()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, _, _, _, _) = CreateFixture(actorClass: "service");

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "worker-1"),
            token);

        result.Success.ShouldBeFalse();
        result.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    [Theory]
    [InlineData(AssociationId)]
    [InlineData("not-a-ulid")]
    [InlineData("01arz3ndektsv4rrffq69g5fay")]
    public async Task EqualOrMalformedIntakeIdReturnsSafeNotFound(string badIntakeId)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, _, _, _, _) = CreateFixture();

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, badIntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeFalse();
        result.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    [Fact]
    public async Task UnauthorizedIntakeContextDeniesRevisionZeroReceivedFallback()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, _, _, _, owner) = CreateFixture();
        owner.Allows = request => !(request.Operation == ChatBotReadQueryTypes.MailboxAssociationContext && request.ResourceId == IntakeId);

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeFalse();
        result.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    [Fact]
    public async Task NonCurrentCaptureProjectionReturnsSafeDegradedWithoutCaptureDigestOrMailboxIdentity()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (handler, captureView, _, contextStore, _) = CreateFixture();
        contextStore.Entry = new(null, null);

        var result = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);

        result.Success.ShouldBeTrue();
        string raw = System.Text.Encoding.UTF8.GetString(result.PayloadBytes!);
        raw.ShouldNotContain(captureView.CaptureDigest);
        raw.ShouldNotContain(captureView.MailboxId);
        raw.ShouldNotContain(captureView.ConversationId);
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.LifecycleState.ShouldBe(LifecycleState.Received);
        status.DecisionEvidenceFingerprint.ShouldBeNull();
        status.SourceMailboxId.ShouldBe("redacted");
        status.SourceConversationId.ShouldBe("redacted");
        status.MailboxAssociationContext.ShouldNotBeNull().State.ShouldBe(MailboxAssociationContextState.Missing);
    }

    [Fact]
    public async Task MismatchedIntakeIdIsRejectedWhenAssociationStreamAlreadyExists()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var binding = new MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        ProjectionEventDto[] events = MailboxAssociationProjectionTests.Events();
        DateTimeOffset capturedAt = events[1].Timestamp;
        MailboxAssociationContextView capture = MailboxAssociationContextFold.Normalize(Tenant, IntakeId, events[1]);
        var created = new MailboxAssociationCandidatesGenerated(
            AssociationId, IntakeId, Tenant, capture.MailboxId, capture.ConversationId, capture.ThreadId,
            [], [], LifecycleState.NeedsReview, 0, AssociationThresholdBand.FailClosed, AssociationScoringOutcome.FailedClosed,
            [AssociationReasonCode.NoAuthorizedCandidate], "policy.v1",
            Server.Association.Scoring.DeterministicAssociationScorer.CurrentKernelVersion,
            capturedAt, "metadata_only", "collaboration_input", 1, "chatbot.association-routing-status.v1", CorrelationId);
        var streamEvent = events[0] with
        {
            EventTypeName = typeof(MailboxAssociationCandidatesGenerated).FullName!,
            Payload = JsonSerializer.SerializeToUtf8Bytes(created, JsonSerializerOptions.Web),
        };
        var source = new MailboxAssociationProjectionTestSource(events, association: (AssociationId, streamEvent));
        var sourceReader = new MailboxAssociationSourceReader(source);
        var contextStore = new MailboxAssociationProjectionTestStore(binding) { Entry = new(capture, "current") };
        var contextReader = new MailboxAssociationContextReader(
            new MailboxAssociationProjectionBindings([binding]),
            sourceReader,
            new MailboxAssociationProjectionDiagnostics(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance),
            contextStore);
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var projectionStore = new InMemoryAssociationProjectionStore();
        await projectionStore.SaveAsync(
            new AssociationCandidateView(
                Tenant,
                AssociationId,
                IntakeId,
                capture.MailboxId,
                capture.ConversationId,
                capture.ThreadId,
                null,
                null,
                LifecycleState.NeedsReview,
                AssociationScoringOutcome.FailedClosed,
                AssociationThresholdBand.FailClosed,
                0,
                [],
                [],
                "policy.v1",
                "chatbot.association-routing-status.v1",
                AssociationCandidateView.MailboxSourceProvenance,
                Server.Association.Scoring.DeterministicAssociationScorer.CurrentKernelVersion,
                "metadata_only",
                "collaboration_input",
                1,
                CorrelationId,
                capturedAt,
                capturedAt,
                ReasonCodes: [AssociationReasonCode.NoAuthorizedCandidate]),
            token);
        var handler = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "human")),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            projectionStore,
            mailboxContext: contextReader,
            mailboxSource: sourceReader,
            clock: clock);

        var mismatched = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, OtherIntakeId)),
                CorrelationId, "actor-alpha"),
            token);
        mismatched.Success.ShouldBeFalse();
        mismatched.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);

        var matching = await handler.ExecuteAsync(
            new(Tenant, "chatbot", AssociationId, handler.QueryType,
                JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null, IntakeId)),
                CorrelationId, "actor-alpha"),
            token);
        matching.Success.ShouldBeTrue();
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(matching.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
    }

    /// <summary>Confirms the generated client sees a narrowed review and a separate authorized correction list.</summary>
    [Fact]
    public async Task ConfirmedRoutingOffersOnlyCurrentOwnerAuthorizedUnscoredProjects()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ProjectionEventDto[] events = MailboxAssociationProjectionTests.Events();
        MailboxAssociationContextView capture = MailboxAssociationContextFold.Normalize(Tenant, IntakeId, events[1]);
        var binding = new MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        var projectionStore = new InMemoryAssociationProjectionStore();
        const string selected = "project-a";
        const string target = "project-c";
        var confirmed = events[0] with
        {
            EventTypeName = typeof(MailboxEmailAssociationConfirmed).FullName!,
            Payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                TenantId = Tenant, AssociationId, IntakeId, ProjectId = selected,
                CandidateProjectIds = new[] { selected, "project-discarded" },
            }, JsonSerializerOptions.Web),
        };
        var streams = new MailboxAssociationProjectionTestSource(events, association: (AssociationId, confirmed));
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request => !request.ResourceId.StartsWith("project-denied-", StringComparison.Ordinal),
        };
        var linked = new AssociationCandidate(selected, "Authorized source", 0.8, 1,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched], [new("source", "fingerprint", "rule")], [], true);
        AssociationCandidateView view = new(
            Tenant, AssociationId, IntakeId, capture.MailboxId, capture.ConversationId, capture.ThreadId, selected, linked.DisplayName,
            LifecycleState.Associated, AssociationScoringOutcome.CandidatesGenerated, AssociationThresholdBand.Ambiguous,
            0.8, [linked], [], "policy.v1", AssociationCandidateView.CurrentSchemaVersion,
            AssociationCandidateView.MailboxSourceProvenance, Server.Association.Scoring.DeterministicAssociationScorer.CurrentKernelVersion,
            "metadata_only", "collaboration_input", 1, CorrelationId, confirmed.Timestamp, confirmed.Timestamp,
            DecisionKind: AssociationDecisionKind.Associate, DecisionEvidenceFingerprint: capture.CaptureDigest)
        {
            LearnedSignalEvaluations =
            [
                new("dataset", "hidden-correction", AssociationId, "policy.v1", "authority", "kind", "sensitive-feature",
                    "bounded", 0.1, 0, null, "metadata_only", AssociationReasonCode.CorrectionLearnedSignalUncalibrated,
                    confirmed.Timestamp, confirmed.Timestamp.AddDays(1)) { TargetProjectId = "project-discarded" },
            ],
        };
        await projectionStore.SaveAsync(view, token);

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                SdkRouteFixtureAuthorization.AllowCanonicalRouteHandlers(services);
                RegressionAuthorityFixture.AddOwners(services);
                services.AddSingleton<ISystemClock>(clock);
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owner);
                services.AddSingleton<IAssociationProjectionStore>(projectionStore);
                services.AddSingleton<IProjectDirectory>(new ProjectsProjectDirectory(new CorrectionProjectListClient(), Tenant));
                services.AddSingleton(binding);
                services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey, streams);
                services.AddSingleton<IReadModelStore>(new MailboxAssociationProjectionTestStore(binding)
                {
                    Entry = new(capture, "current"),
                });
                services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                    new TrustedAuthorityPrincipalStartupFilter(_ =>
                    {
                        ClaimsPrincipal human = TrustedAuthorityFixture.Principal(Tenant, actorClass: "human");
                        ((ClaimsIdentity)human.Identity!).AddClaim(new Claim("eventstore:surface", "ui"));
                        return human;
                    }));
            }));
        using HttpClient http = factory.CreateClient();
        var client = new ChatBotClient(new Client.Generated.Client(http));
        Task<Client.Generated.AssociationRoutingStatus> ReadAsync() =>
            client.GetAssociationRoutingStatusAsync(AssociationId, correlationId: CorrelationId, cancellationToken: token);

        (await ReadAsync()).CorrectionTargetProjectIds.ShouldBeNull();
        http.DefaultRequestHeaders.Add("X-Hexalith-Surface-Origin", "ui");
        var status = await ReadAsync();
        status.CurrentProjectId.ShouldBe(selected);
        status.PriorProjectId.ShouldBeNull();
        status.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe(selected);
        status.DecisionEvidenceFingerprint.ShouldBe(capture.CaptureDigest);
        status.CorrectionTargetProjectIds.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(target);
        var evaluation = status.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        evaluation.FeatureKey.ShouldBe("redacted");
        evaluation.SourceCorrectionId.ShouldBe("redacted");
        evaluation.TargetProjectId.ShouldBeNull();
        owner.Requests.ShouldNotContain(request => request.ResourceId == "project-discarded");
        foreach (string resource in new[] { selected, target, IntakeId, AssociationId })
        {
            owner.Allows = request => !request.ResourceId.StartsWith("project-denied-", StringComparison.Ordinal) &&
                (request.Operation != nameof(CorrectEmailProjectAssociation) || request.ResourceId != resource);
            (await ReadAsync()).CorrectionTargetProjectIds.ShouldBeNull();
        }

        owner.Allows = _ => true;
        await projectionStore.SaveAsync(view with { DecisionEvidenceFingerprint = new string('a', 64) }, token);
        (await ReadAsync()).CorrectionTargetProjectIds.ShouldBeNull();
        await projectionStore.SaveAsync(view, token);
        streams.SetAssociationEvent(AssociationId, confirmed, events[1] with { EventTypeName = "newer" });
        (await ReadAsync()).CorrectionTargetProjectIds.ShouldBeNull();

        // Both prior and current Projects remain readable after a correction. Only
        // the authoritative new destination can be the source of the next correction.
        owner.Allows = request => !request.ResourceId.StartsWith("project-denied-", StringComparison.Ordinal);
        streams.SetAssociationEvent(AssociationId, confirmed, events[1] with
        {
            EventTypeName = typeof(MailboxEmailAssociationCorrected).FullName!,
            Payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                TenantId = Tenant, AssociationId, IntakeId, PriorProjectId = selected, CorrectedProjectId = target,
            }, JsonSerializerOptions.Web),
        });
        var corrected = view with
        {
            SourceVersion = 2,
            LifecycleState = LifecycleState.Corrected,
            PriorProjectId = selected,
            CorrectedProjectId = target,
            Candidates = [],
        };
        await projectionStore.SaveAsync(corrected, token);
        (await ReadAsync()).CorrectionTargetProjectIds.ShouldBeNull();
        await projectionStore.SaveAsync(corrected with { ProjectId = target }, token);
        var successor = await ReadAsync();
        successor.CurrentProjectId.ShouldBe(target);
        successor.Candidates.ShouldBeEmpty();
        successor.CorrectionTargetProjectIds.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(selected);
    }

    [Fact]
    public async Task TypedClientOverHttpReadsRevisionZeroReceivedProofAndSubmitsSkipThroughCommandGateway()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ProjectionEventDto[] events = MailboxAssociationProjectionTests.Events();
        DateTimeOffset expectedCapturedAt = events[1].Timestamp;
        MailboxAssociationContextView capture = MailboxAssociationContextFold.Normalize(Tenant, IntakeId, events[1]);
        var binding = new MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        var streamSource = new VerifiedEmptyCapableStreamSource(events, fault: null);
        var contextStore = new MailboxAssociationProjectionTestStore(binding) { Entry = new(capture, "current") };
        var clock = new TrustedAuthorityClock { UtcNow = expectedCapturedAt.AddMinutes(5) };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var eventStore = new RecordingSkipGatewayClient();
        var validator = new SyntheticAssociationAdmissionValidator(() => eventStore.SkippedEvents.Count)
        {
            Clock = clock,
            DecisionProof = new Dictionary<string, string>
            {
                ["skip-duplicate"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = Tenant,
                    AssociationId,
                    IntakeId,
                    Reason = "duplicate",
                    EvidenceReference = "intake:dup-proof-01",
                    capture.CaptureDigest,
                }),
            },
        };

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                SdkRouteFixtureAuthorization.AllowCanonicalRouteHandlers(services);
                RegressionAuthorityFixture.AddOwners(services);
                services.AddSingleton<ISystemClock>(clock);
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owner);
                services.AddSingleton<IChatBotAdmissionEvidenceValidator>(validator);
                services.AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink());
                services.AddSingleton<IAuditWriter>(new AcceptingAuditWriter());
                services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                services.AddSingleton<IIdempotencyStore>(new InMemoryCoarseIdempotencyStore(clock));
                services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                services.AddSingleton<IAssociationPolicySource>(new MissingAssociationPolicySource());
                services.AddSingleton(binding);
                services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey, streamSource);
                services.AddSingleton<IReadModelStore>(contextStore);
                services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                    new TrustedAuthorityPrincipalStartupFilter(_ =>
                    {
                        ClaimsPrincipal human = TrustedAuthorityFixture.Principal(Tenant, actorClass: "human");
                        ((ClaimsIdentity)human.Identity!).AddClaim(new Claim("eventstore:surface", "ui"));
                        return human;
                    }));
            }));

        using HttpClient httpClient = factory.CreateClient();
        IChatBotClient typedClient = new ChatBotClient(new Client.Generated.Client(httpClient));

        // 1. Read revision-zero Received intake via HTTP compatibility endpoint + NSwag typed client.
        Client.Generated.AssociationRoutingStatus status = await typedClient.GetAssociationRoutingStatusAsync(
            AssociationId,
            correlationId: CorrelationId,
            intakeId: IntakeId,
            cancellationToken: token);

        status.AssociationId.ShouldBe(AssociationId);
        status.IntakeId.ShouldBe(IntakeId);
        status.LifecycleState.ShouldBe(Client.Generated.LifecycleState.Received);
        status.DecisionEvidenceFingerprint.ShouldBe(capture.CaptureDigest);
        status.SourceVersion.ShouldBe(capture.SourceVersion);
        status.DetectedAt.ShouldBe(expectedCapturedAt);
        status.MailboxAssociationContext.ShouldNotBeNull().State.ShouldBe(Client.Generated.MailboxAssociationContextState.Current);

        // 2. Revoking authority after the read proves CommandGateway re-verifies authority independently of the view.
        owner.Allows = request => request.Operation != nameof(SkipEmailAssociation);
        SkipEmailAssociation skip = new(
            AssociationId,
            IntakeId,
            status.DecisionEvidenceFingerprint!,
            status.SourceVersion,
            "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound(AssociationId, 0),
            0,
            "duplicate",
            "intake:dup-proof-01");
        var denied = await Should.ThrowAsync<Client.Generated.HexalithChatBotApiException<Client.Generated.ProblemDetails>>(() =>
            typedClient.SubmitAsync(skip, correlationId: CorrelationId, origin: ChatBotSurfaceOrigin.Ui, cancellationToken: token));
        denied.StatusCode.ShouldBe((int)HttpStatusCode.Forbidden);
        eventStore.SkippedEvents.ShouldBeEmpty();

        // 3. With current authority restored, revision-zero SkipEmailAssociation commits through CommandGateway.
        owner.Allows = static _ => true;
        Client.Generated.CommandSubmissionResponse accepted = await typedClient.SubmitAsync(
            skip,
            correlationId: CorrelationId,
            origin: ChatBotSurfaceOrigin.Ui,
            cancellationToken: token);

        accepted.CommandId.ShouldNotBeNullOrWhiteSpace();
        accepted.CorrelationId.ShouldBe(CorrelationId);
        MailboxEmailAssociationSkipped committed = eventStore.SkippedEvents.ShouldHaveSingleItem();
        committed.AssociationId.ShouldBe(AssociationId);
        committed.IntakeId.ShouldBe(IntakeId);
        committed.DecisionAudit.ShouldNotBeNull().CaptureDigest.ShouldBe(capture.CaptureDigest);
        committed.DecisionAudit.Reason.ShouldBe("duplicate");
        committed.DecisionAudit.SkipProof.ShouldBe("intake:dup-proof-01");
    }

    [Fact]
    public static void MultilineDecisionNoteSurvivesCanonicalPolicyAndRejectsCrossLineUnsafeMarkers()
    {
        const string multiline = "Line one reviewed\r\n  Line   two\tverified  ";
        AssociationNotePolicy.TryNormalize(multiline, out string? canonical).ShouldBeTrue();
        canonical.ShouldBe("Line one reviewed\nLine two verified");

        AssociationNotePolicy.TryNormalize(canonical, out string? replayed).ShouldBeTrue();
        replayed.ShouldBe(canonical);

        AssociationNotePolicy.TryNormalize("Bearer\ncredential", out _).ShouldBeFalse();
        AssociationNotePolicy.TryNormalize("ok\u0007control", out _).ShouldBeFalse();
    }

    private static (
        AssociationRoutingStatusQueryHandler Handler,
        MailboxAssociationContextView Capture,
        DateTimeOffset ExpectedCapturedAt,
        MailboxAssociationProjectionTestStore ContextStore,
        SyntheticOwnerAuthorityProvider Owner) CreateFixture(string actorClass = "human", string? associationStreamFault = null)
    {
        var binding = new MailboxAssociationProjectionBinding(Tenant, $"mailbox-association-{Tenant}");
        ProjectionEventDto[] events = MailboxAssociationProjectionTests.Events();
        DateTimeOffset expectedCapturedAt = events[1].Timestamp;
        MailboxAssociationContextView capture = MailboxAssociationContextFold.Normalize(Tenant, IntakeId, events[1]);
        var source = new VerifiedEmptyCapableStreamSource(events, associationStreamFault);
        var sourceReader = new MailboxAssociationSourceReader(source);
        var contextStore = new MailboxAssociationProjectionTestStore(binding) { Entry = new(capture, "current") };
        var contextReader = new MailboxAssociationContextReader(
            new MailboxAssociationProjectionBindings([binding]),
            sourceReader,
            new MailboxAssociationProjectionDiagnostics(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance),
            contextStore);
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var projectionStore = new InMemoryAssociationProjectionStore();
        var handler = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: actorClass)),
            TrustedAuthorityFixture.Authorizer(clock, owner),
            projectionStore,
            mailboxContext: contextReader,
            mailboxSource: sourceReader,
            clock: clock);
        return (handler, capture, expectedCapturedAt, contextStore, owner);
    }

    private sealed class VerifiedEmptyCapableStreamSource(ProjectionEventDto[] intakeEvents, string? fault) : IAuthoritativeEventStreamReader
    {
        public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
        {
            if (identity.TenantId != Tenant || identity.Domain != MailboxAssociationProjectionBinding.Domain)
            {
                return Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unverified"));
            }

            if (identity.AggregateId == IntakeId)
            {
                return Task.FromResult(new AuthoritativeStreamReadResult(
                    new AuthoritativeEventStream(
                        identity,
                        intakeEvents.Length,
                        intakeEvents[0].Timestamp,
                        [.. intakeEvents.Select(static item => new StreamReadEvent(
                            item.SequenceNumber,
                            item.EventTypeName,
                            item.Payload,
                            item.SerializationFormat,
                            1,
                            item.MessageId!,
                            item.CorrelationId,
                            null,
                            item.Timestamp,
                            null))],
                        "fixture-intake"),
                    null));
            }

            if (identity.AggregateId == AssociationId)
            {
                NativeSourceProof seed = NativeSourceProofCodec.CreateSeed(identity, Incarnation);
                return fault switch
                {
                    "non-authoritative" => Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unverified")),
                    "null-proof-at-head-zero" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-null-proof")
                        {
                            NativeProof = null,
                        },
                        null)),
                    "retained-floor-above-one-empty" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-floor-2")
                        {
                            NativeProof = seed with { RetainedFloor = 2 },
                        },
                        null)),
                    "non-empty-retained-floor-above-one" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(
                            identity,
                            1,
                            intakeEvents[0].Timestamp,
                            [new StreamReadEvent(1, typeof(MailboxAssociationCandidatesGenerated).FullName!, "{}"u8.ToArray(), "json", 1, "01ARZ3NDEKTSV4RRFFQ69G5FC1", CorrelationId, null, intakeEvents[0].Timestamp, null)],
                            "fixture-non-empty-floor-2")
                        {
                            NativeProof = NativeSourceProofCodec.ExtendDigest(seed, identity, 1, "01ARZ3NDEKTSV4RRFFQ69G5FC1", new string('a', 64)) with { RetainedFloor = 2 },
                        },
                        null)),
                    "erased-proof" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-erased")
                        {
                            NativeProof = seed with { Erased = true },
                        },
                        null)),
                    "corrupt-proof-digest" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-corrupt-digest")
                        {
                            NativeProof = seed with { CumulativeDigest = new string('0', 64) },
                        },
                        null)),
                    "corrupt-proof-head" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-corrupt-head")
                        {
                            NativeProof = seed with { HeadSequence = 1, HeadMessageId = "01ARZ3NDEKTSV4RRFFQ69G5FC1" },
                        },
                        null)),
                    "corrupt-empty-with-events" => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(
                            identity,
                            0,
                            intakeEvents[0].Timestamp,
                            [new StreamReadEvent(1, "unexpected.event", "{}"u8.ToArray(), "json", 1, "01ARZ3NDEKTSV4RRFFQ69G5FC1", CorrelationId, null, intakeEvents[0].Timestamp, null)],
                            "fixture-corrupt-empty")
                        {
                            NativeProof = seed,
                        },
                        null)),
                    _ => Task.FromResult(new AuthoritativeStreamReadResult(
                        new AuthoritativeEventStream(identity, 0, intakeEvents[0].Timestamp, [], "fixture-empty")
                        {
                            NativeProof = seed,
                        },
                        null)),
                };
            }

            return Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unverified"));
        }
    }

    private sealed class RecordingSkipGatewayClient : IEventStoreGatewayClient
    {
        private readonly GovernedOperationState _state = new();

        public List<MailboxEmailAssociationSkipped> SkippedEvents { get; } = [];

        public Task<SubmitCommandResponse> SubmitCommandAsync(SubmitCommandRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            var envelope = new CommandEnvelope(
                request.MessageId,
                request.Tenant,
                request.Domain,
                request.AggregateId,
                request.CommandType,
                JsonSerializer.SerializeToUtf8Bytes(request.Payload),
                request.CorrelationId!,
                null,
                request.Extensions!["actorId"],
                request.Extensions);
            SkipEmailAssociation skip = request.Payload.Deserialize<SkipEmailAssociation>(JsonSerializerOptions.Web)!;
            var result = GovernedOperationAggregate.Handle(skip, _state, envelope);
            foreach (object evt in result.Events)
            {
                if (evt is MailboxEmailAssociationSkipped skipped)
                {
                    _state.Apply(skipped);
                    SkippedEvents.Add(skipped);
                }
            }

            return Task.FromResult(new SubmitCommandResponse(request.CorrelationId ?? request.MessageId));
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class AcceptingAuditWriter : IAuditWriter
    {
        public ValueTask RecordAuthorizationFailureAsync(ChatBotAuthorizationFailureAuditFact fact, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        public ValueTask<AuditWriteResult> RecordPreCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => ValueTask.FromResult(AuditWriteResult.Success);

        public ValueTask<AuditWriteResult> RecordPostCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => ValueTask.FromResult(AuditWriteResult.Success);
    }

    private sealed class MissingAssociationPolicySource : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken cancellationToken)
            => ValueTask.FromResult(AssociationPolicyResolution.Missing);
    }
}
