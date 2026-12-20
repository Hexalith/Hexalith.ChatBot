using System.Security.Claims;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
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
        RecordingDispatcher dispatcher = new();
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

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(reviewerA, commandA, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC1"),
            token);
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
    }

    [Fact]
    public async Task CompetingAnnotationAndCorrectionOnSameRevisionSlotShouldElectOneWinnerAndConflictCompetitor()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        InMemoryCoarseIdempotencyStore memory = new(clock);
        RecordingDispatcher dispatcher = new();
        Story210AttemptSink attempts = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            clock: clock,
            idempotencyStore: memory,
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
            Submission(UiReviewer(), correction, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC4"),
            token);
        first.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);

        // Competing annotation targeting the exact same (tenant, associationId, decision, revision) slot must conflict.
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(UiReviewer(), annotation, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FC5"),
            token);
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem.ShouldNotBeNull();
        conflict.Problem.Status.ShouldBe(409);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DaprCoarseIdempotencyStore_ShouldDeferReplayIdentityClaimAndStoreDomainReservationForCorrection()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, clock);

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

    private sealed class Story210AttemptSink : IChatBotAttemptSink
    {
        public List<ChatBotAttemptRecord> Records { get; } = [];

        public ValueTask<bool> RecordAsync(ChatBotAttemptRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return ValueTask.FromResult(true);
        }
    }
}
