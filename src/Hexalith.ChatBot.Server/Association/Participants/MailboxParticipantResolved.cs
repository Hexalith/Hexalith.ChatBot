using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association.Participants;

public sealed record MailboxParticipantResolved(
    string ResolutionId,
    string IntakeId,
    string SourceParticipantId,
    string PartyId,
    string PartyTenantId,
    string EvidenceReference,
    string EvidenceFingerprint,
    string SourceMailboxId,
    string SourceProvenance,
    string DerivationKernelVersion,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string? ParticipantWorkflowId = null,
    ParticipantResolutionObservation? Observation = null,
    MailboxPartyResolutionState? ParticipantType = null,
    string? PartyOwnerVersion = null,
    string? PartyEvidenceRef = null,
    string? SourceRole = null,
    string? SurfaceOrigin = null) : IEventPayload;
