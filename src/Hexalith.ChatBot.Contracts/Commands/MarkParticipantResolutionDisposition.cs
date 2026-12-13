using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Rejects or quarantines one unresolved participant in the existing workflow.</summary>
public sealed record MarkParticipantResolutionDisposition(
    string ResolutionId, string IntakeId, string ParticipantWorkflowId, string SourceParticipantId,
    long ExpectedRevision, ParticipantResolutionStatus Disposition,
    [property: JsonConverter(typeof(ParticipantDispositionReasonJsonConverter))] ParticipantResolutionBlockedReason Reason) : IChatBotCommand;
