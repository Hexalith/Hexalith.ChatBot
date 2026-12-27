using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed class ParticipantResolutionProjectionHandler(
    IParticipantResolutionProjectionStore store,
    ISystemClock clock,
    IParticipantDisplayDirectory displayDirectory,
    IProjectConversationProjectionStore? conversationStore = null)
{
    public enum ProjectionOutcome
    {
        Applied,
        Ignored,
    }

    public async Task<ProjectionOutcome> HandleAsync(
        ParticipantResolutionNotification notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        // An older display directory may exist for other consumers. Never copy owner names into this projection.
        _ = displayDirectory;
        ParticipantResolutionView? existing = await store
            .GetAsync(notification.TenantId, notification.ResolutionId, notification.SourceParticipantId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && existing.SourceVersion > notification.SourceVersion)
        {
            return ProjectionOutcome.Ignored;
        }

        if (existing is not null && existing.SourceVersion == notification.SourceVersion)
        {
            if (conversationStore is not null)
            {
                await conversationStore.UpsertParticipantResolutionAsync(existing, cancellationToken).ConfigureAwait(false);
            }

            return ProjectionOutcome.Ignored;
        }

        bool proven = notification.Status == ParticipantResolutionStatus.Resolved &&
            notification.PartyTenantId == notification.TenantId &&
            notification.ParticipantType is MailboxPartyResolutionState.ResolvedInternal or MailboxPartyResolutionState.ResolvedExternal;
        ProjectConversationParticipantDisplayKind kind = proven
            ? notification.ParticipantType == MailboxPartyResolutionState.ResolvedInternal
                ? ProjectConversationParticipantDisplayKind.InternalParticipant
                : ProjectConversationParticipantDisplayKind.ExternalParticipant
            : ProjectConversationParticipantDisplayKind.UnresolvedParticipant;
        ParticipantResolutionStatus status = notification.Status == ParticipantResolutionStatus.Resolved && !proven
            ? ParticipantResolutionStatus.Unresolved : notification.Status;

        string? safeSourceRole = notification.SourceRole is "sender" or "recipient"
            ? notification.SourceRole
            : existing?.SourceRole;
        string? safePartyOwnerVersion = proven && ParticipantResolutionMetadata.Safe(notification.PartyOwnerVersion)
            ? notification.PartyOwnerVersion
            : null;
        string safeSurfaceOrigin = ParticipantResolutionProjectionTranslator.NormalizeSurfaceOrigin(notification.SurfaceOrigin)
            ?? ParticipantResolutionProjectionTranslator.NormalizeSurfaceOrigin(existing?.SurfaceOrigin)
            ?? "mailbox";

        ParticipantResolutionView view = new(
            notification.TenantId,
            notification.ResolutionId,
            notification.IntakeId,
            notification.SourceMailboxId,
            notification.SourceParticipantId,
            proven ? notification.PartyId : null,
            status,
            status == ParticipantResolutionStatus.Unresolved
                ? notification.Reason ?? ParticipantResolutionBlockedReason.DirectoryDegraded : notification.Reason,
            status switch
            {
                ParticipantResolutionStatus.Unresolved => ParticipantResolutionMetadata.UnresolvedReviewActions,
                ParticipantResolutionStatus.Quarantined => [ParticipantReviewAction.Resume],
                _ => [],
            },
            kind,
            string.Empty,
            notification.EvidenceReference,
            notification.EvidenceFingerprint,
            ParticipantResolutionView.CurrentSchemaVersion,
            ParticipantResolutionView.MailboxSourceProvenance,
            ParticipantResolutionView.CurrentDerivationKernelVersion,
            ParticipantResolutionView.MetadataOnlyRedactionState,
            ParticipantResolutionView.CollaborationRetentionClass,
            notification.SourceVersion,
            notification.CorrelationId,
            existing?.RecordedAt ?? notification.RecordedAt,
            clock.UtcNow,
            notification.ParticipantWorkflowId ?? existing?.ParticipantWorkflowId,
            notification.PredecessorWorkflowId ?? existing?.PredecessorWorkflowId,
            safeSourceRole,
            safePartyOwnerVersion,
            safeSurfaceOrigin);

        await store.SaveAsync(view, cancellationToken).ConfigureAwait(false);
        if (conversationStore is not null)
        {
            await conversationStore.UpsertParticipantResolutionAsync(view, cancellationToken).ConfigureAwait(false);
        }

        return ProjectionOutcome.Applied;
    }

}
