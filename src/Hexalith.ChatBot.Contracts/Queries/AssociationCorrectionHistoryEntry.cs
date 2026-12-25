namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>A completed generation from the authorized association history.</summary>
/// <param name="AssociationId">Original association shared by the correction generations.</param>
/// <param name="CorrectionId">Immutable successor correction identity.</param>
/// <param name="PriorProjectId">Project before reassignment.</param>
/// <param name="CorrectedProjectId">Project after reassignment.</param>
/// <param name="OperationId">Original correction operation.</param>
/// <param name="CorrelationId">Original safe correlation.</param>
/// <param name="EstimatedCompletionAtUtc">Deadline frozen at correction time.</param>
/// <param name="Progress">Redacted plan, attempts, dispositions, incidents and final completion.</param>
public sealed record AssociationCorrectionHistoryEntry(
    string AssociationId,
    string CorrectionId,
    string PriorProjectId,
    string CorrectedProjectId,
    string OperationId,
    string CorrelationId,
    DateTimeOffset EstimatedCompletionAtUtc,
    AssociationCorrectionProgress Progress);
