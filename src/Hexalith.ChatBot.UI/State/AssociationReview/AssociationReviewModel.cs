using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Identities;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationReviewModel(
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    string LifecycleState,
    string Outcome,
    string ThresholdBand,
    double ConfidenceScore,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<AssociationCandidateModel> Candidates,
    IReadOnlyList<AssociationEvidenceModel> Evidence,
    IReadOnlyList<string> DisabledActionReasonCodes,
    IReadOnlyList<string> NextActionReasonCodes,
    string ThresholdPolicyVersion,
    string KernelVersion,
    DateTimeOffset DetectedAt,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    string? CorrectedProjectId = null,
    string? PriorProjectId = null,
    string? PredecessorAssociationId = null,
    string? SupersedesAssociationId = null,
    string? CorrectionRationale = null,
    string? DownstreamImpactStatus = null,
    string? PropagationStatus = null,
    int? PropagationProgressNumerator = null,
    int? PropagationProgressDenominator = null,
    DateTimeOffset? PropagationEstimatedCompletionAtUtc = null,
    bool IsCorrectedContextStale = false,
    string? ResponsibleOwnerRole = null,
    string? SafeNextAction = null)
{
    /// <summary>Current source Project, independent of historical correction endpoints.</summary>
    public string? CurrentProjectId { get; init; }

    /// <summary>Operation bound to the committed correction, distinct from the original association.</summary>
    public string? CorrectionOperationId { get; init; }

    /// <summary>Authorized obligations and their history on the current correction.</summary>
    public Contracts.Queries.AssociationCorrectionProgress? CorrectionProgress { get; init; }

    /// <summary>Independent destination choices authorized for this correction revision.</summary>
    public IReadOnlyList<string> CorrectionTargetProjectIds { get; init; } = [];

    /// <summary>Only the authorized routing response can enable correction.</summary>
    public bool CanCorrect => AssociationReviewModelExtensions.CanCorrect(LifecycleState)
        && !IsPropagationBlocking && !ScoringPending && MailboxAssociationContext?.State == MailboxAssociationContextState.Current
        && !string.IsNullOrWhiteSpace(CurrentProjectId) && !string.IsNullOrWhiteSpace(DecisionEvidenceFingerprint)
        && CorrectionTargetProjectIds.Any(project => !string.IsNullOrWhiteSpace(project) && project != CurrentProjectId);

    /// <summary>Freshness from the typed, authorized mailbox association status read.</summary>
    public MailboxAssociationContextStatus? MailboxAssociationContext { get; init; }

    /// <summary>Indicates that context-dependent review controls must not be shown.</summary>
    public bool IsMailboxContextBlocked => MailboxAssociationContext is { State: not MailboxAssociationContextState.Current };

    public bool HasAuthorizedCandidates => Candidates.Count > 0;

    /// <summary>
    /// Gets a value indicating whether the association reached a terminal state, whether the outcome was a
    /// success or a failure. Action gating uses this; user-facing feedback must not, because a terminal
    /// success and a terminal failure are opposite messages. Use <see cref="IsTerminalSuccess"/> or
    /// <see cref="IsTerminalFailure"/> to choose feedback.
    /// </summary>
    public bool IsTerminal => IsTerminalSuccess || IsTerminalFailure;

    /// <summary>
    /// Gets a value indicating whether the association settled on a successful terminal outcome. These
    /// states are the goal of the review, not a policy failure.
    /// </summary>
    public bool IsTerminalSuccess => LifecycleState is "Associated" or "Corrected";

    /// <summary>
    /// Gets a value indicating whether the association settled on a terminal outcome that denied, failed, or
    /// skipped the association.
    /// </summary>
    public bool IsTerminalFailure => LifecycleState is "Rejected" or "Failed" or "Skipped";

    /// <summary>Deferred items can only return to review through an authorized resume.</summary>
    public bool IsDeferred => LifecycleState is "Deferred";

    /// <summary>Received points to the immutable capture before the first association event.</summary>
    public long ExpectedRevision => LifecycleState == "Received" ? 0 : SourceVersion;

    /// <summary>All reviewers and retries share the same identity for this association revision.</summary>
    public string DecisionSlotId => AssociationDecisionSlot.ForRound(AssociationId, ExpectedRevision);

    /// <summary>Server-provided canonical envelope available for a separate annotation.</summary>
    public string? DecisionEnvelopeId { get; init; }

    /// <summary>Server-provided decision slot of the latest recorded disposition (independent of later annotations).</summary>
    public string? LastDecisionSlotId { get; init; }

    /// <summary>Immutable source binding for decisions that select no Project.</summary>
    public string? DecisionEvidenceFingerprint { get; init; }

    /// <summary>Pending candidate generation has not yet produced a reviewable source.</summary>
    public bool ScoringPending { get; init; }

    /// <summary>Whether this reviewer may resume a deferred item now.</summary>
    public bool CanResume { get; init; }

    /// <summary>Distinct immutable successor correction identifier when a correction was committed.</summary>
    public string? SupersedingCorrectionId { get; init; }

    /// <summary>Optional link to the superseding correction when recorded.</summary>
    public string? SupersedingCorrectionLink { get; init; }

    /// <summary>Superseded-by association identifier when recorded.</summary>
    public string? SupersededByAssociationId { get; init; }

    /// <summary>Reserved or linked successor association identifier for terminal skip/reprocess workflows.</summary>
    public string? SuccessorAssociationId { get; init; }

    /// <summary>Whether authorized reprocessing is allowed from this terminal state.</summary>
    public bool CanReprocess { get; init; }

    /// <summary>Automatic retry attempts performed under the active Retry Profile.</summary>
    public int? RetryCount { get; init; }

    /// <summary>Maximum total attempts permitted by the active Retry Profile.</summary>
    public int? MaxAttempts { get; init; }

    /// <summary>Versioned Retry Profile governing this recovery record.</summary>
    public string? RetryProfileVersion { get; init; }

    /// <summary>Typed catalog failure reason code when failed.</summary>
    public string? FailureReasonCode { get; init; }

    /// <summary>Seven-state recovery failure classification wire token.</summary>
    public string? FailureClassification { get; init; }

    /// <summary>User-safe stale/waiting/blocked/ready/terminal operational state token.</summary>
    public string? OperationalState { get; init; }

    /// <summary>Whether bounded in-place retry is currently eligible.</summary>
    public bool? RetryEligible { get; init; }

    /// <summary>True when the immutable capture was rescored against current candidates on resume (Story 2.8 F5).</summary>
    public bool RescoredOnResume { get; init; }

    /// <summary>Server-declared terminality when supplied by the authorized routing response.</summary>
    public bool? ServerIsTerminal { get; init; }

    /// <summary>Prior authoritative outcome metadata when linked.</summary>
    public PriorCommandOutcome? PriorOutcome { get; init; }

    /// <summary>Whether any Story 2.13 recovery/lineage status details are present to display safely.</summary>
    public bool HasRecoveryStatus => IsTerminalFailure || RescoredOnResume ||
        OperationalState is "stale" or "waiting" or "blocked" ||
        FailureClassification is "retryable" or "quarantined" ||
        !string.IsNullOrWhiteSpace(SuccessorAssociationId) ||
        !string.IsNullOrWhiteSpace(PredecessorAssociationId) ||
        !string.IsNullOrWhiteSpace(SupersedesAssociationId) ||
        !string.IsNullOrWhiteSpace(FailureReasonCode) ||
        !string.IsNullOrWhiteSpace(RetryProfileVersion) ||
        PriorOutcome is not null;

    /// <summary>Metadata-only M1 correction-derived learned-signal evaluations.</summary>
    public IReadOnlyList<AssociationLearnedSignalModel> LearnedSignalEvaluations { get; init; } = [];

    /// <summary>A current reread of the same round after stale confirmation or deferral permits only rejection.</summary>
    internal bool RejectOnly { get; init; }

    /// <summary>Whether the Resume control should be rendered on the surface (enabled or disabled-with-reason).</summary>
    public bool ShowsResumeAction => !IsMailboxContextBlocked && !ScoringPending && IsDeferred;

    /// <summary>Restricts the actions both at render time and before submission.</summary>
    public bool AllowsDecision(string code) => !IsMailboxContextBlocked && !ScoringPending &&
        (!RejectOnly || code == "reject-all") && code switch
    {
        "choose-candidate" or "reject-all" or "defer" => LifecycleState == "NeedsReview",
        "resume" => IsDeferred && CanResume,
        "skip" => LifecycleState == "Received",
        "reprocess" => IsTerminalFailure && CanReprocess && ChatBotIdentity.IsValidUlid(DecisionEnvelopeId) &&
            !string.IsNullOrWhiteSpace(DecisionEvidenceFingerprint),
        "annotate" => ChatBotIdentity.IsValidUlid(DecisionEnvelopeId),
        _ => false,
    };

    public bool IsPropagationBlocking => LifecycleState is "Correcting" or "CorrectionDelayed" or "Correction-delayed" || IsCorrectedContextStale;

    public bool IsStaleOrDegraded
        => ReasonCodes.Any(static code => code.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
            || code.Contains("stale", StringComparison.OrdinalIgnoreCase)
            || code.Contains("scorer", StringComparison.OrdinalIgnoreCase))
            || Evidence.Any(static item => item.FreshnessState is "stale" or "expired")
            || Candidates.Any(static candidate => candidate.Evidence.Any(static item => item.FreshnessState is "stale" or "expired"));
}
