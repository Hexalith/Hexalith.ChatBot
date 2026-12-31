using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

public sealed record MailboxEmailAssociatedToProject(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string ProjectId,
    string? ProjectDisplayName,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    IReadOnlyList<AssociationEvidenceReference> EvidenceRefs,
    IReadOnlyList<AssociationConfidenceInput> ConfidenceInputs,
    double ConfidenceScore,
    AssociationThresholdBand ThresholdBand,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    string ActorId = "system",
    string ActorType = "system",
    string DecisionKind = "associate",
    string SurfaceOrigin = "worker",
    DateTimeOffset DecidedAt = default,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    string? RoutingReason = null,
    AssociationRoutingAudit? RoutingAudit = null,
    IReadOnlyList<AssociationExclusion>? Exclusions = null) : IEventPayload
{
    /// <summary>Inspectable M1 correction-derived learned-signal evaluations recorded during scoring.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationLearnedSignalProvenance>? LearnedSignalEvaluations { get; init; }

    /// <summary>Active auto-association high threshold (<c>T_high</c>) from the versioned policy snapshot used at scoring time.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? ActiveHighThreshold { get; init; }
}
