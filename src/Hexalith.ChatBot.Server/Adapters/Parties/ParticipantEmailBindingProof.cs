using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Adapters.Parties;

/// <summary>Exact owner response contract for a current, unique email binding. No production producer is available.</summary>
internal sealed record ParticipantEmailBindingProof(
    string TenantId, string SourceParticipantId, string RequestFingerprint, string EvidenceReference,
    string PartyId, string OwnerVersion, MailboxPartyResolutionState ParticipantType,
    bool Unique, bool Eligible, DateTimeOffset ObservedAt, DateTimeOffset ExpiresAt);
