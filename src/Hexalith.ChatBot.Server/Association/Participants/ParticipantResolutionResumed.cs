using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association.Participants;

/// <summary>Links a quarantined predecessor to one new unresolved attempt on the same captured slot.</summary>
public sealed record ParticipantResolutionResumed(
    string ResolutionId, string IntakeId, string SourceMailboxId, string SourceParticipantId,
    string PredecessorWorkflowId, string ParticipantWorkflowId, string EvidenceReference, string EvidenceFingerprint,
    ParticipantResolutionObservation Observation, string FreshEvidenceRef,
    ParticipantResolutionBlockedReason Reason = ParticipantResolutionBlockedReason.UnresolvedParticipant,
    string? SourceRole = null, string? SurfaceOrigin = null) : IEventPayload;
