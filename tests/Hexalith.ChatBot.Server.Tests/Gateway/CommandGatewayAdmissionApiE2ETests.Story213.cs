using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Recovery;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Projections;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayAdmissionApiE2ETests
{
    /// <summary>
    /// Story 2.13 AC5 + Note 1: A terminal <see cref="SkipEmailAssociation"/> reserves a successor workflow ID;
    /// <see cref="ReprocessEmailAssociation"/> must bind the terminal Skipped envelope, slot, capture, and exact
    /// reserved successor ID, leaving the original closed stream immutable while creating the new Received successor.
    /// </summary>
    [Fact]
    public async Task TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs()
    {
        const string tenant = "tenant-alpha";
        const string skipDelivery = "01ARZ3NDEKTSV4RRFFQ69G5FA1";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var capture = MailboxAssociationContextFold.Normalize(tenant, ReviewIntake, MailboxAssociationProjectionTests.Events()[1]);
        var skipSlot = AssociationDecisionSlot.ForRound(ReviewId, 0);
        var skip = new SkipEmailAssociation(ReviewId, ReviewIntake, capture.CaptureDigest, capture.SourceVersion,
            DecisionSchema, skipSlot, 0, "duplicate", "proof-dup-note1");
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var reservations = new InMemoryCoarseIdempotencyStore(clock);
        var audit = new RecordingAuditWriter();
        var validator = new SyntheticAssociationAdmissionValidator(() => store.StreamsByAggregate.TryGetValue(ReviewId, out var s) ? s.Count : 0)
        {
            Clock = clock,
            DecisionProof = new Dictionary<string, string>
            {
                [$"skip-{skip.Reason}"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = tenant, skip.AssociationId, skip.IntakeId, skip.Reason, skip.EvidenceReference,
                    CaptureDigest = capture.CaptureDigest,
                }),
            },
        };
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit,
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations, owner: new SyntheticOwnerAuthorityProvider(clock))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using HttpClient client = factory.CreateClient();

        // 1. Commit terminal SkipEmailAssociation on predecessor stream (ReviewId).
        using var skipResponse = await client.SendAsync(DecisionRequest(skip, skipDelivery), token);
        skipResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted, await skipResponse.Content.ReadAsStringAsync(token));
        var skipped = store.AssociationEvents.Single().ShouldBeOfType<MailboxEmailAssociationSkipped>();
        string reservedSuccessorId = skipped.SuccessorAssociationId.ShouldNotBeNull();
        reservedSuccessorId.ShouldNotBe(ReviewId);
        reservedSuccessorId.ShouldBe(skipped.DecisionAudit!.SuccessorAssociationId);

        // Expose predecessor stream to the authoritative source reader.
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(ReviewId, store.StreamsByAggregate[ReviewId][0]);

        // 2. Wrong successor ID on terminal Skipped must fail closed (HTTP 409) without touching either stream.
        var wrongSuccessor = new ReprocessEmailAssociation(
            ReviewId, AssociationWorkflowId.New().Value, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, skipSlot, 1, "policy-updated", skipDelivery);
        using var wrongResp = await client.SendAsync(DecisionRequest(wrongSuccessor, "01ARZ3NDEKTSV4RRFFQ69G5FA2"), token);
        wrongResp.StatusCode.ShouldBe(HttpStatusCode.Conflict, await wrongResp.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Count.ShouldBe(1);

        // 3. Wrong slot on terminal Skipped must fail closed (HTTP 409).
        var wrongSlot = new ReprocessEmailAssociation(
            ReviewId, reservedSuccessorId, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, AssociationDecisionSlot.ForRound(ReviewId, 1), 1, "policy-updated", skipDelivery);
        using var wrongSlotResp = await client.SendAsync(DecisionRequest(wrongSlot, "01ARZ3NDEKTSV4RRFFQ69G5FA3"), token);
        wrongSlotResp.StatusCode.ShouldBe(HttpStatusCode.Conflict, await wrongSlotResp.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Count.ShouldBe(1);

        // 4. Forged ReprocessProof in client JSON must be rejected at authorization boundary (HTTP 403).
        var forged = new ReprocessEmailAssociation(
            ReviewId, reservedSuccessorId, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, skipSlot, 1, "policy-updated", skipDelivery);
        using var forgedReq = DecisionRequest(forged, "01ARZ3NDEKTSV4RRFFQ69G5FA4");
        JsonNode forgedJson = JsonNode.Parse(await forgedReq.Content!.ReadAsStringAsync(token))!;
        forgedJson["command"]!.AsObject()["reprocessProof"] = new JsonObject { ["forged"] = true };
        forgedReq.Content = JsonContent.Create(forgedJson);
        using var forgedResp = await client.SendAsync(forgedReq, token);
        forgedResp.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await forgedResp.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Count.ShouldBe(1);

        // 4b. Non-UI human token missing authenticated eventstore:surface=ui claim must be denied 403.
        using var apiFactory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations, owner: new SyntheticOwnerAuthorityProvider(clock))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())
                    .AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new TestPrincipalStartupFilter(tenant, additionalClaims: [new("eventstore:surface", "api")]));
            }));
        apiFactory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>()
            .SetAssociationEvent(ReviewId, store.StreamsByAggregate[ReviewId][0]);
        using var apiClient = apiFactory.CreateClient();
        var nonUiReprocess = new ReprocessEmailAssociation(
            ReviewId, reservedSuccessorId, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, skipSlot, 1, "policy-updated", skipDelivery);
        using var nonUiResp = await apiClient.SendAsync(DecisionRequest(nonUiReprocess, "01ARZ3NDEKTSV4RRFFQ69G5FA9"), token);
        nonUiResp.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await nonUiResp.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Count.ShouldBe(1);

        // 5. Valid ReprocessEmailAssociation using reserved Skipped successor, envelope, slot, and capture -> HTTP 202.
        var validReprocess = new ReprocessEmailAssociation(
            ReviewId, reservedSuccessorId, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, skipSlot, 1, "policy-updated", skipDelivery);
        using var okResp = await client.SendAsync(DecisionRequest(validReprocess, "01ARZ3NDEKTSV4RRFFQ69G5FA5"), token);
        okResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await okResp.Content.ReadAsStringAsync(token));

        // Verify BOTH workflow identities: predecessor remains closed (1 event, Skipped); successor is new Received stream!
        store.StreamsByAggregate[ReviewId].Count.ShouldBe(1);
        store.StreamsByAggregate[reservedSuccessorId].Count.ShouldBe(1);
        var reprocessed = store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationReprocessed>();
        reprocessed.AssociationId.ShouldBe(reservedSuccessorId);
        reprocessed.PredecessorAssociationId.ShouldBe(ReviewId);
        reprocessed.SupersedesAssociationId.ShouldBe(ReviewId);
        reprocessed.PredecessorLifecycleState.ShouldBe(LifecycleState.Skipped);
        reprocessed.PredecessorDecisionEnvelopeId.ShouldBe(skipDelivery);
        reprocessed.PredecessorDecisionSlotId.ShouldBe(skipSlot);
        reprocessed.SupersedesWorkflowLink.ShouldBe("supersedes");
        reprocessed.SupersededByWorkflowLink.ShouldBe("superseded_by");
        AuditEnvelope postReprocessAudit = audit.Envelopes.Last();
        postReprocessAudit.PolicySnapshotId.ShouldNotBeNullOrWhiteSpace();
        postReprocessAudit.PolicySnapshotId.ShouldNotBe("unknown");
        postReprocessAudit.StateTransition.ShouldBe("Skipped->Received");
        postReprocessAudit.SourceEvidenceRefs.ShouldContain($"predecessor-association:{ReviewId}");
        postReprocessAudit.SourceEvidenceRefs.ShouldContain($"successor-association:{reservedSuccessorId}");

        // 6. Verify the newly reprocessed successor stream is readable AND scorable at ExpectedRevision=1 (never stuck in Received!).
        source.SetAssociationEvent(reservedSuccessorId, store.StreamsByAggregate[reservedSuccessorId][0]);
        var reader = new MailboxAssociationSourceReader(source);
        var scopeState = await reader.ReadRoutingScopeStateAsync(tenant, reservedSuccessorId, token);
        scopeState.Status.ShouldBe(AssociationRoutingScopeLookupStatus.Scope);
        scopeState.Scope.ShouldNotBeNull();
        scopeState.Scope!.IntakeId.ShouldBe(ReviewIntake);

        var scoreSuccessorValidator = new SyntheticAssociationAdmissionValidator(() =>
            store.StreamsByAggregate.TryGetValue(reservedSuccessorId, out var s) ? s.Count : 0) { Clock = clock };
        using var scoreFactory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(req => new(true,
                req.Signals.GroupBy(s => s.ProjectId).Select(g => new ProjectAssociationCandidateEvidence(g.Key, "Alpha", [.. g])).ToArray(), [])),
            reservations, owner: new SyntheticOwnerAuthorityProvider(clock))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(scoreSuccessorValidator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        scoreFactory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>()
            .SetAssociationEvent(reservedSuccessorId, store.StreamsByAggregate[reservedSuccessorId][0]);
        using var scoreClient = scoreFactory.CreateClient();
        var scoreSuccessorCmd = new ScoreMailboxMessageAssociation(
            reservedSuccessorId, ReviewIntake, "controlled-mailbox-001", "conversation-001", "thread-001",
            [AssociationSignal("project-001", 0.9)], null, [], [], null, DeterministicAssociationScorer.LegacyKernelVersion,
            StrictnessPolicy: new MailboxAuthenticityStrictnessPolicySnapshot(MailboxAuthenticityStrictness.Permissive, "mailbox-authenticity-strictness.m0.v1", "tenant-policy"))
        {
            ExpectedRevision = 1,
        };
        using var scoreReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/commands")
        {
            Content = JsonContent.Create(new
            {
                commandId = "01ARZ3NDEKTSV4RRFFQ69G5FA6",
                commandType = nameof(ScoreMailboxMessageAssociation),
                origin = "mailbox",
                command = scoreSuccessorCmd,
                requestSchemaVersion = "v1",
            }),
        };
        using var scoreResp = await scoreClient.SendAsync(scoreReq, token);
        scoreResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await scoreResp.Content.ReadAsStringAsync(token));
        store.StreamsByAggregate[reservedSuccessorId].Count.ShouldBe(2);
    }

    /// <summary>
    /// Story 2.13 AC5: Terminal <see cref="MarkEmailAssociationFailed"/> keeps its closed stream immutable while
    /// <see cref="ReprocessEmailAssociation"/> creates a new audit-linked Received successor workflow.
    /// </summary>
    [Fact]
    public async Task TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor()
    {
        const string tenant = "tenant-alpha";
        const string failDelivery = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
        string successorId = AssociationWorkflowId.New().Value;
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var capture = MailboxAssociationContextFold.Normalize(tenant, ReviewIntake, MailboxAssociationProjectionTests.Events()[1]);
        var failSlot = AssociationDecisionSlot.ForRound(ReviewId, 0);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var reservations = new InMemoryCoarseIdempotencyStore(clock);
        var validator = new SyntheticAssociationAdmissionValidator(() => store.StreamsByAggregate.TryGetValue(ReviewId, out var s) ? s.Count : 0) { Clock = clock };

        using var workerFactory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations, owner: new SyntheticOwnerAuthorityProvider(clock),
            workerOperation: nameof(MarkEmailAssociationFailed))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using var workerClient = workerFactory.CreateClient();

        // Unrecognized FailureReasonCode must fail closed at command validation (HTTP 400).
        var invalidFail = new MarkEmailAssociationFailed(
            ReviewId, ReviewIntake, capture.CaptureDigest, capture.SourceVersion, DecisionSchema,
            failSlot, 0, "unrecognized_vendor_failure", 4, RetryProfileCatalog.VersionV1);
        using var invalidFailResp = await workerClient.SendAsync(DecisionRequest(invalidFail, "01ARZ3NDEKTSV4RRFFQ69G5FB0", worker: true), token);
        invalidFailResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await invalidFailResp.Content.ReadAsStringAsync(token));

        var markFailed = new MarkEmailAssociationFailed(
            ReviewId, ReviewIntake, capture.CaptureDigest, capture.SourceVersion, DecisionSchema,
            failSlot, 0, ChatBotMessageCodes.AssociationScorerUnavailable, 4, RetryProfileCatalog.VersionV1);
        using var failResp = await workerClient.SendAsync(DecisionRequest(markFailed, failDelivery, worker: true), token);
        failResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await failResp.Content.ReadAsStringAsync(token));
        var failed = store.AssociationEvents.Single().ShouldBeOfType<MailboxEmailAssociationFailed>();
        failed.FailureReasonCode.ShouldBe(ChatBotMessageCodes.AssociationScorerUnavailable);
        failed.AttemptCount.ShouldBe(4);
        failed.RetryProfileVersion.ShouldBe(RetryProfileCatalog.VersionV1);
        failed.ManualRecoveryCommand.ShouldBe(nameof(ReprocessEmailAssociation));

        using var uiFactory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations, owner: new SyntheticOwnerAuthorityProvider(clock))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        var source = uiFactory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(ReviewId, store.StreamsByAggregate[ReviewId][0]);
        using var uiClient = uiFactory.CreateClient();

        // Routing scope reader recognizes terminal Failed streams so status reads remain authorized.
        var failedScope = await new MailboxAssociationSourceReader(source).ReadRoutingScopeStateAsync(tenant, ReviewId, token);
        failedScope.Status.ShouldBe(AssociationRoutingScopeLookupStatus.Scope);
        failedScope.Scope!.IntakeId.ShouldBe(ReviewIntake);

        // Non-mutating annotation on terminal Failed stream succeeds while preserving terminal status.
        var annotateFailed = new AddWorkflowResolutionAnnotation(
            ReviewId, ReviewIntake, failDelivery, "ops-note-01", AssociationDecisionSlot.ForRound(ReviewId, 1), 1, DecisionSchema);
        using var annotateResp = await uiClient.SendAsync(DecisionRequest(annotateFailed, "01ARZ3NDEKTSV4RRFFQ69G5FB3"), token);
        annotateResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await annotateResp.Content.ReadAsStringAsync(token));
        source.SetAssociationEvent(ReviewId, store.StreamsByAggregate[ReviewId][0], store.StreamsByAggregate[ReviewId][1]);

        var reprocess = new ReprocessEmailAssociation(
            ReviewId, successorId, ReviewIntake, capture.CaptureDigest, capture.SourceVersion,
            DecisionSchema, failSlot, 2, "scorer-recovered", failDelivery);
        using var reprocessResp = await uiClient.SendAsync(DecisionRequest(reprocess, "01ARZ3NDEKTSV4RRFFQ69G5FB2"), token);
        reprocessResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await reprocessResp.Content.ReadAsStringAsync(token));

        store.StreamsByAggregate[ReviewId].Count.ShouldBe(2);
        store.StreamsByAggregate[successorId].Count.ShouldBe(1);
        var reprocessed = store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationReprocessed>();
        reprocessed.PredecessorLifecycleState.ShouldBe(LifecycleState.Failed);
        reprocessed.AssociationId.ShouldBe(successorId);
        reprocessed.PredecessorAssociationId.ShouldBe(ReviewId);
    }

    /// <summary>
    /// Story 2.13 AC3 + Note 2 (Story 2.8 F5): When a candidate project is renamed or archived while deferred,
    /// <see cref="ResumeEmailAssociationReview"/> rescores the immutable source against current authorized
    /// candidates instead of deadlocking, while preserving the original deferral decision and audit.
    /// </summary>
    [Fact]
    public async Task ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral()
    {
        const string tenant = "tenant-alpha";
        const string projectAlpha = "project-001";
        const string projectBeta = "project-002";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var audit = new RecordingAuditWriter();
        var validator = new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count)
        {
            Clock = clock,
            DecisionProof = new Dictionary<string, string>
            {
                ["defer-owner"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = tenant, AssociationId = ReviewId, IntakeId = ReviewIntake, OwnerId = "actor-alpha",
                }),
            },
        };

        // Initially both project-001 ("Alpha") and project-002 ("Beta") exist.
        // After deferral (2 events in store), project-001 is archived and project-002 is renamed to "Beta Renamed".
        var directory = new RecordingProjectDirectory(request =>
            store.AssociationEvents.Count >= 2
                ? new(true,
                    request.Signals.Where(s => s.ProjectId == projectBeta)
                        .GroupBy(s => s.ProjectId)
                        .Select(g => new ProjectAssociationCandidateEvidence(g.Key, "Beta Renamed", [.. g])).ToArray(),
                    [],
                    ConversationAmbiguous: true)
                : new(true,
                    request.Signals.GroupBy(s => s.ProjectId)
                        .Select(g => new ProjectAssociationCandidateEvidence(g.Key, g.Key == projectAlpha ? "Alpha" : "Beta", [.. g])).ToArray(),
                    [],
                    ConversationAmbiguous: true));

        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory,
            new InMemoryCoarseIdempotencyStore(clock), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using HttpClient client = factory.CreateClient();

        using var scoredResp = await client.SendAsync(AssociationScoringSubmissionRequest(
            AssociationSignal(projectAlpha, 0.85), alternative: AssociationSignal(projectBeta, 0.85)), token);
        scoredResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        scored.Candidates.Count.ShouldBe(2);

        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(scored.AssociationId, store.StreamsByAggregate[scored.AssociationId][0]);

        var defer = new DeferEmailProjectAssociation(scored.AssociationId, scored.IntakeId, AssociationDecisionKind.Defer,
            null, scored.Candidates[0].EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        {
            ExpectedRevision = 1,
            DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 1),
            Reason = "waiting-rename",
            OwnerId = "actor-alpha",
            RevisitAt = clock.UtcNow.AddSeconds(5),
        };
        using var deferResp = await client.SendAsync(DecisionRequest(defer, "01ARZ3NDEKTSV4RRFFQ69G5FC1"), token);
        deferResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await deferResp.Content.ReadAsStringAsync(token));
        var deferred = store.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociationDeferred>();

        source.SetAssociationEvent(scored.AssociationId, store.StreamsByAggregate[scored.AssociationId][0], store.StreamsByAggregate[scored.AssociationId][1]);
        clock.UtcNow += TimeSpan.FromSeconds(6);

        var resume = new ResumeEmailAssociationReview(scored.AssociationId, scored.IntakeId,
            scored.Candidates[0].EvidenceRefs.Single().EvidenceFingerprint, 2, DecisionSchema,
            AssociationDecisionSlot.ForRound(scored.AssociationId, 2), 2);
        using var resumeResp = await client.SendAsync(DecisionRequest(resume, "01ARZ3NDEKTSV4RRFFQ69G5FC2"), token);
        resumeResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await resumeResp.Content.ReadAsStringAsync(token));

        // Rescored resume carries only the surviving renamed candidate; prior Defer event remains intact!
        var resumed = store.AssociationEvents[2].ShouldBeOfType<MailboxEmailAssociationResumed>();
        resumed.RescoredOnResume.ShouldBeTrue();
        resumed.Candidates.ShouldNotBeNull();
        resumed.Candidates!.ShouldHaveSingleItem().ProjectId.ShouldBe(projectBeta);
        resumed.Candidates.Single().DisplayName.ShouldBe("Beta Renamed");
        store.AssociationEvents[1].ShouldBe(deferred);
        audit.Envelopes.Last().SourceEvidenceRefs.ShouldContain("rescored-on-resume:true");

        // Verify the rescored Resume event translates cleanly through AssociationProjectionTranslator + Handler (not silently dropped!).
        var publishedResumed = new PublishedAssociationEvent(
            TenantId: tenant,
            Domain: ChatBotEventStore.DomainName,
            AggregateId: scored.AssociationId,
            EventTypeName: typeof(MailboxEmailAssociationResumed).FullName!,
            SequenceNumber: 3,
            CorrelationId: resumed.CorrelationId,
            Timestamp: resumed.DecidedAt,
            IntakeId: resumed.IntakeId,
            SourceMailboxId: resumed.SourceMailboxId,
            SourceConversationId: resumed.SourceConversationId,
            SourceThreadId: resumed.SourceThreadId,
            ProjectId: null,
            ProjectDisplayName: null,
            Candidates: resumed.Candidates!,
            Exclusions: resumed.Exclusions ?? [],
            ConfidenceScore: resumed.ConfidenceScore,
            ThresholdBand: resumed.ThresholdBand,
            Outcome: AssociationScoringOutcome.CandidatesGenerated,
            LifecycleState: LifecycleState.NeedsReview,
            ThresholdPolicyVersion: resumed.ThresholdPolicyVersion,
            DerivationKernelVersion: resumed.DerivationKernelVersion,
            DetectedAt: resumed.DetectedAt,
            RedactionState: resumed.RedactionState,
            RetentionClass: resumed.RetentionClass,
            DecisionKind: resumed.DecisionKind,
            ActorId: resumed.ActorId,
            ActorType: resumed.ActorType,
            DecidedAt: resumed.DecidedAt,
            SurfaceOrigin: resumed.SurfaceOrigin,
            PolicySnapshotVersion: resumed.PolicySnapshotVersion,
            PayloadSourceVersion: resumed.SourceVersion,
            DecisionAudit: resumed.DecisionAudit,
            PayloadAssociationId: resumed.AssociationId,
            RescoredOnResume: resumed.RescoredOnResume);
        AssociationNotification? translated = AssociationProjectionTranslator.TryCreateNotification(publishedResumed);
        translated.ShouldNotBeNull();
        translated!.RescoredOnResume.ShouldBeTrue();
        translated.Candidates.ShouldHaveSingleItem().DisplayName.ShouldBe("Beta Renamed");
        var projStore = new InMemoryAssociationProjectionStore();
        (await new AssociationProjectionHandler(projStore, clock).HandleAsync(translated, token))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        var projectedView = (await projStore.GetAsync(tenant, scored.AssociationId, token)).ShouldNotBeNull();
        projectedView.RescoredOnResume.ShouldBeTrue();
        projectedView.Candidates.ShouldHaveSingleItem().DisplayName.ShouldBe("Beta Renamed");

        // Verify a follow-up human confirmation on the surviving renamed candidate commits cleanly with zero post-resume deadlock!
        source.SetAssociationEvent(scored.AssociationId, store.StreamsByAggregate[scored.AssociationId][0],
            store.StreamsByAggregate[scored.AssociationId][1], store.StreamsByAggregate[scored.AssociationId][2]);
        var confirmRescored = new AssociateEmailToProject(
            scored.AssociationId, scored.IntakeId, projectBeta, AssociationDecisionKind.Associate,
            null, resumed.Candidates!.Single().EvidenceRefs.Single().EvidenceFingerprint, 3, DecisionSchema)
        {
            ExpectedRevision = 3,
            DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 3),
        };
        using var confirmResp = await client.SendAsync(DecisionRequest(confirmRescored, "01ARZ3NDEKTSV4RRFFQ69G5FC3"), token);
        confirmResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await confirmResp.Content.ReadAsStringAsync(token));
        store.AssociationEvents[3].ShouldBeOfType<MailboxEmailAssociationConfirmed>().ProjectId.ShouldBe(projectBeta);
    }

    /// <summary>
    /// Story 2.13 AC2: <see cref="RetryMailboxIntake"/> routes through the governed HTTP gateway, converges on
    /// <c>SourceIntakeId</c>, and rejects non-retryable terminal failure reasons fail-closed.
    /// </summary>
    [Fact]
    public async Task RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons()
    {
        const string tenant = "tenant-alpha";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var validator = new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count) { Clock = clock };

        using var factory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), new InMemoryCoarseIdempotencyStore(clock),
            owner: new SyntheticOwnerAuthorityProvider(clock), workerOperation: nameof(RetryMailboxIntake))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ISystemClock>(clock)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)
                    .AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using HttpClient client = factory.CreateClient();

        // Retryable reason accepted and dispatched onto SourceIntakeId.
        string retryId = MailboxMessageIntakeId.New().Value;
        var validRetry = new RetryMailboxIntake(retryId, ReviewIntake, "controlled-mailbox", "graph-msg-1",
            ChatBotMessageCodes.GraphThrottled, 0, RetryProfileCatalog.VersionV1);
        using var okResp = await client.SendAsync(DecisionRequest(validRetry, "01ARZ3NDEKTSV4RRFFQ69G5FD1", worker: true), token);
        okResp.StatusCode.ShouldBe(HttpStatusCode.Accepted, await okResp.Content.ReadAsStringAsync(token));
        store.Submitted.ShouldHaveSingleItem().AggregateId.ShouldBe(ReviewIntake);
        store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxIntakeRetryStarted>()
            .SourceIntakeId.ShouldBe(ReviewIntake);

        // Terminal permission-revoked reason rejected fail-closed with zero additional EventStore writes.
        var terminalRetry = new RetryMailboxIntake(MailboxMessageIntakeId.New().Value, ReviewIntake, "controlled-mailbox", "graph-msg-1",
            ChatBotMessageCodes.GraphPermissionRevoked, 1, RetryProfileCatalog.VersionV1);
        using var rejectedResp = await client.SendAsync(DecisionRequest(terminalRetry, "01ARZ3NDEKTSV4RRFFQ69G5FD2", worker: true), token);
        rejectedResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await rejectedResp.Content.ReadAsStringAsync(token));
        store.Submitted.Count.ShouldBe(1);
    }
}
