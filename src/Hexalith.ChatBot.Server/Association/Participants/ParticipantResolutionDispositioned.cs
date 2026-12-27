using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association.Participants;

/// <summary>Records a human disposition without replacing prior outcomes.</summary>
public sealed record ParticipantResolutionDispositioned(
    string ResolutionId, string IntakeId, string SourceMailboxId, string SourceParticipantId, string ParticipantWorkflowId,
    ParticipantResolutionStatus Status, ParticipantResolutionBlockedReason Reason, string EvidenceReference,
    string EvidenceFingerprint, string ActorId, string CorrelationId,
    string? SourceRole = null, string? SurfaceOrigin = null) : IEventPayload;
