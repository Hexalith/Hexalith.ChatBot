namespace Hexalith.ChatBot.Server.Association;

public sealed record AcknowledgeMailboxAssociationCorrectionStoreInvalidated(
    string AssociationId,
    string CorrectionId,
    string WorkflowInstanceId,
    string StoreKey,
    long SourceVersion,
    string PriorProjectId,
    string CorrectedProjectId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    string Outcome,
    string? FailureReasonCode,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion)
{
    /// <summary>Versioned owner or failed activity receipt. Absent on historical deliveries.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CorrectionImpactProof? ImpactProof { get; init; }
}
