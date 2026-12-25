using System.Text.Json.Serialization;

using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

public sealed record MailboxAssociationCorrectionStoreInvalidated(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string CorrectionId,
    string StoreKey,
    string WorkflowInstanceId,
    long SourceVersion,
    string PriorProjectId,
    string CorrectedProjectId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    [property: JsonPropertyName("storeOutcome")] string Outcome,
    string? FailureReasonCode,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    string CorrelationId) : IEventPayload
{
    /// <summary>Versioned owner or failed activity receipt. Absent on historical deliveries.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CorrectionImpactProof? ImpactProof { get; init; }
}
