namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>
/// Decides which association actions an operator may take and which reason is shown when they may not.
/// </summary>
public static class AssociationReviewActionPolicy
{
    /// <summary>
    /// Server-supplied disabled reasons in the order they should be reported when several apply. Decision
    /// actions and the correction submit share one list: a reason that blocks the association blocks both,
    /// and two divergent lists previously left <c>policy-blocked</c>, <c>target-unauthorized</c>,
    /// <c>audit-unavailable</c>, <c>already-corrected</c> and <c>projection-invalidation-unavailable</c>
    /// unable to disable any decision action.
    /// </summary>
    public static readonly string[] DisabledReasonPriority =
    [
        "not-authorized",
        "target-unauthorized",
        "policy-blocked",
        "already-decided",
        "already-corrected",
        "evidence-expired",
        "stale-evidence",
        "corrected-context-stale",
        "correction-delayed",
        "projection-pending",
        "projection-invalidation-unavailable",
        "audit-unavailable",
    ];

    /// <summary>Checks the lifecycle, availability and selection shown for a specific action.</summary>
    public static string DisabledReason(
        AssociationReviewModel review, string code, bool isSubmitting, AssociationCandidateModel? selected)
    {
        ArgumentNullException.ThrowIfNull(review);
        bool deferredIneligibleResume = code == "resume" && review.ShowsResumeAction && !review.CanResume;
        if (!deferredIneligibleResume && !review.AllowsDecision(code))
        {
            return "terminal-state";
        }

        if (deferredIneligibleResume)
        {
            string priorityBlock = ResolveDecisionDisabledReasonCode(
                review.IsTerminal, isSubmitting, requiresCandidate: false, hasSelectedCandidate: false,
                review.DisabledActionReasonCodes);
            if (priorityBlock.Length > 0)
            {
                return priorityBlock;
            }
        }

        if (code == "choose-candidate" && selected is not null)
        {
            if (selected.Evidence.Any(static item => string.Equals(item.FreshnessState, "expired", StringComparison.OrdinalIgnoreCase)))
            {
                return "evidence-expired";
            }

            if (!selected.RequiredEvidenceComplete || selected.Evidence.Count == 0 ||
                selected.Evidence.Any(static item => item.State != Design.ChatBotEvidenceState.Available || string.IsNullOrWhiteSpace(item.Fingerprint)))
            {
                return "stale-evidence";
            }
        }

        if (code is "reject-all" or "defer" or "skip" or "resume" &&
            string.IsNullOrWhiteSpace(review.DecisionEvidenceFingerprint))
        {
            if (code != "skip" &&
                review.Evidence.Any(static item => string.Equals(item.FreshnessState, "expired", StringComparison.OrdinalIgnoreCase)) &&
                !review.Evidence.Any(static item => item.State == Design.ChatBotEvidenceState.Available && !string.IsNullOrWhiteSpace(item.Fingerprint)))
            {
                return "evidence-expired";
            }

            if (code == "skip" || !review.Evidence.Any(static item =>
                item.State == Design.ChatBotEvidenceState.Available && !string.IsNullOrWhiteSpace(item.Fingerprint)))
            {
                return "stale-evidence";
            }
        }

        if (deferredIneligibleResume)
        {
            return "awaiting-other-actor";
        }

        // Terminal decisions remain immutable. Only a separate linked annotation may be submitted.
        bool annotation = code == "annotate";
        return ResolveDecisionDisabledReasonCode(
            review.IsTerminal && !annotation, isSubmitting, code == "choose-candidate", selected is not null,
            annotation
                ? review.DisabledActionReasonCodes.Where(static reason => reason is not ("terminal-state" or "already-decided")).ToArray()
                : review.DisabledActionReasonCodes);
    }

    /// <summary>Resolves the reason a decision action is disabled, or an empty string when it is enabled.</summary>
    public static string ResolveDecisionDisabledReasonCode(
        bool isTerminal,
        bool isSubmitting,
        bool requiresCandidate,
        bool hasSelectedCandidate,
        IReadOnlyList<string> disabledReasons)
    {
        ArgumentNullException.ThrowIfNull(disabledReasons);

        if (isTerminal || disabledReasons.Contains("terminal-state", StringComparer.Ordinal))
        {
            return "terminal-state";
        }

        // A governed command is already in flight. Without this the same durable decision is submitted once
        // per click.
        if (isSubmitting)
        {
            return "submit-in-flight";
        }

        if (requiresCandidate && !hasSelectedCandidate)
        {
            return "candidate-required";
        }

        return FirstApplicable(disabledReasons);
    }

