using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrossActorCompetingCorrectionsOnSameRevisionShouldElectOneWinnerReplayWinnerAndConflictCompetitor(bool durable)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        FakeCoarseIdempotencyStateClient state = new();
        InMemoryCoarseIdempotencyStore memory = new(clock);
        const string firstId = "01ARZ3NDEKTSV4RRFFQ69G5FC1";
        var enteredDispatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDispatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingDispatcher dispatcher = new(beforeAcceptance: async (context, cancellation) =>
        {
            if (context.Submission.Request.CommandId != firstId) { return; }
            enteredDispatch.SetResult();
            await releaseDispatch.Task.WaitAsync(cancellation).ConfigureAwait(false);
        });
        RecordingAuditWriter auditWriter = new();
        Story210AttemptSink attempts = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            attempts: new ChatBotAttemptRecorder(clock, attempts));

        ClaimsPrincipal reviewerA = UiReviewer();
        ClaimsPrincipal reviewerB = RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "actor-beta"),
            new Claim("eventstore:tenant", BoundTenant),
            new Claim("eventstore:surface", "ui"),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-003"),
        ], "test")));

        var commandA = AssociationCorrectionCommand();
        var commandB = AssociationCorrectionCommand(targetProjectId: "project-003");

        var outstanding = gateway.SubmitAsync(
            Submission(reviewerA, commandA, origin: ChatBotSurfaceOrigin.Ui, commandId: firstId), token).AsTask();
        ChatBotGatewayResult first;
        try
        {
            // Until the winner commits, the reservation can still be released. A
            // concurrent caller cannot dispatch or learn the other actor's target.
            await enteredDispatch.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            var pending = await gateway.SubmitAsync(
                Submission(reviewerB, commandB, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC3"), token);
            pending.Accepted.ShouldBeNull();
            pending.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            Serialized(pending.Problem).ShouldNotContain("project-002");
            dispatcher.DispatchCount.ShouldBe(1);
        }
        finally
        {
            releaseDispatch.SetResult();
            first = await outstanding.ConfigureAwait(true);
        }
        first.IsAccepted.ShouldBeTrue();
        first.Accepted.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);

        // Equivalent retry by winner returns the stored outcome without dispatching twice.
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(reviewerA, commandA, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC2"),
            token);
        replay.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), first.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);

        // Distinct second actor competing on the same (tenant, associationId, expectedRevision, decisionSlotId) gets 409.
        ChatBotGatewayResult competitor = await gateway.SubmitAsync(
            Submission(reviewerB, commandB, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC3"),
            token);
        competitor.IsAccepted.ShouldBeFalse();
        competitor.Problem.ShouldNotBeNull();
        competitor.Problem.Status.ShouldBe(409);
        competitor.Problem.Code.ShouldBe(CoarseIdempotencyOperationClass.Correction.ConflictCode);
        dispatcher.DispatchCount.ShouldBe(1);

        string serialized = Serialized(competitor.Problem);
        serialized.ShouldNotContain("project-002", Case.Insensitive);
        serialized.ShouldNotContain("project-003", Case.Insensitive);
        serialized.ShouldNotContain("Wrong project", Case.Insensitive);
        attempts.Records.ShouldNotBeEmpty();

        var limited = RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
            reviewerB.Claims.Where(claim => claim.Value != "project-002"), "test")));
        var undisclosed = await gateway.SubmitAsync(
            Submission(limited, commandB, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC6"), token);
        undisclosed.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        Serialized(undisclosed.Problem).ShouldNotContain("project-002");
        RegressionAuthorityFixture.Principal(reviewerB);
        attempts.Fail = true;
        var unavailable = await gateway.SubmitAsync(
            Submission(reviewerB, commandB, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC7"), token);
        unavailable.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task CompetingAnnotationAndCorrectionOnSameRevisionSlotShouldElectOneWinnerAndConflictCompetitor(bool durable, bool correctionFirst)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        InMemoryCoarseIdempotencyStore memory = new(clock);
        RecordingDispatcher dispatcher = new(beforeAcceptance: (context, _) =>
        {
            if (context.Submission.Request.CommandType == nameof(AddWorkflowResolutionAnnotation))
            {
                context.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>().ScoringReceiptScope = [];
            }
            return Task.CompletedTask;
        });
        Story210AttemptSink attempts = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(new FakeCoarseIdempotencyStateClient(), clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            attempts: new ChatBotAttemptRecorder(clock, attempts));

        var correction = AssociationCorrectionCommand();
        var annotation = new AddWorkflowResolutionAnnotation(
            correction.AssociationId,
            correction.IntakeId,
            "01ARZ3NDEKTSV4RRFFQ69G5FB3",
            "note-ref-001",
            AssociationDecisionSlot.ForRound(correction.AssociationId, correction.SourceVersion),
            correction.SourceVersion,
            "chatbot.association-decision-command.v1");

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(UiReviewer(), correctionFirst ? correction : annotation, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC4"),
            token);
        first.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);

        // Competing annotation targeting the exact same (tenant, associationId, decision, revision) slot must conflict.
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(UiReviewer(), correctionFirst ? annotation : correction, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC5"),
            token);
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem.ShouldNotBeNull();
        conflict.Problem.Status.ShouldBe(409);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoarseStoreShouldDeferReplayIdentityClaimAndRejectLapsedAuthorityForCorrection(bool durable)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        FakeCoarseIdempotencyStateClient state = new();
        IIdempotencyStore store = durable ? new DaprCoarseIdempotencyStore(state, clock) : new InMemoryCoarseIdempotencyStore(clock);

        ClaimsPrincipal reviewer = UiReviewer();
        var command = AssociationCorrectionCommand();
        ChatBotGatewayContext firstContext = new(
            Submission(reviewer, command, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FD1"),
            new ChatBotAuthenticatedActor("actor-alpha", reviewer),
            new ChatBotTenantBinding(BoundTenant));
        CoarseIdempotencyDecision reserved = await store.RecordAdmissionAsync(firstContext, token);
        reserved.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);

        var committedOutcome = new Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FD1",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FD1",
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Correcting,
            AcceptedAt = clock.UtcNow,
        };
        await store.RecordOutcomeAsync(reserved.Metadata, committedOutcome, token);

        // Equivalent retry with a fresh CommandId must receive a deferred ClaimReplayIdentityAsync callback
        // and persist DomainReservation on the identity record when claimed.
        ChatBotGatewayContext retryContext = new(
            Submission(reviewer, command, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FD2"),
            new ChatBotAuthenticatedActor("actor-alpha", reviewer),
            new ChatBotTenantBinding(BoundTenant));
        CoarseIdempotencyDecision replay = await store.RecordAdmissionAsync(retryContext, token);
        replay.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        replay.ClaimReplayIdentityAsync.ShouldNotBeNull();

        await Should.ThrowAsync<ChatBotAuthorityLapsedException>(() => replay.ClaimReplayIdentityAsync!(() => false, token).AsTask());
        var unclaimed = await store.RecordAdmissionAsync(retryContext, token);
        unclaimed.ClaimReplayIdentityAsync.ShouldNotBeNull();
        CoarseIdempotencyDecision? claimConflict = await replay.ClaimReplayIdentityAsync!(() => true, token);
        claimConflict.ShouldBeNull();

        // Reusing the claimed retry CommandId for a conflicting target must collide on identity with DomainReservation metadata intact.
        ChatBotGatewayContext conflictingReuseContext = new(
            Submission(reviewer, AssociationCorrectionCommand(targetProjectId: "project-003"), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FD2"),
            new ChatBotAuthenticatedActor("actor-alpha", reviewer),
            new ChatBotTenantBinding(BoundTenant));
        CoarseIdempotencyDecision reuseConflict = await store.RecordAdmissionAsync(conflictingReuseContext, token);
        reuseConflict.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Conflict);
        reuseConflict.IdentityCollision.ShouldBeTrue();
        reuseConflict.OriginalCommandId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FD1");
        reuseConflict.OriginalAssociationId.ShouldBe(command.AssociationId);
    }

    [Theory]
    [InlineData("missing-kind")]
    [InlineData("duplicate-prior")]
    [InlineData("duplicate-target")]
    [InlineData("wrong-predecessor")]
    [InlineData("unsafe-target")]
    [InlineData("overflow")]
    [InlineData("same-project")]
    public async Task MalformedCorrectionDeniesBeforeReservationAndAuditsWithoutUntrustedReferences(string scenario)
    {
        FixedClock clock = new();
        InMemoryCoarseIdempotencyStore store = new(clock);
        RecordingDispatcher dispatcher = new();
        Story210AttemptSink attempts = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock, idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist(), attempts: new ChatBotAttemptRecorder(clock, attempts));
        var command = AssociationCorrectionCommand();
        var request = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var body = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(command, JsonSerializerOptions.Web)).ShouldNotBeNull().AsObject();
        switch (scenario)
        {
            case "missing-kind": body.Remove("correctionKind"); break;
            case "duplicate-prior": body.Add("PriorProjectId", command.PriorProjectId); break;
            case "duplicate-target": body.Add("TargetProjectId", command.TargetProjectId); break;
            case "wrong-predecessor": body["predecessorAssociationId"] = command.IntakeId; break;
            case "unsafe-target": body["targetProjectId"] = "someone@example.invalid"; break;
            case "overflow": body["sourceVersion"] = long.MaxValue; break;
            case "same-project": body["targetProjectId"] = command.PriorProjectId; break;
        }
        request.Request.Command = JsonSerializer.SerializeToElement(body);
        var result = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        result.Problem.ShouldNotBeNull().Code.ShouldBe(scenario switch
        {
            "duplicate-prior" or "duplicate-target" => ChatBotMessageCodes.AuthorizationDenied,
            "unsafe-target" => ChatBotMessageCodes.AssociationCorrectionTargetUnauthorizedSuppressed,
            _ => ChatBotMessageCodes.CommandContractInvalid,
        });
        dispatcher.DispatchCount.ShouldBe(0);
        store.RecordCount.ShouldBe(0);
        attempts.Records.ShouldHaveSingleItem();
        JsonSerializer.Serialize(attempts.Records).ShouldNotContain("someone@example.invalid");
    }

    /// <summary>The operation identity and the decision slot agree on normalized correction input.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorrectionRetryWithSameIdentityUsesNormalizedRationale(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(new FakeCoarseIdempotencyStateClient(), clock)
                : new InMemoryCoarseIdempotencyStore(clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var first = Submission(UiReviewer(), AssociationCorrectionCommand("Wrong  project"), origin: ChatBotSurfaceOrigin.Ui);
        first.Request.Command = JsonSerializer.SerializeToElement(AssociationCorrectionCommand("Wrong  project"));
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var retry = Submission(UiReviewer(), AssociationCorrectionCommand("Wrong project"),
            origin: ChatBotSurfaceOrigin.Ui, commandId: accepted.CommandId);
        retry.Request.Command = JsonSerializer.SerializeToElement(AssociationCorrectionCommand("Wrong project"), JsonSerializerOptions.Web);
        AssertPreparedOutcome((await gateway.SubmitAsync(retry, token)).Accepted.ShouldNotBeNull(), accepted);

        var changed = Submission(UiReviewer(), AssociationCorrectionCommand("Another project"),
            origin: ChatBotSurfaceOrigin.Ui, commandId: accepted.CommandId);
        (await gateway.SubmitAsync(changed, token)).Problem.ShouldNotBeNull().Status.ShouldBe(409);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectionWireCasingAndEquivalentUnicodeReplayWithSingleEvidenceReference(bool camelCase)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, commandAllowlist: new ChatBotSpineCommandAllowlist());
        var command = AssociationCorrectionCommand("Revue du projet écarté.");
        var request = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        request.Request.Command = JsonSerializer.SerializeToElement(command, camelCase ? JsonSerializerOptions.Web : JsonSerializerOptions.Default);
        var first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        first.IsAccepted.ShouldBeTrue();
        var retry = await gateway.SubmitAsync(Submission(UiReviewer(), AssociationCorrectionCommand("Revue du projet e\u0301carte\u0301."),
            origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FD2"), TestContext.Current.CancellationToken);
        retry.Accepted.ShouldNotBeNull().CommandId.ShouldBe(first.Accepted.ShouldNotBeNull().CommandId);
        audit.Envelopes.ShouldNotBeEmpty();
        audit.Envelopes.ShouldAllBe(envelope =>
            envelope.SourceEvidenceRefs.Count(reference => reference == "evidence-fingerprint:hash-project-002") == 1 &&
            envelope.SourceEvidenceRefs.Count(reference => reference == "correction-source-version:3") == 1);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task CorrectionBlockedByApprovalGateKeepsTheTypedPublicReason()
    {
        RecordingDispatcher dispatcher = new();
        ScriptedApprovalGate gate = new(ChatBotApprovalResult.Blocked(ChatBotRefusalReasonCodes.CorrectedContextInvalidated));
        var gateway = Gateway(dispatcher, approvalGate: gate);
        var result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), AiProposalCommand()), TestContext.Current.CancellationToken);
        gate.Calls.ShouldBe(1);
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AssociationAiContextBlocked);
        DefaultProblemDetailsFactory().CreateAuthorizationProblem(Hexalith.ChatBot.Server.Governance.AiMediation.TaskIntentReasonCodes.StaleCorrectedContext,
            CorrelationId, TaskId).Code.ShouldBe(ChatBotMessageCodes.AssociationAiContextBlocked);
        dispatcher.DispatchCount.ShouldBe(0);
    }

    private sealed class Story210AttemptSink : IChatBotAttemptSink
    {
        public bool Fail { get; set; }

        public List<ChatBotAttemptRecord> Records { get; } = [];

        public ValueTask<bool> RecordAsync(ChatBotAttemptRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return ValueTask.FromResult(!Fail);
        }
    }
}
