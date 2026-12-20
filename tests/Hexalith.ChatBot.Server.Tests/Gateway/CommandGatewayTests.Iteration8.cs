using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Shouldly;

using ContractDeferEmailProjectAssociation = Hexalith.ChatBot.Contracts.Commands.DeferEmailProjectAssociation;
using ContractAssociationDecisionKind = Hexalith.ChatBot.Contracts.Enums.AssociationDecisionKind;
using ContractSkipEmailAssociation = Hexalith.ChatBot.Contracts.Commands.SkipEmailAssociation;
using ContractAssociateEmailToProject = Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationStaleRevisionResolvesExistingAdmissionWithoutReserving(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var sink = new RecordingAttemptSink();
        long currentRevision = 1;
        var validator = new StaleRevisionAdmissionValidator(() => currentRevision, clock);
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            attempts: new(clock, sink),
            admissionEvidence: validator,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var first = Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);

        // Simulate stream advancement from revision 1 to 2 without a committed receipt reader.
        currentRevision = 2;

        // Same-round equivalent replay (same ID and fresh ID) survives stream advancement without re-dispatching.
        var replaySameId = await gateway.SubmitAsync(first, token);
        AssertPreparedOutcome(replaySameId.Accepted.ShouldNotBeNull(), accepted);
        var replayFreshId = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB1"),
            token);
        AssertPreparedOutcome(replayFreshId.Accepted.ShouldNotBeNull(), accepted);
        dispatcher.DispatchCount.ShouldBe(1);

        // Authorized competing reviewer on revision 1 gets typed 409 conflict with audited attempt.
        var competing = CompetingRejection();
        var conflict = await gateway.SubmitAsync(competing, token);
        conflict.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        sink.Records.ShouldHaveSingleItem().EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");

        // Genuine stale revision (no prior admission for revision 0) fails with AssociationStaleEvidence and creates zero reservations.
        int recordsBeforeStale = durable ? state.DomainRecords.Count : memory.RecordCount;
        var genuineStale = new ContractSkipEmailAssociation(
            AssociationDecisionCommand().AssociationId,
            AssociationDecisionCommand().IntakeId,
            new string('c', 64),
            1,
            "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound(AssociationDecisionCommand().AssociationId, 0),
            0,
            "duplicate",
            "proof-001");
        var staleResult = await gateway.SubmitAsync(
            Submission(UiReviewer(), genuineStale, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC"),
            token);
        staleResult.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        staleResult.Problem.Code.ShouldBe(ChatBotMessageCodes.AssociationStaleEvidence);
        (durable ? state.DomainRecords.Count : memory.RecordCount).ShouldBe(recordsBeforeStale);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("reject", false, false)]
    [InlineData("defer", false, false)]
    [InlineData("resume", false, false)]
    [InlineData("annotation", false, false)]
    [InlineData("reject", true, false)]
    [InlineData("reject", false, true)]
    [InlineData("defer", true, true)]
    public async Task AssociationReconciliationPreservesVerifiedDecisionProjectsAcrossAllPaths(
        string operation,
        bool emptyScope,
        bool auditEnvelopeRecovery)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var command = ReviewScopeCommand(operation, clock.UtcNow);
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var state = new FakeCoarseIdempotencyStateClient();
        var queue = new RecordingReplayIntentQueue();
        var audit = new RecordingAuditWriter();
        string[] expectedProjects = emptyScope ? [] : ["project-001", "project-002"];

        // Non-SDK dispatch (SdkSubmissionAccepted == false) so ConfirmSdkSubmissionAcceptedAsync never saves
        // VerifiedDecisionProjects before RecordOutcomeAsync fails — forcing reconciliation via queue or audit envelope.
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                expectedProjects, cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
            state.ThrowOutcomeWrites = 100;
        });

        var failed = await Gateway(
            dispatcher,
            auditWriter: audit,
            clock: clock,
            replayQueue: queue,
            requestAuthorizer: authorizer,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, clock, audit),
            commandAllowlist: new ChatBotSpineCommandAllowlist()).SubmitAsync(first, token);
        failed.IsAccepted.ShouldBeFalse();
        var queuedIntent = queue.Snapshot().ShouldHaveSingleItem();
        queuedIntent.VerifiedDecisionProjects.ShouldNotBeNull();
        queuedIntent.VerifiedDecisionProjects.ShouldBe(expectedProjects, ignoreOrder: true);
        var expectedOutcome = queuedIntent.AcceptedOutcome.ShouldNotBeNull();
        state.IdentityRecords.Single().DomainReservation!.VerifiedDecisionProjects.ShouldBeNull();

        state.ThrowOutcomeWrites = 0;
        var replacementDispatcher = new RecordingDispatcher();
        var replacementStore = new DaprCoarseIdempotencyStore(state, clock, audit);
        var recoveryQueue = auditEnvelopeRecovery ? new RecordingReplayIntentQueue() : queue;
        var recoveredGateway = Gateway(
            replacementDispatcher,
            auditWriter: audit,
            clock: clock,
            replayQueue: recoveryQueue,
            requestAuthorizer: authorizer,
            idempotencyStore: replacementStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        if (!emptyScope)
        {
            _ = Principal(BoundTenant, new Claim("eventstore:surface", "ui"),
                new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
            var denied = await recoveredGateway.SubmitAsync(first, token);
            denied.Accepted.ShouldBeNull();
            denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        }

        _ = UiReviewer();
        var replayed = await recoveredGateway.SubmitAsync(first, token);
        AssertPreparedOutcome(replayed.Accepted.ShouldNotBeNull(), expectedOutcome);
        replacementDispatcher.DispatchCount.ShouldBe(0);
        state.IdentityRecords.Single().DomainReservation!.VerifiedDecisionProjects.ShouldBe(expectedProjects, ignoreOrder: true);
    }

    [Fact]
    public async Task DaprDomainDecisionRecoversWhenIdentityHasNullDomainReservation()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var store = new DaprCoarseIdempotencyStore(state, clock);
        var command = AssociationDecisionCommand();
        var first = DirectContext(command, "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        var pending = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(first, clock.UtcNow) with
        {
            ReservationId = "res-null-domain-reservation",
            DispatchState = CoarseDispatchState.Dispatching,
            ReservationLeaseExpiresAt = clock.UtcNow.AddMinutes(2),
            PriorOutcome = null,
        };
        var committedOutcome = PreparedOutcome(first, clock.UtcNow);
        state.SeedDomain(pending);
        // Simulate a historical/non-reservation identity record that carries PriorOutcome with DomainReservation == null.
        var legacyIdentity = new CoarseCommandIdentityRecord(
            pending.TenantId,
            pending.CommandId,
            pending.CallerFingerprint!,
            pending.CoarseKeyHash,
            pending.CreatedAt,
            committedOutcome,
            DomainReservation: null);
        (await state.TrySaveIdentityAsync(pending.IdentityKeyHash!, legacyIdentity, string.Empty, token)).ShouldBeTrue();

        var freshDelivery = DirectContext(command, "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        CoarseIdempotencyDecision resolved = await store.RecordAdmissionAsync(freshDelivery, token);

        resolved.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        AssertPreparedOutcome(resolved.PriorOutcome.ShouldNotBeNull(), committedOutcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationConflictChecksOriginalOperationAuthorityWhenCommandTypeDiffers(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new RecordingAttemptSink();
        bool allowConfirmOp = true;
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request => allowConfirmOp ||
                !(request.PrincipalId == "actor-beta" && request.Owner == "ChatBot" &&
                  request.Operation == nameof(Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject)),
        };
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            attempts: new(clock, sink),
            requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var first = Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();

        allowConfirmOp = false;
        var denied = await gateway.SubmitAsync(CompetingRejection(), token);
        denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        sink.Records.ShouldBeEmpty();

        allowConfirmOp = true;
        var conflict = await gateway.SubmitAsync(CompetingRejection(), token);
        conflict.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        sink.Records.ShouldHaveSingleItem().EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, "reject")]
    [InlineData(true, "reject")]
    [InlineData(false, "defer")]
    [InlineData(true, "defer")]
    [InlineData(false, "resume")]
    [InlineData(true, "resume")]
    [InlineData(false, "annotation")]
    [InlineData(true, "annotation")]
    public async Task AssociationPendingConflictOnNonConfirmAuditsSameActorAndKeepsCrossActorNeutral(bool durable, string operation)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new RecordingAttemptSink();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirm = AssociationDecisionCommand();
        var command = ReviewScopeCommand(operation, clock.UtcNow);
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);

        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            if (context.Submission.Request.CommandId != first.Request.CommandId) { return; }
            entered.SetResult();
            await release.Task.WaitAsync(cancellation).ConfigureAwait(false);
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            attempts: new(clock, sink),
            requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        Task<ChatBotGatewayResult> inFlight = gateway.SubmitAsync(first, token).AsTask();
        await entered.Task.WaitAsync(token);

        // Cross-actor pending overlap before VerifiedDecisionProjects is set remains neutral and unaudited.
        var crossActor = await gateway.SubmitAsync(
            Submission(CompetingRejection().Principal, confirm, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            token);
        crossActor.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        sink.Records.ShouldBeEmpty();

        // Same-actor pending conflict proceeds to DecisionConflictAsync(..., pending: true): audited + CanonicalExecutionUnavailable.
        var sameActor = await gateway.SubmitAsync(
            Submission(UiReviewer(), confirm, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC"),
            token);
        sameActor.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        var audited = sink.Records.ShouldHaveSingleItem();
        audited.ActorId.ShouldBe(ActorId);
        audited.ReasonCode.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        audited.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");

        release.SetResult();
        (await inFlight.ConfigureAwait(true)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationSameActorCrossRevisionCommandIdReuseAuditsConflictWhileCrossAssociationStaysNeutral(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new RecordingAttemptSink();
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            attempts: new(clock, sink),
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var rev1 = AssociationDecisionCommand();
        var first = Submission(UiReviewer(), rev1, origin: ChatBotSurfaceOrigin.Ui);
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();

        // Same actor reuses the exact same CommandId on revision 2 of the SAME association -> audited 409 conflict.
        var rev2 = rev1 with
        {
            SourceVersion = 2,
            ExpectedRevision = 2,
            DecisionSlotId = AssociationDecisionSlot.ForRound(rev1.AssociationId, 2),
        };
        var crossRevision = await gateway.SubmitAsync(
            Submission(UiReviewer(), rev2, origin: ChatBotSurfaceOrigin.Ui, commandId: first.Request.CommandId),
            token);
        crossRevision.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        crossRevision.Problem.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        var attempt = sink.Records.ShouldHaveSingleItem();
        attempt.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
        attempt.EvidenceReferences.ShouldContain(static r => r.StartsWith("original-digest:", StringComparison.Ordinal) && r.Length == 80);

        // Same actor reuses the same CommandId on a DIFFERENT association -> neutral refusal, no new audit.
        const string otherAssociation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        var other = rev1 with
        {
            AssociationId = otherAssociation,
            DecisionSlotId = AssociationDecisionSlot.ForRound(otherAssociation, 1),
        };
        var crossAssociation = await gateway.SubmitAsync(
            Submission(UiReviewer(), other, origin: ChatBotSurfaceOrigin.Ui, commandId: first.Request.CommandId),
            token);
        crossAssociation.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        sink.Records.Count.ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task AssociationDecisionTimeIndependentContractErrorsRejectBeforeReservationWhilePastDeferReplays()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new MutableSystemClock();
        var store = new InMemoryCoarseIdempotencyStore(clock);
        var audit = new RecordingAuditWriter();
        var dispatcher = new RecordingDispatcher();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var gateway = Gateway(
            dispatcher,
            auditWriter: audit,
            clock: clock,
            requestAuthorizer: authorizer,
            idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var valid = AssociationDecisionCommand();
        IChatBotCommand[] invalidCommands =
        [
            valid with { SchemaVersion = "chatbot.association-decision-command.v99" },
            valid with { SourceVersion = 2 },
            valid with { DecisionKind = ContractAssociationDecisionKind.Reject },
            valid with { DecisionNote = "Bearer secret-token" },
            new ContractDeferEmailProjectAssociation(valid.AssociationId, valid.IntakeId, ContractAssociationDecisionKind.Defer,
                null, valid.CandidateEvidenceFingerprint, 1, valid.SchemaVersion)
            {
                ExpectedRevision = 1,
                DecisionSlotId = valid.DecisionSlotId,
                Reason = "waiting",
                OwnerId = "actor-alpha",
                RevisitAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.FromHours(2)),
            },
        ];

        int index = 0;
        foreach (IChatBotCommand bad in invalidCommands)
        {
            var result = await gateway.SubmitAsync(
                Submission(UiReviewer(), bad, origin: ChatBotSurfaceOrigin.Ui, commandId: $"01ARZ3NDEKTSV4RRFFQ69G5FB{index++}"),
                token);
            result.IsAccepted.ShouldBeFalse();
            result.Problem.ShouldNotBeNull().Status.ShouldBe(400);
            result.Problem.Code.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        }

        store.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);

        // A valid Defer committed with future RevisitAt still replays after RevisitAt has elapsed.
        var defer = new ContractDeferEmailProjectAssociation(valid.AssociationId, valid.IntakeId, ContractAssociationDecisionKind.Defer,
            null, valid.CandidateEvidenceFingerprint, 1, valid.SchemaVersion)
        {
            ExpectedRevision = 1,
            DecisionSlotId = valid.DecisionSlotId,
            Reason = "waiting",
            OwnerId = "actor-alpha",
            RevisitAt = clock.UtcNow.AddMinutes(5),
        };
        var scopeDispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, valid.AssociationId, valid.IntakeId,
                ["project-001"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var deferGateway = Gateway(
            scopeDispatcher,
            clock: clock,
            requestAuthorizer: authorizer,
            idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var deferSubmission = Submission(UiReviewer(), defer, origin: ChatBotSurfaceOrigin.Ui);
        var accepted = (await deferGateway.SubmitAsync(deferSubmission, token)).Accepted.ShouldNotBeNull();
        clock.UtcNow = clock.UtcNow.AddMinutes(10);
        var replayed = await deferGateway.SubmitAsync(deferSubmission, token);
        AssertPreparedOutcome(replayed.Accepted.ShouldNotBeNull(), accepted);
        scopeDispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("reject")]
    [InlineData("defer")]
    [InlineData("resume")]
    [InlineData("annotation")]
    public async Task AssociationNonConfirmDecisionIgnoresUnmappedProjectProperties(string operation)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var store = new InMemoryCoarseIdempotencyStore(clock);
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var command = ReviewScopeCommand(operation, clock.UtcNow);
        var payloadNode = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize((object)command, JsonSerializerOptions.Web))!.AsObject();
        payloadNode["projectId"] = "project-forged";
        payloadNode["projectRefs"] = new System.Text.Json.Nodes.JsonArray("project-forged-2");
        payloadNode["affectedResourceReferences"] = new System.Text.Json.Nodes.JsonArray("project:project-forged-3");
        JsonElement rawPayload = JsonSerializer.SerializeToElement(payloadNode);

        IReadOnlyList<ChatBotOwnerAuthorityRequest>? observedReceiptScope = null;
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            observedReceiptScope = principal.ReceiptScope;
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                [], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            requestAuthorizer: authorizer,
            idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var submission = new ChatBotCommandSubmission(
            UiReviewer(),
            new CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                CommandType = command.GetType().Name,
                Command = rawPayload,
            },
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            null,
            ChatBotSurfaceOrigin.Ui);

        (await gateway.SubmitAsync(submission, token)).IsAccepted.ShouldBeTrue();
        observedReceiptScope.ShouldNotBeNull();
        observedReceiptScope.ShouldNotContain(static scope => scope.Owner == "Projects");
        store.Records.ShouldHaveSingleItem().VerifiedDecisionProjects.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationClaimReplayIdentityRejectsAuthorityLapseBeforeDaprWrite(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new MutableSystemClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        bool expireDuringProjectCheck = false;
        int projectChecks = 0;
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request =>
            {
                if (expireDuringProjectCheck && request.Owner == "Projects" && ++projectChecks == 2)
                {
                    // Expire retained authority immediately before ClaimReplayIdentityAsync executes.
                    clock.UtcNow = clock.UtcNow.AddMinutes(10);
                }

                return true;
            },
        };
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var first = Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();

        expireDuringProjectCheck = true;
        projectChecks = 0;
        var replay = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            token);

        replay.Accepted.ShouldBeNull();
        replay.Problem.ShouldNotBeNull().Status.ShouldBe(403);
        replay.Problem.Code.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        (durable ? state.IdentityRecords.Count : memory.IdentityCount).ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task AssociationCorrectionAllowsSuccessorAssociationAgainstLegacyCorrectionOnDifferentAssociation()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var dispatcher = new RecordingDispatcher();
        var audit = new RecordingAuditWriter();
        var command = AssociationCorrectionCommand();
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var prior = new InMemoryCoarseIdempotencyStore(clock);
        var accepted = (await Gateway(dispatcher, auditWriter: audit, clock: clock, idempotencyStore: prior,
            commandAllowlist: new ChatBotSpineCommandAllowlist()).SubmitAsync(first, token)).Accepted.ShouldNotBeNull();

        var current = prior.Records.Single();
        var legacy = current with { CoarseKeyHash = current.LegacyKeyHash.ShouldNotBeNull(), LegacyKeyHash = null };
        var state = new FakeCoarseIdempotencyStateClient();
        state.SeedDomain(legacy);
        var history = new RecordingAuditWriter();
        var evidence = audit.GetPostCommitEnvelopes(legacy.TenantId, legacy.CommandId).Single();
        await history.RecordPostCommitAsync(evidence with { IdempotencyKey = legacy.CoarseKeyHash }, token);

        var gateway = Gateway(dispatcher, clock: clock, idempotencyStore: new DaprCoarseIdempotencyStore(state, clock, history),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        // Successor association for the SAME IntakeId and actor with a lower/reset SourceVersion must not conflict with legacy A1.
        const string successorAssociation = "01ARZ3NDEKTSV4RRFFQ69G5FB9";
        var successorCommand = command with
        {
            AssociationId = successorAssociation,
            PredecessorAssociationId = command.AssociationId,
            SourceVersion = 1,
            ExpectedRevision = 1,
            DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(successorAssociation, 1),
        };
        var successorSubmission = Submission(UiReviewer(), successorCommand, origin: ChatBotSurfaceOrigin.Ui,
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC");
        var successorAccepted = (await gateway.SubmitAsync(successorSubmission, token)).Accepted.ShouldNotBeNull();
        successorAccepted.CommandId.ShouldBe(successorSubmission.Request.CommandId);
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Fact]
    public void CoarseIdempotencyCanonicalizerPreservesDateTimeOffsetRawEncodingAndNormalizesUnicode()
    {
        var baseCmd = AssociationDecisionCommand();
        var revisit = new DateTimeOffset(2026, 12, 24, 15, 30, 0, TimeSpan.Zero);
        var composedDefer = new ContractDeferEmailProjectAssociation(
            baseCmd.AssociationId, baseCmd.IntakeId, ContractAssociationDecisionKind.Defer,
            "Reviewed caf\u00e9", baseCmd.CandidateEvidenceFingerprint, 1, baseCmd.SchemaVersion)
        {
            ExpectedRevision = 1,
            DecisionSlotId = baseCmd.DecisionSlotId,
            Reason = "waiting",
            OwnerId = "actor-alpha",
            RevisitAt = revisit,
        };
        var decomposedDefer = composedDefer with { DecisionNote = "Reviewed cafe\u0301" };

        byte[] rawBytes = JsonSerializer.SerializeToUtf8Bytes((object)composedDefer);
        System.Text.Encoding.UTF8.GetString(rawBytes).ShouldContain("+00:00");
        string expectedRawSha = Convert.ToHexStringLower(SHA256.HashData(rawBytes));

        string preservedComposed = CoarseIdempotencyCanonicalizer.HashCanonicalJson(
            JsonSerializer.SerializeToElement((object)composedDefer), preserveTypedEncoding: true);
        string preservedDecomposed = CoarseIdempotencyCanonicalizer.HashCanonicalJson(
            JsonSerializer.SerializeToElement((object)decomposedDefer), preserveTypedEncoding: true);
        string nonPreserved = CoarseIdempotencyCanonicalizer.HashCanonicalJson(
            JsonSerializer.SerializeToElement((object)composedDefer), preserveTypedEncoding: false);

        preservedComposed.ShouldBe(expectedRawSha);
        preservedDecomposed.ShouldBe(expectedRawSha);
        nonPreserved.ShouldNotBe(expectedRawSha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationReplayReauthorizesAfterLosingDeferredClaimRace(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        const string racedCommandId = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
        bool injectRace = false;
        CommandGateway? gatewayRef = null;
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request =>
            {
                // During Reviewer A's replay project check (before deferred ClaimReplayIdentityAsync runs),
                // Reviewer B claims the same CommandId on another association/project so Reviewer A loses the claim race.
                if (injectRace && request.Owner == "Projects" && request.PrincipalId == ActorId)
                {
                    injectRace = false;
                    const string otherAssoc = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
                    var otherConfirm = AssociationDecisionCommand(projectId: "project-002") with
                    {
                        AssociationId = otherAssoc,
                        DecisionSlotId = AssociationDecisionSlot.ForRound(otherAssoc, 1),
                    };
                    var otherSubmission = Submission(CompetingRejection().Principal, otherConfirm,
                        origin: ChatBotSurfaceOrigin.Ui, commandId: racedCommandId);
                    var raced = gatewayRef!.SubmitAsync(otherSubmission, token).AsTask().GetAwaiter().GetResult();
                    raced.IsAccepted.ShouldBeTrue();
                }

                return true;
            },
        };
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var gateway = Gateway(
            dispatcher,
            clock: clock,
            requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        gatewayRef = gateway;

        var first = Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);

        injectRace = true;
        var replay = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui, commandId: racedCommandId),
            token);

        replay.Accepted.ShouldBeNull();
        replay.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Fact]
    public async Task DaprPendingOutcomesRecoveryPreservesVerifiedDecisionProjects()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var reject = ReviewScopeCommand("reject", clock.UtcNow);
        var first = Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui);
        var state = new FakeCoarseIdempotencyStateClient();
        var sameStore = new DaprCoarseIdempotencyStore(state, clock);
        var queue = new RecordingReplayIntentQueue();

        // Fail RecordOutcomeAsync without SDK acceptance so _pendingOutcomes on sameStore is the sole recovery source.
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
            state.ThrowOutcomeWrites = 100;
        });

        var failed = await Gateway(
            dispatcher,
            clock: clock,
            replayQueue: queue,
            requestAuthorizer: authorizer,
            idempotencyStore: sameStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist()).SubmitAsync(first, token);
        failed.IsAccepted.ShouldBeFalse();
        var expectedOutcome = queue.Snapshot().Single().AcceptedOutcome.ShouldNotBeNull();
        state.DomainRecords.Single().PriorOutcome.ShouldBeNull();

        state.ThrowOutcomeWrites = 0;
        var secondDispatcher = new RecordingDispatcher();
        // Use a fresh empty replay queue so recovery MUST come from sameStore._pendingOutcomes inside DomainDecisionAsync.
        var sameInstanceGateway = Gateway(
            secondDispatcher,
            clock: clock,
            replayQueue: new RecordingReplayIntentQueue(),
            requestAuthorizer: authorizer,
            idempotencyStore: sameStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        // Fresh CommandId enters DomainDecisionAsync -> recovers via _pendingOutcomes -> preserves VerifiedDecisionProjects.
        var reducedPrincipal = Principal(BoundTenant, new Claim("eventstore:surface", "ui"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
        var denied = await sameInstanceGateway.SubmitAsync(
            Submission(reducedPrincipal, reject, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            token);
        denied.Accepted.ShouldBeNull();
        denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        state.DomainRecords.Single().VerifiedDecisionProjects.ShouldBe(["project-001", "project-002"], ignoreOrder: true);

        _ = UiReviewer();
        var replayed = await sameInstanceGateway.SubmitAsync(
            Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC"),
            token);
        AssertPreparedOutcome(replayed.Accepted.ShouldNotBeNull(), expectedOutcome);
        secondDispatcher.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DaprEventStoreEvidenceRecoveryPreservesVerifiedDecisionProjects(bool useAuditHistory)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var reject = ReviewScopeCommand("reject", clock.UtcNow);
        var first = Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui);
        var state = new FakeCoarseIdempotencyStateClient();
        var audit = new RecordingAuditWriter();
        var platform = new DurableRecoveryEventStoreClient();
        var sameStore = new DaprCoarseIdempotencyStore(state, clock, eventStore: platform);
        var queue = new RecordingReplayIntentQueue();

        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
            (await context.BindDispatchTargetAsync(confirm.AssociationId, cancellation).ConfigureAwait(false)).ShouldBeTrue();
            context.MarkSdkSubmissionAccepted();
            state.ThrowOutcomeWrites = 100;
        });

        var failed = await Gateway(
            dispatcher,
            auditWriter: audit,
            clock: clock,
            replayQueue: queue,
            requestAuthorizer: authorizer,
            idempotencyStore: sameStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist()).SubmitAsync(first, token);
        failed.IsAccepted.ShouldBeFalse();
        var expectedOutcome = queue.Snapshot().Single().AcceptedOutcome.ShouldNotBeNull();
        var storedIdentity = state.IdentityRecords.Single();
        storedIdentity.PriorOutcome.ShouldBeNull();
        storedIdentity.DomainReservation!.SdkSubmissionAccepted.ShouldBeTrue();

        // Simulate a reservation whose persisted VerifiedDecisionProjects is null (e.g., pre-fix or un-enriched
        // Dispatching reservation) so EventStore-evidence recovery must restore scope from _pendingOutcomes / _auditHistory.
        string identityKey = storedIdentity.DomainReservation!.IdentityKeyHash!;
        (var currentIdentity, string identityEtag) = await state.ReadIdentityAsync(identityKey, token);
        (await state.TrySaveIdentityAsync(
            identityKey,
            currentIdentity! with { DomainReservation = currentIdentity.DomainReservation! with { VerifiedDecisionProjects = null } },
            identityEtag,
            token)).ShouldBeTrue();
        state.IdentityRecords.Single().DomainReservation!.VerifiedDecisionProjects.ShouldBeNull();

        platform.Evidence = new Hexalith.EventStore.Contracts.Commands.CommandStatusQueryResponse(
            expectedOutcome.CorrelationId,
            nameof(Hexalith.EventStore.Contracts.Commands.CommandStatus.EventsStored),
            (int)Hexalith.EventStore.Contracts.Commands.CommandStatus.EventsStored,
            MessageId: first.Request.CommandId)
        {
            TenantId = BoundTenant,
            Domain = Hexalith.ChatBot.Server.Operations.ChatBotEventStore.DomainName,
            AggregateId = confirm.AssociationId,
            CommittedEventSequence = 1,
            EventCount = 1,
        };
        state.ThrowOutcomeWrites = 0;

        // When useAuditHistory is true, simulate a restarted process (empty _pendingOutcomes) backed by audit history.
        // When false, recover on the same store instance via _pendingOutcomes with no audit history.
        var recoveryStore = useAuditHistory
            ? new DaprCoarseIdempotencyStore(state, clock, audit, eventStore: platform)
            : sameStore;
        var secondDispatcher = new RecordingDispatcher();
        var recoveryGateway = Gateway(
            secondDispatcher,
            clock: clock,
            replayQueue: new RecordingReplayIntentQueue(),
            requestAuthorizer: authorizer,
            idempotencyStore: recoveryStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        // Reduced-scope caller triggers RecoverPendingOutcomeAsync via EventStore evidence, yet stays neutrally refused.
        var reducedPrincipal = Principal(BoundTenant, new Claim("eventstore:surface", "ui"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
        var denied = await recoveryGateway.SubmitAsync(
            Submission(reducedPrincipal, reject, origin: ChatBotSurfaceOrigin.Ui, commandId: first.Request.CommandId),
            token);
        denied.Accepted.ShouldBeNull();
        denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        state.DomainRecords.Single().VerifiedDecisionProjects.ShouldBe(["project-001", "project-002"], ignoreOrder: true);
        state.IdentityRecords.Single().DomainReservation!.VerifiedDecisionProjects.ShouldBe(["project-001", "project-002"], ignoreOrder: true);

        _ = UiReviewer();
        var replayed = await recoveryGateway.SubmitAsync(first, token);
        AssertPreparedOutcome(replayed.Accepted.ShouldNotBeNull(), expectedOutcome);
        secondDispatcher.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DaprTryResolveExistingRespectsLinkedIdentityAfterLeaseExpiry(bool identityCommitted)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new MutableSystemClock();
        var authorizer = RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var reject = ReviewScopeCommand("reject", clock.UtcNow);
        var state = new FakeCoarseIdempotencyStateClient();
        var store = new DaprCoarseIdempotencyStore(state, clock);
        var sink = new RecordingAttemptSink();
        long currentRevision = 1;
        var validator = new StaleRevisionAdmissionValidator(() => currentRevision, clock);

        if (!identityCommitted)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui);
            var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
            {
                if (context.Submission.Request.CommandId != first.Request.CommandId) { return; }
                var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
                (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                    ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
                entered.SetResult();
                await release.Task.WaitAsync(cancellation).ConfigureAwait(false);
            });
            var gateway = Gateway(
                dispatcher,
                clock: clock,
                attempts: new(clock, sink),
                requestAuthorizer: authorizer,
                admissionEvidence: validator,
                idempotencyStore: store,
                commandAllowlist: new ChatBotSpineCommandAllowlist());

            Task<ChatBotGatewayResult> inFlight = gateway.SubmitAsync(first, token).AsTask();
            await entered.Task.WaitAsync(token);

            // Identity is now Dispatching while domain and receipt remain Reserved with a 2-minute lease.
            state.IdentityRecords.Single().DomainReservation!.DispatchState.ShouldBe(CoarseDispatchState.Dispatching);
            state.DomainRecords.Single().DispatchState.ShouldBe(CoarseDispatchState.Reserved);

            // Advance past the 2-minute ReservationLease and advance the stream revision so ValidateOperationAsync returns stale.
            clock.UtcNow += TimeSpan.FromMinutes(3);
            currentRevision = 2;

            // Fresh CommandId enters TryResolveExistingAsync and must NOT treat domain/receipt as expired:
            // equivalent retry sees RecoveryPending (dependency_degraded), and competing decision sees pending competition
            // (canonical_execution_unavailable), neither falling through to association_stale_evidence.
            var sameActorRetry = await gateway.SubmitAsync(
                Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB1"),
                token);
            sameActorRetry.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);

            var competitor = await gateway.SubmitAsync(
                Submission(CompetingRejection().Principal, confirm, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB2"),
                token);
            competitor.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);

            _ = UiReviewer();
            release.SetResult();
            var accepted = (await inFlight.ConfigureAwait(true)).Accepted.ShouldNotBeNull();
            var replayed = await gateway.SubmitAsync(
                Submission(UiReviewer(), reject, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB3"),
                token);
            AssertPreparedOutcome(replayed.Accepted.ShouldNotBeNull(), accepted);
            dispatcher.DispatchCount.ShouldBe(1);
            return;
        }

        // Committed identity while domain/receipt outcome writes failed (domain/receipt remain Reserved past the 2-minute lease).
        var committedFirst = Submission(UiReviewer(), confirm, origin: ChatBotSurfaceOrigin.Ui);
        var committedDispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
            state.RejectPrimaryOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
        });
        var committedQueue = new RecordingReplayIntentQueue();
        var committedGateway = Gateway(
            committedDispatcher,
            clock: clock,
            replayQueue: committedQueue,
            attempts: new(clock, sink),
            requestAuthorizer: authorizer,
            admissionEvidence: validator,
            idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var failedPersist = await committedGateway.SubmitAsync(committedFirst, token);
        failedPersist.IsAccepted.ShouldBeFalse();
        var committedOutcome = committedQueue.Snapshot().Single().AcceptedOutcome.ShouldNotBeNull();
        state.IdentityRecords.Single().PriorOutcome.ShouldNotBeNull();
        state.DomainRecords.Single().PriorOutcome.ShouldBeNull();
        state.DomainRecords.Single().DispatchState.ShouldBe(CoarseDispatchState.Reserved);

        state.RejectPrimaryOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        clock.UtcNow += TimeSpan.FromMinutes(3);
        currentRevision = 2;

        // Fresh CommandId on advanced revision hits TryResolveExistingAsync after lease expiry and must recover/replay.
        var freshReplay = await committedGateway.SubmitAsync(
            Submission(UiReviewer(), confirm, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB4"),
            token);
        AssertPreparedOutcome(freshReplay.Accepted.ShouldNotBeNull(), committedOutcome);
        committedDispatcher.DispatchCount.ShouldBe(1);
    }

    private sealed class StaleRevisionAdmissionValidator(Func<long> currentRevision, ISystemClock clock)
        : IChatBotAdmissionEvidenceValidator
    {
        public ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            long head = currentRevision();
            var decision = AssociationDecisionInput.Parse(context.Submission.Request.CommandType!, context.Submission.Request.Command);
            DateTimeOffset now = clock.UtcNow;
            var proof = new ChatBotProfileAdmissionEvidence(
                context.TenantBinding.TenantId,
                context.Actor.ActorId,
                context.Submission.Request.CommandType!,
                context.Submission.Request.CommandId!,
                context.AdmissionProfile!.Value,
                head,
                null,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["association-state"] = head > 1 ? "Associated" : "NeedsReview" },
                now.AddSeconds(-5),
                now.AddMinutes(5),
                AuthorizedDecisionSlotId: AssociationDecisionSlot.ForRound(decision.AssociationId, head));
            context.SetAdmissionEvidence(proof);
            if (decision.Revision != head)
            {
                context.ExpectedAssociationRevision = decision.Revision;
                return ValueTask.FromResult<string?>(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);

        public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);

        public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);
    }

    private sealed class MutableSystemClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 5, 31, 10, 0, 0, TimeSpan.Zero);
    }
}
