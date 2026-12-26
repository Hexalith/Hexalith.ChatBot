namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Creates a new audit-linked association workflow from a terminal <c>Rejected</c>, <c>Failed</c>,
/// or <c>Skipped</c> association without reopening or overwriting the closed predecessor stream.
/// </summary>
/// <param name="PredecessorAssociationId">Closed terminal association workflow ULID.</param>
/// <param name="SuccessorAssociationId">Declared new association workflow ULID (must match reserved skip successor when predecessor is Skipped).</param>
/// <param name="IntakeId">Immutable source intake ULID.</param>
/// <param name="CandidateEvidenceFingerprint">Immutable source capture or candidate evidence digest.</param>
/// <param name="SourceVersion">Version of the source evidence.</param>
/// <param name="SchemaVersion">Command schema version.</param>
/// <param name="DecisionSlotId">Stable decision slot binding the predecessor terminal round.</param>
/// <param name="ExpectedRevision">Expected predecessor association stream revision.</param>
/// <param name="Reason">Explicit authorized rationale for creating the successor workflow.</param>
/// <param name="PredecessorDecisionEnvelopeId">Canonical audit envelope ULID of the terminal predecessor decision or failure.</param>
public sealed record ReprocessEmailAssociation(
    string PredecessorAssociationId,
    string SuccessorAssociationId,
    string IntakeId,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion,
    string DecisionSlotId,
    long ExpectedRevision,
    string Reason,
    string PredecessorDecisionEnvelopeId) : IChatBotCommand;
