using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Association.Participants;

/// <summary>Folded history for one immutable source slot in a participant workflow attempt.</summary>
public sealed record ParticipantWorkflowSlot(
    string ResolutionId, string IntakeId, string SourceParticipantId, string WorkflowId,
    string SourceMailboxId, string EvidenceReference, string EvidenceFingerprint, ParticipantResolutionStatus Status,
    ParticipantResolutionObservation? Observation, string? PredecessorWorkflowId = null, string? FreshEvidenceRef = null,
    string? SourceRole = null);
