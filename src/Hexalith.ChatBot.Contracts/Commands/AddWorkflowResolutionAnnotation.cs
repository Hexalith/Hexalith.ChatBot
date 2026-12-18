namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Appends protected human rationale to an existing decision envelope.</summary>
/// <param name="AssociationId">Association workflow identity.</param>
/// <param name="IntakeId">Immutable source intake identity.</param>
/// <param name="EnvelopeId">Canonical decision envelope to annotate.</param>
/// <param name="NoteReference">Protected rationale reference.</param>
/// <param name="DecisionSlotId">Stable identity for the operation in this round.</param>
/// <param name="ExpectedRevision">Expected association stream revision.</param>
/// <param name="SchemaVersion">Command schema version.</param>
public sealed record AddWorkflowResolutionAnnotation(
    string AssociationId,
    string IntakeId,
    string EnvelopeId,
    string NoteReference,
    string DecisionSlotId,
    long ExpectedRevision,
    string SchemaVersion) : IChatBotCommand;
