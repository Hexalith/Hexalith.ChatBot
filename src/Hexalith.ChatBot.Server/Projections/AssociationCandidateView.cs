using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Projections;

public sealed record AssociationCandidateView(
    string TenantId,
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string? ProjectId,
    string? ProjectDisplayName,
    LifecycleState LifecycleState,
    AssociationScoringOutcome Outcome,
    AssociationThresholdBand ThresholdBand,
    double ConfidenceScore,
    IReadOnlyList<AssociationCandidate> Candidates,
    IReadOnlyList<AssociationExclusion> Exclusions,
    string ThresholdPolicyVersion,
    string SchemaVersion,
    string SourceProvenance,
    string DerivationKernelVersion,
    string RedactionState,
    string RetentionClass,
    long SourceVersion,
    string CorrelationId,
    DateTimeOffset DetectedAt,
    DateTimeOffset LastUpdatedAt,
    AssociationDecisionKind? DecisionKind = null,
    string? DecisionActorId = null,
    string? DecisionActorType = null,
    DateTimeOffset? DecidedAt = null,
    string? DecisionNote = null,
    string? DecisionNoteRedactionState = null,
    string? SurfaceOrigin = null,
    string? PolicySnapshotVersion = null,
    AssociationCorrectionKind? CorrectionKind = null,
    string? PriorProjectId = null,
    string? CorrectedProjectId = null,
    string? PredecessorAssociationId = null,
    string? SupersedesAssociationId = null,
    string? SupersededByAssociationId = null,
    string? CorrectionRationale = null,
    string? CorrectionRationaleRedactionState = null,
    string? CorrectionActorId = null,
    string? CorrectionActorType = null,
    DateTimeOffset? CorrectedAt = null,
    string? DownstreamImpactStatus = null,
    string? CorrectionId = null,
    string? WorkflowInstanceId = null,
    IReadOnlyList<string>? RequiredStoreKeys = null,
    IReadOnlyList<string>? CompletedStoreKeys = null,
    IReadOnlyList<string>? FailedStoreKeys = null,
    int? PropagationProgressNumerator = null,
    int? PropagationProgressDenominator = null,
    DateTimeOffset? PropagationStartedAtUtc = null,
    DateTimeOffset? PropagationCompletedAtUtc = null,
    DateTimeOffset? PropagationEstimatedCompletionAtUtc = null,
    string? PropagationStatus = null,
    bool IsCorrectedContextStale = false,
    string? ResponsibleOwnerRole = null,
    string? SafeNextAction = null,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    string? RoutingReason = null,
    IReadOnlyList<AssociationReasonCode>? ReasonCodes = null,
    string? OperationId = null,
    bool ScoringPending = false,
    string? DecisionEnvelopeId = null,
    string? DecisionEvidenceFingerprint = null,
    string? ReviewOwnerId = null,
    DateTimeOffset? RevisitAt = null,
    IReadOnlyList<string>? DecisionEnvelopeIds = null)
{
    public const string CurrentSchemaVersion = "chatbot.association-candidate-view.v1";
    public const string MailboxSourceProvenance = "m365-mailbox-intake";

    /// <summary>Revision of the latest linked disposition, independent of later corrections and notes.</summary>
    public long? DecisionEnvelopeRevision { get; init; }

    /// <summary>The committed slot, independent of later annotation and propagation revisions.</summary>
    public string? DecisionSlotId { get; init; }

    /// <summary>Revision that produced the current Project items. Annotations only advance SourceVersion.</summary>
    public long? ProjectSourceVersion { get; init; }

    /// <summary>Correction generation supplied by versioned propagation events.</summary>
    public long? PropagationGeneration { get; init; }

    /// <summary>Identifies the individual propagation transition before its store results are merged.</summary>
    public string? PropagationDeliveryDigest { get; init; }

    /// <summary>Frozen correction progress and internal receipt verification metadata.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CorrectionProgressProjection? CorrectionProgress { get; init; }

    /// <summary>Whether the effective tenant policy allowed correction evidence at commit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CorrectionEvidenceEnabled { get; init; }

    /// <summary>Separately versioned M1 correction-derived learned-signal evaluations, when evaluated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationLearnedSignalProvenance>? LearnedSignalEvaluations { get; init; }

    /// <summary>Reserved or materialized successor association workflow ULID for skip/reprocess lineage.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SuccessorAssociationId { get; init; }

    /// <summary>Typed failure reason code for terminal Failed associations.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FailureReasonCode { get; init; }

    /// <summary>Total attempt count recorded on a failed association.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AttemptCount { get; init; }

    /// <summary>Retry Profile version recorded on a failed association.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetryProfileVersion { get; init; }

    /// <summary>True when the latest resume rescored the immutable capture after candidate snapshot drift.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RescoredOnResume { get; init; }

    /// <summary>Active auto-association high threshold (<c>T_high</c>) from the versioned policy snapshot used at scoring time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ActiveHighThreshold { get; init; }

    /// <summary>Deterministic signal classes required by policy for automatic association.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AssociationSignalClass>? RequiredEvidenceClasses { get; init; }

    /// <summary>Immutable original decision summary preserved when a later confirmation or correction supersedes it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Contracts.Queries.AssociationDecisionSummary? OriginalDecisionSummary { get; init; }

    /// <summary>Checks immutable source metadata before carrying evidence between revisions.</summary>
    internal bool IsCompatibleSource(string tenantId, string associationId, string intakeId,
        string mailboxId, string conversationId, string? threadId, string retention, string redaction, string? capture)
        => TenantId == tenantId && AssociationId == associationId && IntakeId == intakeId &&
            SourceMailboxId == mailboxId && SourceConversationId == conversationId && SourceThreadId == threadId &&
            RetentionClass == retention && RedactionState == redaction &&
            (capture is null || Association.AssociationDecisionAudit.Digest(capture)) &&
            (DecisionEvidenceFingerprint is null || Association.AssociationDecisionAudit.Digest(DecisionEvidenceFingerprint) &&
                (capture is null || DecisionEvidenceFingerprint == capture));

    /// <summary>Only a committed attachment or its correction can feed Project read models.</summary>
    internal bool CanProject => !ScoringPending && !string.IsNullOrWhiteSpace(ProjectId) &&
        RedactionState == "metadata_only" && RetentionClass == "collaboration_input" &&
        (LifecycleState is LifecycleState.Corrected or LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            LifecycleState == LifecycleState.Associated &&
            (DecisionKind == AssociationDecisionKind.Associate || Outcome == AssociationScoringOutcome.AutoAssociated));

    public static string KeyFor(string tenantId, string associationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        return $"{tenantId}:association:{associationId}";
    }
}
