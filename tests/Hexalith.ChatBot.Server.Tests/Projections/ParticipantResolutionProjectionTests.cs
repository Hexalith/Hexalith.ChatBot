using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Projections;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

public sealed class ParticipantResolutionProjectionTests
{
    private const string Tenant = "tenant-alpha";
    private const string OtherTenant = "tenant-beta";
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string SourceMailboxId = "controlled-mailbox-001";
    private const string SourceParticipantId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset RecordedAt = new(2026, 5, 31, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandlerShouldProjectTenantPartitionedMetadataOnlyState()
    {
        InMemoryParticipantResolutionProjectionStore store = new();
        ParticipantResolutionProjectionHandler handler = new(store, new FixedClock(), new FakeParticipantDisplayDirectory());

        ParticipantResolutionProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(
            Notification(sourceVersion: 1),
            TestContext.Current.CancellationToken);

        outcome.ShouldBe(ParticipantResolutionProjectionHandler.ProjectionOutcome.Applied);
        ParticipantResolutionView view = (await store.GetAsync(Tenant, ResolutionId, SourceParticipantId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.TenantId.ShouldBe(Tenant);
        view.IntakeId.ShouldBe(IntakeId);
        view.SourceMailboxId.ShouldBe(SourceMailboxId);
        view.PartyId.ShouldBe("tenant-alpha:parties:party-001");
        view.Status.ShouldBe(ParticipantResolutionStatus.Resolved);
        view.DisplayKind.ShouldBe(ProjectConversationParticipantDisplayKind.InternalParticipant);
        view.SafeDisplayLabel.ShouldBeEmpty();
        view.RedactionState.ShouldBe(ParticipantResolutionView.MetadataOnlyRedactionState);
        view.CorrelationId.ShouldBe(CorrelationId);
        (await store.GetAsync(OtherTenant, ResolutionId, SourceParticipantId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task HandlerShouldIgnoreDuplicateOrStaleNotifications()
    {
        InMemoryParticipantResolutionProjectionStore store = new();
        ParticipantResolutionProjectionHandler handler = new(store, new FixedClock(), new FakeParticipantDisplayDirectory());

        _ = await handler.HandleAsync(Notification(2), TestContext.Current.CancellationToken);
        ParticipantResolutionProjectionHandler.ProjectionOutcome stale = await handler.HandleAsync(Notification(1), TestContext.Current.CancellationToken);

        stale.ShouldBe(ParticipantResolutionProjectionHandler.ProjectionOutcome.Ignored);
        ParticipantResolutionView view = (await store.GetAsync(Tenant, ResolutionId, SourceParticipantId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(2);
    }

    [Fact]
    public async Task HandlerShouldNotBakeEnglishFallbackWhenSafeDisplayLabelIsUnavailable()
    {
        InMemoryParticipantResolutionProjectionStore store = new();
        ParticipantResolutionProjectionHandler handler = new(store, new FixedClock(), new FakeParticipantDisplayDirectory(null));

        _ = await handler.HandleAsync(Notification(1), TestContext.Current.CancellationToken);

        ParticipantResolutionView view = (await store.GetAsync(Tenant, ResolutionId, SourceParticipantId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.DisplayKind.ShouldBe(ProjectConversationParticipantDisplayKind.InternalParticipant);
        view.SafeDisplayLabel.ShouldBeEmpty();
    }

    [Fact]
    public static void TranslatorShouldDeriveSafeNotificationFromVerifiedEnvelope()
    {
        ParticipantResolutionNotification notification =
            ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(3)).ShouldNotBeNull();

        notification.TenantId.ShouldBe(Tenant);
        notification.ResolutionId.ShouldBe(ResolutionId);
        notification.SourceMailboxId.ShouldBe(SourceMailboxId);
        notification.SourceVersion.ShouldBe(3);
        notification.Status.ShouldBe(ParticipantResolutionStatus.Resolved);
        notification.AllowedReviewActions.ShouldBeEmpty();
        notification.CorrelationId.ShouldBe(CorrelationId);

        ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(3) with { Domain = "folders" }).ShouldBeNull();
        ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(0)).ShouldBeNull();
    }

    [Fact]
    public static void ForeignOrLegacyPartyProofProjectsOnlyUnresolvedMetadata()
    {
        var other = ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(3) with { PartyTenantId = OtherTenant });
        other.ShouldNotBeNull().PartyId.ShouldBeNull();
        other.Status.ShouldBe(ParticipantResolutionStatus.Unresolved);
        other.AllowedReviewActions.ShouldNotContain(ParticipantReviewAction.CreatePending);
        var legacy = ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(3) with { Observation = null });
        legacy.ShouldNotBeNull().PartyId.ShouldBeNull();
        legacy.Status.ShouldBe(ParticipantResolutionStatus.Unresolved);
    }

    [Fact]
    public async Task ResumedProjectionKeepsTheResolutionRootAndRetainsWorkflowLinksSeparately()
    {
        const string successor = "01ARZ3NDEKTSV4RRFFQ69G5FB0";
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryParticipantResolutionProjectionStore store = new();
        ParticipantResolutionProjectionHandler handler = new(store, new FixedClock(), new FakeParticipantDisplayDirectory());
        var notification = ParticipantResolutionProjectionTranslator.TryCreateNotification(PublishedResolved(3) with
        {
            EventTypeName = ParticipantResolutionProjectionTranslator.ResumedEventType,
            PartyId = null,
            Reason = ParticipantResolutionBlockedReason.DirectoryDegraded,
            ParticipantWorkflowId = successor,
            PredecessorWorkflowId = ResolutionId,
        }).ShouldNotBeNull();
        _ = await handler.HandleAsync(notification, token);
        var participant = (await store.GetAsync(Tenant, ResolutionId, SourceParticipantId, token)).ShouldNotBeNull();

        InMemoryAssociationProjectionStore associations = new();
        var associated = AssociationProjectionTranslator.TryCreateNotification(AssociationProjectionTests.Published(1)).ShouldNotBeNull();
        _ = await new AssociationProjectionHandler(associations, new FixedClock()).HandleAsync(associated, token);
        var association = (await associations.GetAsync(Tenant, associated.AssociationId, token)).ShouldNotBeNull();
        var item = ProjectConversationItemView.FromParticipant(participant, ProjectConversationItemView.FromAssociation(association).ShouldNotBeNull());

        participant.ParticipantWorkflowId.ShouldBe(successor);
        participant.PredecessorWorkflowId.ShouldBe(ResolutionId);
        (await store.GetAsync(Tenant, successor, SourceParticipantId, token)).ShouldBeNull();
        item.ParticipantResolutionId.ShouldBe(ResolutionId);
        item.ParticipantStatus.ShouldBe(ParticipantResolutionStatus.Unresolved);
        item.ParticipantBlockedReason.ShouldBe(ParticipantResolutionBlockedReason.DirectoryDegraded);
        item.SafeNextAction.ShouldBe("review-participant-evidence");
        item.PartyId.ShouldBeNull();
    }

    private static ParticipantResolutionNotification Notification(long sourceVersion)
        => new(
            Tenant,
            ResolutionId,
            IntakeId,
            SourceMailboxId,
            SourceParticipantId,
            "tenant-alpha:parties:party-001",
            ParticipantResolutionStatus.Resolved,
            null,
            [],
            "mailbox:intake:sender",
            "evidence-sha256",
            sourceVersion,
            RecordedAt,
            CorrelationId, MailboxPartyResolutionState.ResolvedInternal, Tenant);

    internal static PublishedParticipantResolutionEvent PublishedResolved(long sourceVersion)
        => new(
            Tenant,
            "chatbot",
            ResolutionId,
            ParticipantResolutionProjectionTranslator.ResolvedEventType,
            sourceVersion,
            CorrelationId,
            "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            RecordedAt,
            IntakeId,
            SourceMailboxId,
            SourceParticipantId,
            "tenant-alpha:parties:party-001",
            null,
            null,
            "mailbox:intake:sender",
            "evidence-sha256", ResolutionId, Tenant, MailboxPartyResolutionState.ResolvedInternal,
            "owner-revision-17", "owner-proof", new("reviewer", RecordedAt, "tenant-policy-v2", "capture-hash", CorrelationId));

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 5, 31, 9, 0, 0, TimeSpan.Zero);
    }

    private sealed class FakeParticipantDisplayDirectory(string? safeDisplayLabel = "Internal participant") : IParticipantDisplayDirectory
    {
        public Task<ParticipantDisplaySnapshot> GetSafeDisplayAsync(
            string tenantId,
            string partyId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ParticipantDisplaySnapshot(
                ProjectConversationParticipantDisplayKind.InternalParticipant,
                safeDisplayLabel));
    }
}
