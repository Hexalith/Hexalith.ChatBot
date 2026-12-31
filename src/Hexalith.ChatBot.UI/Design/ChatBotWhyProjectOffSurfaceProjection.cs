using System.Globalization;

using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.ChatBot.UI.State.ProjectConversation;

namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Single canonical redacted, existence-neutral projection for the "Why this project" explanation panel.
/// Visible markup, ARIA names/descriptions, evidence chips, and all five off-surface affordances
/// (<see cref="ChatBotOffSurfaceAffordanceKind"/>) derive from this projection so hidden candidates,
/// participant fields, source fragments, and audit facts cannot leak across surfaces.
/// </summary>
public sealed record ChatBotWhyProjectOffSurfaceProjection(
    string AssociationId,
    string AccessiblePanelName,
    string VisibleSummaryText,
    string SafeDecisionActorId,
    string SafeCorrectionActorId,
    string? SafePermittedRationale,
    string CandidateVisibilityRuleToken,
    IReadOnlyList<AssociationLearnedSignalModel> ParticipatingLearnedSignals,
    ChatBotOffSurfaceRedactionState RedactionState)
{
    /// <summary>Builds the canonical projection for a loaded explanation panel.</summary>
    public static ChatBotWhyProjectOffSurfaceProjection Create(
        ProjectAssociationWhyPanelModel panel,
        ChatBotUiTextLocalizer uiText,
        ChatBotCultureFormatter formatter)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(uiText);
        ArgumentNullException.ThrowIfNull(formatter);

        string safeActorId = SanitizeSafeToken(panel.DecisionActorId);
        string safeCorrectionActorId = SanitizeSafeToken(panel.CorrectionActorId);
        string? safeRationale = SanitizeSafeProse(panel.PermittedRationaleSummary);
        string visibilityRule = ResolveCandidateVisibilityRuleToken(panel.CandidateVisibilityRule);

        AssociationLearnedSignalModel[] participating = panel.CorrectionInfluenceParticipated == false
            ? []
            : panel.LearnedSignalEvaluations
                .Where(IsParticipatingLearnedSignal)
                .ToArray();

        bool hasRedactedEvidence = panel.Evidence.Any(static item => ResolveEvidenceState(item) is not ChatBotEvidenceState.Available);
        ChatBotOffSurfaceRedactionState redactionState = panel.IsMailboxContextBlocked
            ? ChatBotOffSurfaceRedactionState.Redacted
            : string.Equals(panel.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase)
                ? ChatBotOffSurfaceRedactionState.Unauthorized
                : hasRedactedEvidence || string.Equals(panel.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase)
                    ? ChatBotOffSurfaceRedactionState.Redacted
                    : ChatBotOffSurfaceRedactionState.Available;

        string accessibleName = uiText.Get(ChatBotUiTextKey.WhyProjectPanelAccessible, SanitizeSafeToken(panel.AssociationId));
        string confidenceText = formatter.FormatConfidence(panel.ConfidenceScore);
        string bandText = uiText.ConfidenceBandLabel(panel.ThresholdBand);
        string dispositionText = ResolveDispositionSummary(panel, uiText);

        string visibleSummary = panel.IsMailboxContextBlocked
            ? $"{uiText[ChatBotUiTextKey.WhyProjectUnavailable]} {uiText[ChatBotUiTextKey.WhyProjectEvidenceRedactedExplanation]}"
            : redactionState is ChatBotOffSurfaceRedactionState.Redacted or ChatBotOffSurfaceRedactionState.Unauthorized
                ? $"{accessibleName}. {dispositionText}. {uiText[ChatBotUiTextKey.ConfidenceLabel]}: {confidenceText} ({bandText}). {uiText[ChatBotUiTextKey.WhyProjectEvidenceRedactedExplanation]}"
                : $"{accessibleName}. {dispositionText}. {uiText[ChatBotUiTextKey.ConfidenceLabel]}: {confidenceText} ({bandText}).";

        return new ChatBotWhyProjectOffSurfaceProjection(
            SanitizeSafeToken(panel.AssociationId),
            accessibleName,
            visibleSummary,
            safeActorId,
            safeCorrectionActorId,
            safeRationale,
            visibilityRule,
            participating,
            redactionState);
    }

    /// <summary>Creates an off-surface affordance contract for the panel summary using the exact visible redaction posture.</summary>
    public ChatBotOffSurfaceAffordanceContract BuildPanelContract(
        ChatBotOffSurfaceAffordanceKind kind,
        ChatBotUiTextLocalizer uiText,
        IReadOnlyList<string>? restrictedMarkers = null)
    {
        ArgumentNullException.ThrowIfNull(uiText);
        string disabledReason = RedactionState == ChatBotOffSurfaceRedactionState.Available
            ? uiText[ChatBotUiTextKey.WhyProjectPanelTitle]
            : uiText[ChatBotUiTextKey.WhyProjectEvidenceRedactedExplanation];
        string escalationGuidance = uiText[ChatBotUiTextKey.ProjectWorkspaceUnauthorizedSafeMessage];
        string redactionNotice = RedactionState == ChatBotOffSurfaceRedactionState.Available
            ? string.Empty
            : uiText[ChatBotUiTextKey.WhyProjectEvidenceRedactedExplanation];
        return new(
            kind,
            VisibleSummaryText,
            VisibleSummaryText,
            RedactionState,
            AccessiblePanelName,
            VisibleSummaryText,
            disabledReason,
            escalationGuidance,
            redactionNotice,
            restrictedMarkers ?? []);
    }

    /// <summary>Creates an off-surface affordance contract for an individual evidence reference.</summary>
    public ChatBotOffSurfaceAffordanceContract BuildEvidenceContract(
        ProjectAssociationWhyEvidenceModel evidence,
        ChatBotUiTextLocalizer uiText,
        ChatBotCultureFormatter formatter,
        ChatBotOffSurfaceAffordanceKind kind,
        IReadOnlyList<string>? restrictedMarkers = null)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(uiText);
        ArgumentNullException.ThrowIfNull(formatter);

        ChatBotEvidenceState evidenceState = ResolveEvidenceState(evidence);
        string freshness = NormalizeFreshness(evidence.FreshnessState);
        string freshnessLabel = uiText.EvidenceFreshnessLabel(freshness);
        string timestampSuffix = evidence.ObservedAtUtc is { } observed
            ? $" ({formatter.FormatDateTime(observed)})"
            : string.Empty;
        string escalationGuidance = uiText[ChatBotUiTextKey.ProjectWorkspaceUnauthorizedSafeMessage];

        if (evidenceState is not ChatBotEvidenceState.Available)
        {
            string redactedExplanation = uiText[ChatBotUiTextKey.WhyProjectEvidenceRedactedExplanation];
            string redactedText = $"{uiText.EvidenceStateLabel(evidenceState)} — {redactedExplanation} ({freshnessLabel}{timestampSuffix})";
            return new(
                kind,
                redactedText,
                redactedText,
                evidenceState == ChatBotEvidenceState.Unauthorized
                    ? ChatBotOffSurfaceRedactionState.Unauthorized
                    : ChatBotOffSurfaceRedactionState.Redacted,
                redactedText,
                redactedText,
                redactedExplanation,
                escalationGuidance,
                redactedExplanation,
                restrictedMarkers ?? []);
        }

        string safeDisplay = SanitizeSafeToken(evidence.DisplayToken);
        string safeRef = SanitizeSafeToken(evidence.Reference);
        string signalLabel = string.IsNullOrWhiteSpace(evidence.SignalClass)
            ? SanitizeSafeToken(evidence.Kind)
            : uiText.AssociationSignalClassLabel(evidence.SignalClass);
        string visible = $"{signalLabel}: {(safeDisplay.Length > 0 ? safeDisplay : safeRef)} ({freshnessLabel}{timestampSuffix})";
        return new(
            kind,
            visible,
            visible,
            ChatBotOffSurfaceRedactionState.Available,
            visible,
            visible,
            uiText[ChatBotUiTextKey.WhyProjectPanelTitle],
            escalationGuidance,
            string.Empty,
            restrictedMarkers ?? []);
    }

    /// <summary>Resolves the evidence visibility state case-insensitively and fail-closed.</summary>
    public static ChatBotEvidenceState ResolveEvidenceState(ProjectAssociationWhyEvidenceModel evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return evidence.VisibilityState switch
        {
            _ when string.Equals(evidence.VisibilityState, "unauthorized", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Unauthorized,
            _ when string.Equals(evidence.VisibilityState, "redacted", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Redacted,
            _ when string.Equals(evidence.VisibilityState, "unavailable", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Unavailable,
            _ when string.Equals(evidence.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Unauthorized,
            _ when string.Equals(evidence.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Redacted,
            _ when string.Equals(evidence.RedactionState, "unavailable", StringComparison.OrdinalIgnoreCase) => ChatBotEvidenceState.Unavailable,
            _ => ChatBotEvidenceState.Available,
        };
    }

    /// <summary>Normalizes wire freshness strictly to <c>fresh</c>, <c>stale</c>, or <c>expired</c>.</summary>
    public static string NormalizeFreshness(string? freshnessState)
        => freshnessState switch
        {
            _ when string.Equals(freshnessState, "fresh", StringComparison.OrdinalIgnoreCase) => "fresh",
            _ when string.Equals(freshnessState, "expired", StringComparison.OrdinalIgnoreCase) => "expired",
            _ => "stale",
        };

    /// <summary>Returns <see langword="true"/> only when a versioned correction-derived policy signal actually participated.</summary>
    public static bool IsParticipatingLearnedSignal(AssociationLearnedSignalModel signal)
        => signal is not null &&
            signal.AppliedContribution > 0.0 &&
            string.Equals(signal.ReasonCode, "correction-learned-signal-applied", StringComparison.Ordinal) &&
            !string.Equals(signal.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns safe display text for an evidence row, suppressing restricted values.</summary>
    public static string SafeEvidenceDisplayToken(ProjectAssociationWhyEvidenceModel evidence, ChatBotUiTextLocalizer uiText)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(uiText);
        return ResolveEvidenceState(evidence) is ChatBotEvidenceState.Available
            ? FallbackToken(SanitizeSafeToken(evidence.DisplayToken), uiText[ChatBotUiTextKey.DecisionUnavailableValue])
            : uiText[ChatBotUiTextKey.EvidenceStateRedacted];
    }

    /// <summary>Returns safe reference text for an evidence row, suppressing restricted values.</summary>
    public static string SafeEvidenceReference(ProjectAssociationWhyEvidenceModel evidence, ChatBotUiTextLocalizer uiText)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(uiText);
        return ResolveEvidenceState(evidence) is ChatBotEvidenceState.Available
            ? SanitizeSafeToken(evidence.Reference)
            : uiText[ChatBotUiTextKey.EvidenceStateRedacted];
    }

    /// <summary>Returns safe fingerprint text for an evidence row, suppressing restricted values.</summary>
    public static string SafeEvidenceFingerprint(ProjectAssociationWhyEvidenceModel evidence)
        => ResolveEvidenceState(evidence) is ChatBotEvidenceState.Available
            ? SanitizeSafeToken(evidence.Fingerprint)
            : string.Empty;

    /// <summary>Strips unsafe email addresses or control characters from metadata identifiers.</summary>
    public static string SanitizeSafeToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string trimmed = value.Trim();
        if (trimmed.Contains('@', StringComparison.Ordinal) || trimmed.Any(char.IsControl))
        {
            return string.Empty;
        }

        return trimmed.Length <= 256 ? trimmed : trimmed[..256];
    }

    /// <summary>Strips unsafe email addresses or disallowed control characters from permitted rationale text.</summary>
    public static string? SanitizeSafeProse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Contains('@', StringComparison.Ordinal) ||
            trimmed.Any(static ch => char.IsControl(ch) && ch != '\n'))
        {
            return null;
        }

        return trimmed.Length <= 1024 ? trimmed : trimmed[..1024];
    }

    private static string ResolveCandidateVisibilityRuleToken(string? rule)
        => rule switch
        {
            "current-project-only" or "CurrentProjectOnly" => "current-project-only",
            "redacted-scope" or "RedactedScope" => "redacted-scope",
            _ => "authorized-candidates-only",
        };

    private static string ResolveDispositionSummary(ProjectAssociationWhyPanelModel panel, ChatBotUiTextLocalizer uiText)
    {
        string lifecycle = uiText.AssociationLifecycleStateLabel(panel.LifecycleState);
        return string.IsNullOrWhiteSpace(panel.Outcome)
            ? lifecycle
            : $"{lifecycle} ({panel.Outcome})";
    }

    private static string FallbackToken(string token, string fallback)
        => string.IsNullOrWhiteSpace(token) ? fallback : token;
}
