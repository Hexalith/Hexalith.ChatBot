using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

public sealed record MailboxEmailAssociationCorrected(
    string AssociationId,
    string IntakeId,
    string TenantId,
    string ActorId,
    string ActorType,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    AssociationCorrectionKind CorrectionKind,
    string PriorProjectId,
    string CorrectedProjectId,
    string? CorrectedProjectDisplayName,
    string PredecessorAssociationId,
    string SupersedesAssociationId,
    IReadOnlyList<string> CandidateProjectIds,
    IReadOnlyList<AssociationEvidenceReference> EvidenceRefs,
    IReadOnlyList<AssociationConfidenceInput> ConfidenceInputs,
    double ConfidenceScore,
    AssociationThresholdBand ThresholdBand,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    string ThresholdPolicyVersion,
    string DerivationKernelVersion,
    DateTimeOffset DetectedAt,
    DateTimeOffset CorrectedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string SchemaVersion,
    string CorrelationId,
    string SurfaceOrigin,
    string? CorrectionRationale,
    string CorrectionRationaleRedactionState,
    string PolicySnapshotVersion,
    string DownstreamImpactStatus) : IEventPayload
{
    /// <summary>Whether the effective tenant policy allowed correction evidence at commit.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CorrectionEvidenceEnabled { get; init; }

    /// <summary>Distinct immutable successor correction identifier for this superseding correction.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CorrectionId { get; init; }

    /// <summary>Immutable decision audit proof binding actor, origin, slot, revision, policy, and correlation.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AssociationDecisionAudit? DecisionAudit { get; init; }

    /// <summary>Destination evidence only. Historical flattened corrections lack this proof.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationCandidate>? Candidates { get; init; }

    /// <summary>Immutable owner inventory committed with the correction. Historical events have no inventory.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CorrectionImpactManifest? ImpactManifest { get; init; }
}
