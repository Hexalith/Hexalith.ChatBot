using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.UI.State.AssociationReview;

namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record ProjectAssociationWhyPanelModel(
    string ProjectId,
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string LifecycleState,
    string Outcome,
    string ThresholdBand,
    double ConfidenceScore,
    string ThresholdPolicyVersion,
    string KernelVersion,
    DateTimeOffset DecisionTimestamp,
    string? DecisionActorId,
    string? DecisionActorType,
    string SourceProvenance,
    string RedactionState,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<ProjectAssociationWhyEvidenceModel> Evidence,
    string? PriorProjectId,
    string? CorrectedProjectId,
    string? PredecessorAssociationId,
    string? SupersedesAssociationId,
    string? SupersededByAssociationId,
    string? SupersedingCorrectionId,
    string? SupersedingCorrectionLink,
    bool CorrectionPanelAvailable,
    string? PropagationStatus,
    string? DownstreamImpactStatus,
    bool IsCorrectedContextStale,
    string SafeNextAction)
{
    /// <summary>Freshness from the typed, authorized mailbox association status read.</summary>
    public MailboxAssociationContextStatus? MailboxAssociationContext { get; init; }

    /// <summary>Metadata-only M1 correction-derived learned-signal evaluations.</summary>
    public IReadOnlyList<AssociationLearnedSignalModel> LearnedSignalEvaluations { get; init; } = [];

    /// <summary>Decision kind token (e.g., associate, reject, defer) when recorded.</summary>
    public string? DecisionKind { get; init; }

    /// <summary>Bounded routing reason token when recorded.</summary>
    public string? RoutingReason { get; init; }

    /// <summary>Candidate-visibility rule governing this explanation.</summary>
    public string? CandidateVisibilityRule { get; init; }

    /// <summary>Active auto-association high threshold (<c>T_high</c>) used by the scorer.</summary>
    public double? ActiveHighThreshold { get; init; }

    /// <summary>Deterministic signal classes required by policy for automatic association.</summary>
    public IReadOnlyList<string> RequiredEvidenceClasses { get; init; } = [];

    /// <summary>Whether scoring established absence of conflicting deterministic evidence.</summary>
    public bool? EvidenceConflictFree { get; init; }

    /// <summary>Whether AI model inference participated in this association decision.</summary>
    public bool? ExplanationAiInferenceUsed { get; init; }

    /// <summary>Whether a versioned correction-derived policy signal actually participated in scoring.</summary>
    public bool? CorrectionInfluenceParticipated { get; init; }

    /// <summary>Whether AI context remains blocked while correction propagation is in progress or delayed.</summary>
    public bool? AiContextBlocked { get; init; }

    /// <summary>Immutable original decision summary preserved when superseded by a later confirmation or correction.</summary>
    public ProjectAssociationOriginalDecisionModel? OriginalDecisionSummary { get; init; }

    /// <summary>Authorized, post-redaction rationale summary for human confirmation or correction.</summary>
    public string? PermittedRationaleSummary { get; init; }

    /// <summary>Redaction posture of the human decision note.</summary>
    public string? DecisionNoteRedactionState { get; init; }

    /// <summary>Redaction posture of the correction rationale.</summary>
    public string? CorrectionRationaleRedactionState { get; init; }

    /// <summary>Immutable decision envelope identifier, when recorded.</summary>
    public string? DecisionEnvelopeId { get; init; }

    /// <summary>Immutable successor association identifier, when present.</summary>
    public string? SuccessorAssociationId { get; init; }

    /// <summary>Correction kind token when corrected.</summary>
    public string? CorrectionKind { get; init; }

    /// <summary>Authorized correction actor identifier.</summary>
    public string? CorrectionActorId { get; init; }

    /// <summary>Authorized correction actor type.</summary>
    public string? CorrectionActorType { get; init; }

    /// <summary>UTC timestamp when the correction was recorded.</summary>
    public DateTimeOffset? CorrectedAt { get; init; }

    /// <summary>Frozen required store keys for correction propagation.</summary>
    public IReadOnlyList<string> RequiredStoreKeys { get; init; } = [];

    /// <summary>Acknowledged completed store keys for correction propagation.</summary>
    public IReadOnlyList<string> CompletedStoreKeys { get; init; } = [];

    /// <summary>Failed store keys for correction propagation.</summary>
    public IReadOnlyList<string> FailedStoreKeys { get; init; } = [];

    /// <summary>Acknowledged propagation item count.</summary>
    public int? PropagationProgressNumerator { get; init; }

    /// <summary>Total required propagation item count.</summary>
    public int? PropagationProgressDenominator { get; init; }

    /// <summary>Disabled action reason codes (including <c>evidence-expired</c> when any evidence reference expired).</summary>
    public IReadOnlyList<string> DisabledActionReasonCodes { get; init; } = [];

    /// <summary>Frozen owner-context correction propagation manifest and attempts, when authorized.</summary>
    public Hexalith.ChatBot.Contracts.Queries.AssociationCorrectionProgress? CorrectionProgress { get; init; }

    /// <summary>Earlier completed correction generations, when separately authorized.</summary>
    public IReadOnlyList<Hexalith.ChatBot.Contracts.Queries.AssociationCorrectionHistoryEntry> CorrectionHistory { get; init; } = [];

    /// <summary>Indicates that context-dependent evidence must not be shown.</summary>
    public bool IsMailboxContextBlocked => MailboxAssociationContext is { State: not MailboxAssociationContextState.Current };

    /// <summary>Indicates whether any permitted evidence reference is expired or <c>evidence-expired</c> is active.</summary>
    public bool HasExpiredEvidence
        => Evidence.Any(static item => string.Equals(item.FreshnessState, "expired", StringComparison.OrdinalIgnoreCase)) ||
            DisabledActionReasonCodes.Any(static code => string.Equals(code, "evidence-expired", StringComparison.OrdinalIgnoreCase));

    /// <summary>Indicates whether correction propagation is actively blocking AI context.</summary>
    public bool IsAiContextBlocked
        => AiContextBlocked == true ||
            IsCorrectedContextStale ||
            string.Equals(LifecycleState, "Correcting", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(LifecycleState, "CorrectionDelayed", StringComparison.OrdinalIgnoreCase);

    public bool IsEmpty => Evidence.Count == 0;
}
