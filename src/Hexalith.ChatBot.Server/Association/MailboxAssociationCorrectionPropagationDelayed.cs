using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

public sealed record MailboxAssociationCorrectionPropagationDelayed(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string CorrectionId,
    string WorkflowInstanceId,
    long SourceVersion,
    string PriorProjectId,
    string CorrectedProjectId,
    DateTimeOffset DelayedAtUtc,
    string ResponsibleOwnerRole,
    string NextSafeAction,
    string ReasonCode,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    string CorrelationId) : IEventPayload
{
    /// <summary>Stable P2 incident identifier retained after late completion.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IncidentId { get; init; }

    /// <summary>Severity of the missed deadline.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Severity { get; init; }

    /// <summary>Digest of the recorded P2 pre-commit audit evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AuditDigest { get; init; }
}
