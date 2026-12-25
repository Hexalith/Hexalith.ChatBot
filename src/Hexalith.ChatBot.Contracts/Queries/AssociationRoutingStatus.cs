using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Metadata-only routing status for an email association workflow.
/// </summary>
public sealed record AssociationRoutingStatus(
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    LifecycleState LifecycleState,
    AssociationScoringOutcome Outcome,
    AssociationThresholdBand ThresholdBand,
    double ConfidenceScore,
    IReadOnlyList<AssociationReasonCode> ReasonCodes,
    IReadOnlyList<AssociationCandidate> Candidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    string ThresholdPolicyVersion,
    IReadOnlyList<AssociationEvidenceReference> EvidenceRefs,
    string KernelVersion,
    DateTimeOffset DetectedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    IReadOnlyList<string> DisabledActionReasonCodes,
    IReadOnlyList<string> NextActionReasonCodes,
    AssociationDecisionKind? DecisionKind = null,
    DateTimeOffset? DecidedAt = null,
    string? DecisionActorId = null,
    string? DecisionActorType = null,
    string? DecisionNoteRedactionState = null,
    string? CorrectedProjectId = null,
    string? PriorProjectId = null,
    string? PredecessorAssociationId = null,
    string? SupersedesAssociationId = null,
    string? SupersededByAssociationId = null,
    string? SupersedingCorrectionId = null,
    string? SupersedingCorrectionLink = null,
    bool CorrectionPanelAvailable = false,
    AssociationCorrectionKind? CorrectionKind = null,
    DateTimeOffset? CorrectedAt = null,
    string? CorrectionActorId = null,
    string? CorrectionActorType = null,
    string? CorrectionRationaleRedactionState = null,
    string? DownstreamImpactStatus = null,
    string? PropagationStatus = null,
    int? PropagationProgressNumerator = null,
    int? PropagationProgressDenominator = null,
    DateTimeOffset? PropagationEstimatedCompletionAtUtc = null,
    bool IsCorrectedContextStale = false,
    string? ResponsibleOwnerRole = null,
    string? SafeNextAction = null,
    string? WorkflowInstanceId = null,
    IReadOnlyList<string>? RequiredStoreKeys = null,
    IReadOnlyList<string>? CompletedStoreKeys = null,
    IReadOnlyList<string>? FailedStoreKeys = null,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    string? RoutingReason = null)
{
    /// <summary>The Project currently associated with the source, independent of correction history.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CurrentProjectId { get; init; }

    /// <summary>Active destinations independently authorized for correction on the current revision.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? CorrectionTargetProjectIds { get; init; }

    /// <summary>Canonical decision that can be annotated from the confidential review surface.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DecisionEnvelopeId { get; init; }

    /// <summary>Immutable source binding for a decision with no selected candidate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DecisionEvidenceFingerprint { get; init; }

    /// <summary>Whether this reviewer owns a deferral whose revisit time has arrived.</summary>
    public bool CanResume { get; init; }

    /// <summary>Stable operation for the current correction or, before correction, the scoring request.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationId { get; init; }

    /// <summary>Frozen obligations, outcomes and incidents for the authorized correction.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssociationCorrectionProgress? CorrectionProgress { get; init; }

    /// <summary>Earlier completed corrections in revision order, only with authority over every involved Project.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationCorrectionHistoryEntry>? CorrectionHistory { get; init; }

    /// <summary>Whether scoring still awaits completion while the association remains in review.</summary>
    public bool ScoringPending { get; init; }

    /// <summary>Gets the authorized intake projection status when the source link was verified.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MailboxAssociationContextStatus? MailboxAssociationContext { get; init; }

    /// <summary>Gets inspectable M1 correction-derived learned-signal evaluations when present.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationLearnedSignalProvenance>? LearnedSignalEvaluations { get; init; }
}