    /// <summary>Resolves the reason the correction submit is disabled, or an empty string when it is enabled.</summary>
    public static string ResolveCorrectionDisabledReasonCode(
        bool canCorrect,
        bool isSubmitting,
        bool hasSelectedCandidate,
        IReadOnlyList<string> disabledReasons)
    {
        ArgumentNullException.ThrowIfNull(disabledReasons);

        if (!canCorrect)
        {
            return "correction-invalid-lifecycle";
        }

        if (isSubmitting)
        {
            return "submit-in-flight";
        }

        if (!hasSelectedCandidate)
        {
            return "correction-target-required";
        }

        return FirstApplicable(disabledReasons);
    }

    /// <summary>
    /// Resolves the reason the correction submit is disabled, gating on an authoritative correction source and a
    /// distinct selected destination after server-supplied block reasons.
    /// </summary>
    public static string ResolveCorrectionDisabledReasonCode(
        bool canCorrect,
        bool isSubmitting,
        bool hasSelectedCandidate,
        IReadOnlyList<string> disabledReasons,
        string? authoritativeSourceProjectId,
        string? selectedTargetProjectId)
    {
        string baseReason = ResolveCorrectionDisabledReasonCode(canCorrect, isSubmitting, hasSelectedCandidate, disabledReasons);
        if (baseReason.Length > 0)
        {
            return baseReason;
        }

        if (string.IsNullOrWhiteSpace(selectedTargetProjectId))
        {
            return "correction-target-required";
        }

        if (string.IsNullOrWhiteSpace(authoritativeSourceProjectId))
        {
            return "correction-source-required";
        }

        return string.Equals(authoritativeSourceProjectId, selectedTargetProjectId, StringComparison.Ordinal)
            ? "correction-target-unchanged"
            : string.Empty;
    }

    /// <summary>
    /// Resolves the correction panel's status. Ordinal-insensitive on the server status tokens so a
    /// differently-cased value cannot fall through to <see cref="AssociationCorrectionStatus.Success"/>.
    /// </summary>
    public static AssociationCorrectionStatus ResolveCorrectionStatus(
        IReadOnlyList<string> disabledReasons,
        string? propagationStatus,
        string? downstreamImpactStatus,
        string? correctedProjectId,
        bool isCorrectedContextStale)
    {
        ArgumentNullException.ThrowIfNull(disabledReasons);

        if (disabledReasons.Contains("target-unauthorized", StringComparer.Ordinal)
            || disabledReasons.Contains("policy-blocked", StringComparer.Ordinal))
        {
            return AssociationCorrectionStatus.Blocked;
        }

        if (Matches(propagationStatus, "delayed")
            || disabledReasons.Contains("correction-delayed", StringComparer.Ordinal))
        {
            return AssociationCorrectionStatus.Delayed;
        }

        if (Matches(downstreamImpactStatus, nameof(AssociationCorrectionStatus.Pending))
            || Matches(downstreamImpactStatus, "correcting")
            || isCorrectedContextStale)
        {
            return AssociationCorrectionStatus.Pending;
        }

        if (Matches(downstreamImpactStatus, "preview-only"))
        {
            return AssociationCorrectionStatus.Partial;
        }

        if (string.IsNullOrWhiteSpace(correctedProjectId))
        {
            return AssociationCorrectionStatus.ProjectionPending;
        }

        // An unrecognized downstream status must not be reported as a completed correction.
        return string.IsNullOrWhiteSpace(downstreamImpactStatus) || Matches(downstreamImpactStatus, "complete")
            ? AssociationCorrectionStatus.Success
            : AssociationCorrectionStatus.Pending;
    }

    private static string FirstApplicable(IReadOnlyList<string> disabledReasons)
        => Array.Find(DisabledReasonPriority, reason => disabledReasons.Contains(reason, StringComparer.Ordinal))
            ?? string.Empty;

    private static bool Matches(string? value, string token)
        => string.Equals(value, token, StringComparison.OrdinalIgnoreCase);
}
