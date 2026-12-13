namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Opaque evidence for one captured participant slot.
/// Address and display name are legacy input fields and must be absent in admitted and recorded resolution data.
/// </summary>
public sealed record MailboxParticipantSourceReference(
    string SourceParticipantId,
    string Role,
    string EvidenceReference,
    string EvidenceFingerprint,
    string? AddressEvidence = null,
    string? DisplayNameEvidence = null);
