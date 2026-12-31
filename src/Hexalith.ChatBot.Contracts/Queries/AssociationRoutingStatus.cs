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

    /// <summary>Stable decision slot identifier of the latest recorded disposition, used for linked reprocess handoff.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DecisionSlotId { get; init; }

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

    /// <summary>Reserved or materialized successor association workflow ULID for terminal skip/reprocess lineage.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SuccessorAssociationId { get; init; }

    /// <summary>Whether authorized reprocessing is permitted from the current terminal association state.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CanReprocess { get; init; }

    /// <summary>Whether the association reached a terminal state that cannot reopen in place.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsTerminal { get; init; }

    /// <summary>Automatic retry attempts performed under the active Retry Profile.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RetryCount { get; init; }

    /// <summary>Maximum total attempts permitted by the active Retry Profile.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxAttempts { get; init; }

    /// <summary>Retry Profile version governing this association recovery state.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetryProfileVersion { get; init; }

    /// <summary>Typed catalog failure reason code when failed or degraded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FailureReasonCode { get; init; }

    /// <summary>Seven-state recovery classification for failure or non-happy outcomes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RecoveryFailureClassificationState? FailureClassification { get; init; }

    /// <summary>User-safe operational indicator (ready, waiting, stale, blocked, terminal).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OperationalStatusIndicator? OperationalState { get; init; }

    /// <summary>Whether bounded retry or authorized recovery is currently eligible.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RetryEligible { get; init; }

    /// <summary>Metadata-only prior outcome retained from predecessor or duplicate handling.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OperationPriorOutcome? PriorOutcome { get; init; }

    /// <summary>Indicates that the immutable source was rescored against current candidates on resume after snapshot drift.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RescoredOnResume { get; init; }

    /// <summary>Rule governing which candidates are visible in this explanation (<c>authorized-candidates-only</c>, <c>current-project-only</c>, or <c>redacted-scope</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CandidateVisibilityRule { get; init; }

    /// <summary>Active auto-association high threshold (<c>T_high</c>) from the versioned policy snapshot used at scoring time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ActiveHighThreshold { get; init; }

    /// <summary>Deterministic signal classes required by policy for automatic association.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationSignalClass>? RequiredEvidenceClasses { get; init; }

    /// <summary>Whether scoring established absence of conflicting deterministic evidence.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EvidenceConflictFree { get; init; }

    /// <summary>Whether AI model inference participated in this association decision (<see langword="false"/> for deterministic associations).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExplanationAiInferenceUsed { get; init; }

    /// <summary>Whether a versioned correction-derived policy signal actually participated in scoring this association.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CorrectionInfluenceParticipated { get; init; }

    /// <summary>Whether AI context remains blocked for the affected Project(s) while correction propagation is in progress or delayed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AiContextBlocked { get; init; }

    /// <summary>Immutable original decision summary preserved without overwrite when superseded by human confirmation or correction.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssociationDecisionSummary? OriginalDecisionSummary { get; init; }

    /// <summary>Authorized, post-redaction rationale summary for human decisions or corrections; never persisted in metadata-only read models.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PermittedRationaleSummary { get; init; }
}
