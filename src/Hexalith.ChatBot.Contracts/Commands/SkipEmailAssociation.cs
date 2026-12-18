namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Records a proven duplicate or declared exclusion of a received email.</summary>
/// <param name="AssociationId">Association workflow identity.</param>
/// <param name="IntakeId">Immutable source intake identity.</param>
/// <param name="CandidateEvidenceFingerprint">Fingerprint of the evidence submitted for revalidation.</param>
/// <param name="SourceVersion">Version of the source evidence.</param>
/// <param name="SchemaVersion">Command schema version.</param>
/// <param name="DecisionSlotId">Stable identity for the operation in this round.</param>
/// <param name="ExpectedRevision">Expected association stream revision.</param>
/// <param name="Reason">Duplicate or declared exclusion disposition.</param>
/// <param name="EvidenceReference">Reference to the proof of that disposition.</param>
public sealed record SkipEmailAssociation(
    string AssociationId,
    string IntakeId,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion,
    string DecisionSlotId,
    long ExpectedRevision,
    string Reason,
    string EvidenceReference) : IChatBotCommand;
