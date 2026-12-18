namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Returns an assigned deferred association to review after its revisit condition.</summary>
/// <param name="AssociationId">Association workflow identity.</param>
/// <param name="IntakeId">Immutable source intake identity.</param>
/// <param name="CandidateEvidenceFingerprint">Fingerprint of the evidence submitted for revalidation.</param>
/// <param name="SourceVersion">Version of the source evidence.</param>
/// <param name="SchemaVersion">Command schema version.</param>
/// <param name="DecisionSlotId">Stable identity for the operation in this round.</param>
/// <param name="ExpectedRevision">Expected association stream revision.</param>
public sealed record ResumeEmailAssociationReview(
    string AssociationId,
    string IntakeId,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion,
    string DecisionSlotId,
    long ExpectedRevision) : IChatBotCommand;
