namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Creates a linked unresolved successor after the governed stage has fetched fresh owner evidence.</summary>
public sealed record ResumeParticipantResolutionReview(
    string ResolutionId, string IntakeId, string SourceMailboxId, string ParticipantWorkflowId, string SourceParticipantId,
    string SuccessorWorkflowId, long ExpectedRevision,
    ParticipantResolutionObservation? Observation = null, string? FreshEvidenceRef = null) : IChatBotCommand;
