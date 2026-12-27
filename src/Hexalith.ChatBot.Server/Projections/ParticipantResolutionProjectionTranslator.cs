using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Projections;

internal static class ParticipantResolutionProjectionTranslator
{
    public static readonly string ResolvedEventType = typeof(MailboxParticipantResolved).FullName!;
    public static readonly string UnresolvedEventType = typeof(MailboxParticipantUnresolved).FullName!;

    public static readonly string DispositionedEventType = typeof(ParticipantResolutionDispositioned).FullName!;
    public static readonly string ResumedEventType = typeof(ParticipantResolutionResumed).FullName!;

    internal static bool IsParticipantEvent(string? type) => type == ResolvedEventType || type == UnresolvedEventType ||
        type == DispositionedEventType || type == ResumedEventType;

    public static ParticipantResolutionNotification? TryCreateNotification(PublishedParticipantResolutionEvent? published)
    {
        if (published is null || published.Domain != ChatBotEventStore.DomainName ||
            !ParticipantResolutionMetadata.Safe(published.TenantId) || published.TenantId == "system" ||
            !ParticipantResolutionMetadata.Safe(published.AggregateId) ||
            (published.ResolutionId is not null && published.ResolutionId != published.AggregateId) ||
            !ParticipantResolutionMetadata.Safe(published.IntakeId) ||
            !ParticipantResolutionMetadata.Safe(published.SourceMailboxId) ||
            !ParticipantResolutionMetadata.Safe(published.SourceParticipantId) ||
            !ParticipantResolutionMetadata.Safe(published.EvidenceReference) ||
            !ParticipantResolutionMetadata.Safe(published.EvidenceFingerprint) ||
            published.SequenceNumber <= 0 || !IsParticipantEvent(published.EventTypeName))
        {
            return null;
        }

        bool resolved = published.EventTypeName == ResolvedEventType && published.PartyTenantId == published.TenantId &&
            ParticipantResolutionMetadata.PartyMatchesTenant(published.PartyId, published.TenantId!) && ParticipantResolutionMetadata.Safe(published.PartyOwnerVersion) &&
            ParticipantResolutionMetadata.Safe(published.PartyEvidenceRef) &&
            published.Observation is { PolicySnapshot: not "unavailable" } &&
            published.ParticipantType is MailboxPartyResolutionState.ResolvedInternal or MailboxPartyResolutionState.ResolvedExternal;
        ParticipantResolutionStatus status = resolved ? ParticipantResolutionStatus.Resolved :
            published.EventTypeName == DispositionedEventType && published.Status is ParticipantResolutionStatus.Rejected or ParticipantResolutionStatus.Quarantined
                ? published.Status.GetValueOrDefault() : ParticipantResolutionStatus.Unresolved;

        if (published.EventTypeName == DispositionedEventType && status == ParticipantResolutionStatus.Unresolved) { return null; }

        ParticipantResolutionBlockedReason? reason = resolved ? null :
            published.Reason is { } known && Enum.IsDefined(known) ? known : ParticipantResolutionBlockedReason.DirectoryDegraded;
        IReadOnlyList<ParticipantReviewAction> actions = status switch
        {
            ParticipantResolutionStatus.Unresolved => ParticipantResolutionMetadata.UnresolvedReviewActions,
            ParticipantResolutionStatus.Quarantined => [ParticipantReviewAction.Resume],
            _ => [],
        };

        string? safeSourceRole = published.SourceRole is "sender" or "recipient"
            ? published.SourceRole
            : null;
        string? safeOrigin = NormalizeSurfaceOrigin(published.SurfaceOrigin);

        return new(published.TenantId!, published.AggregateId!, published.IntakeId!, published.SourceMailboxId!, published.SourceParticipantId!,
            resolved ? published.PartyId : null, status, reason, actions, published.EvidenceReference!,
            published.EvidenceFingerprint!, published.SequenceNumber, published.Timestamp,
            MailboxAssociationContextFold.SafeCorrelation(published.CorrelationId),
            resolved ? published.ParticipantType : null, resolved ? published.PartyTenantId : null,
            ParticipantResolutionMetadata.ValidWorkflow(published.ParticipantWorkflowId) ? published.ParticipantWorkflowId : null,
            ParticipantResolutionMetadata.ValidWorkflow(published.PredecessorWorkflowId) ? published.PredecessorWorkflowId : null,
            resolved && ParticipantResolutionMetadata.Safe(published.PartyOwnerVersion) ? published.PartyOwnerVersion : null,
            safeSourceRole,
            safeOrigin);
    }

    internal static string? NormalizeSurfaceOrigin(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "ui" or "api" or "cli" or "mcp" or "worker" or "mailbox" or "ai" or "service" or "system" => value.Trim().ToLowerInvariant(),
            "workflow" => "system",
            _ => null,
        };
}
