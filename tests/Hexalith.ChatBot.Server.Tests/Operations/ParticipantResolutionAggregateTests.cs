using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Operations;

public static class ParticipantResolutionAggregateTests
{
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string Successor = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string Correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly string Sender = new('A', 64);
    private static readonly string Recipient = new('B', 64);
    private static readonly string Fingerprint = new('C', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public static void ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate()
    {
        DomainResult result = GovernedOperationAggregate.Handle(Command(), null, Envelope());
        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(2);

        var resolved = result.Events[0].ShouldBeOfType<MailboxParticipantResolved>();
        resolved.SourceParticipantId.ShouldBe(Sender);
        resolved.PartyTenantId.ShouldBe("tenant-alpha");
        resolved.PartyOwnerVersion.ShouldBe("party-revision-42");
        resolved.SourceVersion.ShouldBe(1);
        resolved.Observation!.PolicySnapshot.ShouldBe("policy-v2");
        resolved.Observation.CorrelationId.ShouldBe(Correlation);
        var unresolved = result.Events[1].ShouldBeOfType<MailboxParticipantUnresolved>();
        unresolved.SourceParticipantId.ShouldBe(Recipient);
        unresolved.SourceVersion.ShouldBe(2);
        unresolved.AllowedReviewActions.ShouldNotContain(ParticipantReviewAction.CreatePending);
        JsonSerializer.Serialize(result.Events).ShouldNotContain("@");
        GovernedOperationAggregate.Handle(Command(), null, Envelope("tenant-beta")).IsNoOp.ShouldBeTrue();
    }

    [Fact]
    public static void DuplicateExtraMissingAndMismatchedSlotsChangeNothing()
    {
        var command = Command();
        GovernedOperationAggregate.Handle(command with { UnresolvedParticipants = [] }, null, Envelope()).IsNoOp.ShouldBeTrue();
        GovernedOperationAggregate.Handle(command with
        {
            UnresolvedParticipants = [command.UnresolvedParticipants[0] with { SourceParticipantId = Sender }],
        }, null, Envelope()).IsNoOp.ShouldBeTrue();
        GovernedOperationAggregate.Handle(command with
        {
            UnresolvedParticipants = [command.UnresolvedParticipants[0] with { EvidenceReference = "another-slot" }],
        }, null, Envelope()).IsNoOp.ShouldBeTrue();
        GovernedOperationAggregate.Handle(command with
        {
            SourceParticipants = [command.SourceParticipants[0] with { AddressEvidence = "forged@example.test" }, command.SourceParticipants[1]],
        }, null, Envelope()).IsNoOp.ShouldBeTrue();
        GovernedOperationAggregate.Handle(command with
        {
            Observation = command.Observation! with { PolicySnapshot = "unavailable" },
        }, null, Envelope()).IsNoOp.ShouldBeTrue();
    }

    [Fact]
    public static void QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts()
    {
        var state = new GovernedOperationState();
        var command = Command();
        var initial = GovernedOperationAggregate.Handle(command, state, Envelope());
        state.Apply(initial.Events[0].ShouldBeOfType<MailboxParticipantResolved>());
        state.Apply(initial.Events[1].ShouldBeOfType<MailboxParticipantUnresolved>());
        var mark = new MarkParticipantResolutionDisposition(ResolutionId, IntakeId, ResolutionId, Recipient, 2,
            ParticipantResolutionStatus.Quarantined, ParticipantResolutionBlockedReason.AmbiguousMatch);
        GovernedOperationAggregate.Handle(mark with { ExpectedRevision = 1 }, state, Envelope()).IsNoOp.ShouldBeTrue();
        GovernedOperationAggregate.Handle(mark with { SourceParticipantId = Sender }, state, Envelope()).IsNoOp.ShouldBeTrue();
        state.Apply(GovernedOperationAggregate.Handle(mark, state, Envelope()).Events.Single().ShouldBeOfType<ParticipantResolutionDispositioned>());
        GovernedOperationAggregate.Handle(mark, state, Envelope()).IsNoOp.ShouldBeTrue();
        var resume = new ResumeParticipantResolutionReview(ResolutionId, IntakeId, "mailbox-001", ResolutionId, Recipient, Successor,
            3, command.Observation! with { ObservedAt = Now.AddMinutes(1) }, "fresh-owner-evidence");
        GovernedOperationAggregate.Handle(resume with { FreshEvidenceRef = null }, state, Envelope()).IsNoOp.ShouldBeTrue();
        state.Apply(GovernedOperationAggregate.Handle(resume, state, Envelope()).Events.Single().ShouldBeOfType<ParticipantResolutionResumed>());
        state.FindParticipantSlot(ResolutionId, Recipient)!.Status.ShouldBe(ParticipantResolutionStatus.Quarantined);
        state.FindParticipantSlot(Successor, Recipient)!.Status.ShouldBe(ParticipantResolutionStatus.Unresolved);
        state.FindParticipantSlot(Successor, Recipient)!.PredecessorWorkflowId.ShouldBe(ResolutionId);
        state.HasParticipantSuccessor(ResolutionId, Recipient).ShouldBeTrue();
        GovernedOperationAggregate.Handle(resume with { ExpectedRevision = 4 }, state, Envelope()).IsNoOp.ShouldBeTrue();
        state.LastAppliedSourceVersion.ShouldBe(4);
    }

    private static ResolveMailboxMessageParticipants Command()
        => new(ResolutionId, IntakeId, "mailbox-001",
            [new(Sender, "sender", $"mailbox-slot:{Sender}", Fingerprint), new(Recipient, "recipient", $"mailbox-slot:{Recipient}", Fingerprint)],
            [new(Sender, "party-001", "tenant-alpha", $"mailbox-slot:{Sender}", Fingerprint, ParticipantResolutionStatus.Resolved,
                MailboxPartyResolutionState.ResolvedInternal, "party-revision-42", "owner-evidence")],
            [new(Recipient, $"mailbox-slot:{Recipient}", Fingerprint, ParticipantResolutionBlockedReason.NotFound, [])],
            ParticipantResolutionMetadata.Kernel, Observation: new("actor-alpha", Now, "policy-v2", Fingerprint, Correlation));

    private static CommandEnvelope Envelope(string tenant = "tenant-alpha")
        => new("operation-id", tenant, "chatbot", ResolutionId, nameof(ResolveMailboxMessageParticipants), [], Correlation, null, "actor-alpha", null);
}
