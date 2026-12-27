using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ParticipantResolutionNotification(
    string TenantId,
    string ResolutionId,
    string IntakeId,
    string SourceMailboxId,
    string SourceParticipantId,
    string? PartyId,
    ParticipantResolutionStatus Status,
    ParticipantResolutionBlockedReason? Reason,
    IReadOnlyList<ParticipantReviewAction> AllowedReviewActions,
    string EvidenceReference,
    string EvidenceFingerprint,
    long SourceVersion,
    DateTimeOffset RecordedAt,
    string CorrelationId,
    MailboxPartyResolutionState? ParticipantType = null,
    string? PartyTenantId = null,
    string? ParticipantWorkflowId = null,
    string? PredecessorWorkflowId = null,
    string? PartyOwnerVersion = null,
    string? SourceRole = null,
    string? SurfaceOrigin = null);
