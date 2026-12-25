namespace Hexalith.ChatBot.Server.Association;

public sealed record DelayMailboxAssociationCorrectionPropagation(
    string AssociationId,
    string CorrectionId,
    string WorkflowInstanceId,
    long SourceVersion,
    DateTimeOffset DelayedAtUtc,
    string ResponsibleOwnerRole,
    string NextSafeAction,
    string ReasonCode,
    string SchemaVersion)
{
    /// <summary>Digest of the recorded P2 pre-commit audit evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AuditDigest { get; init; }
}
