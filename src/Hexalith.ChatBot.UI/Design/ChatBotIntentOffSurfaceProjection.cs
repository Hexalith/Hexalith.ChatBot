using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.ProjectConversation;

namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Single canonical redacted projection for conversation message intent classification and read-only evidence review.
/// Shared identically by visible badge/panel markup, ARIA accessible names/descriptions, and all five off-surface
/// affordances so restricted source content cannot leak across markup, logs, or exports.
/// </summary>
/// <param name="ItemId">Conversation item identifier.</param>
/// <param name="Posture">Visual and semantic posture (<c>informational</c>, <c>actionable</c>, <c>indeterminate</c>, <c>failure</c>, or <c>redacted</c>).</param>
/// <param name="EvaluationState">Canonical evaluation state wire token.</param>
/// <param name="IntentCategory">Closed four-label category token when determinate, else <see langword="null"/>.</param>
/// <param name="DetectorVersion">Independent detector or kernel version token.</param>
/// <param name="IsSourcePermitted">Whether full source text and validated excerpts may be rendered.</param>
/// <param name="RedactionState">Canonical off-surface redaction state.</param>
/// <param name="PermittedSourceText">Full permitted source text when authorized, else <see langword="null"/>.</param>
/// <param name="HighlightedSegments">Validated plain-text highlight segments when source is permitted.</param>
/// <param name="ValidatedOffsets">Validated evidence offsets permitted for display.</param>
/// <param name="VisibleSummaryText">Canonical visible summary text shared with off-surface affordances.</param>
/// <param name="AccessibleName">Accessible name for the classification or evidence review surface.</param>
/// <param name="AccessibleDescription">Accessible description matching visible redaction.</param>
/// <param name="SafeGuidanceText">Localized read-only safe guidance for later governed disposition.</param>
/// <param name="NonAuthorityNotice">Explicit disclaimer clarifying intent detection never grants approval, risk clearance, or execution.</param>
public sealed record ChatBotIntentOffSurfaceProjection(
    string ItemId,
    string Posture,
    string EvaluationState,
    string? IntentCategory,
    string DetectorVersion,
    bool IsSourcePermitted,
    ChatBotOffSurfaceRedactionState RedactionState,
    string? PermittedSourceText,
    IReadOnlyList<ChatBotIntentSourceSegment> HighlightedSegments,
    IReadOnlyList<ProjectConversationIntentEvidenceModel> ValidatedOffsets,
    string VisibleSummaryText,
    string AccessibleName,
    string AccessibleDescription,
    string SafeGuidanceText,
    string NonAuthorityNotice)
{
    private static readonly string[] RedactedPlaceholderMarkers =
    [
        "[REDACTED]",
        "<redacted>",
        "***REDACTED***",
        "[SUPPRESSED]",
        "[UNAUTHORIZED]",
        "[AUDIT-ONLY]",
    ];

    /// <summary>Creates the canonical visible and off-surface projection for a classified conversation item.</summary>
    /// <param name="item">Conversation item containing source and classification models.</param>
    /// <param name="uiText">Phrase-level UI localizer.</param>
    /// <param name="formatter">Locale-aware culture formatter.</param>
    /// <returns>A redaction-safe intent projection.</returns>
    public static ChatBotIntentOffSurfaceProjection Create(
        ProjectConversationItemModel item,
        ChatBotUiTextLocalizer uiText,
        ChatBotCultureFormatter formatter)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(uiText);
        ArgumentNullException.ThrowIfNull(formatter);

        ProjectConversationItemClassificationModel? classification = item.Classification;
        ProjectConversationDetectedIntentModel? detectedIntent = item.DetectedIntent;

        string emailContentState = ChatBotEmailOffSurfaceProjection.ResolveContentState(item);
        bool sourceRestricted = emailContentState is "unauthorized" or "redacted" or "audit-only" ||
            string.Equals(classification?.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(classification?.EvaluationState, "redacted", StringComparison.OrdinalIgnoreCase);

        string evaluationState = ResolveEvaluationState(classification, sourceRestricted);
        string? intentCategory = ResolveIntentCategory(classification, detectedIntent, evaluationState);
        string posture = ResolvePosture(classification, evaluationState, intentCategory);
        string detectorVersion = !string.IsNullOrWhiteSpace(classification?.DetectorVersion)
            ? classification!.DetectorVersion!
            : !string.IsNullOrWhiteSpace(classification?.KernelVersion)
                ? classification!.KernelVersion
                : "unavailable";

        bool isFailureState = evaluationState is "source-version-mismatch"
            or "malformed-offsets"
            or "detector-failure"
            or "detector-unavailable"
            or "provider-unavailable";
        bool isSourceAvailable = !sourceRestricted &&
            string.Equals(emailContentState, "available", StringComparison.Ordinal);
        string? rawSource = isSourceAvailable
            ? (!string.IsNullOrWhiteSpace(item.EmailBodyContext) ? item.EmailBodyContext : item.EmailSubjectContext)
            : null;
        bool sourcePermitted = isSourceAvailable && !string.IsNullOrWhiteSpace(rawSource);

        ProjectConversationIntentEvidenceModel[] validatedOffsets = !sourceRestricted && !isFailureState && classification is not null
            ? ValidateOffsetsForDisplay(rawSource, classification.EvidenceOffsets, sourcePermitted)
            : [];
        IReadOnlyList<ChatBotIntentSourceSegment> segments = sourcePermitted
            ? BuildHighlightedSourceSegments(rawSource!, validatedOffsets)
            : [];

        ChatBotOffSurfaceRedactionState offSurfaceState = sourceRestricted
            ? (string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(item.SourceContentState, "unauthorized", StringComparison.OrdinalIgnoreCase)
                ? ChatBotOffSurfaceRedactionState.Unauthorized
                : ChatBotOffSurfaceRedactionState.Redacted)
            : isFailureState || !sourcePermitted
                ? ChatBotOffSurfaceRedactionState.Redacted
                : ChatBotOffSurfaceRedactionState.Available;

        string postureLabel = uiText.IntentPostureLabel(posture);
        string stateLabel = uiText.TaskIntentEvaluationStateLabel(evaluationState);
        string guidanceText = uiText.IntentSafeGuidanceLabel(classification?.SafeGuidanceCode, evaluationState, intentCategory);
        string nonAuthorityNotice = uiText[ChatBotUiTextKey.ClassificationNonAuthorityNotice];
        string confidenceText = formatter.FormatConfidence(classification?.ConfidenceScore ?? 0.0);

        List<string> summaryParts = [postureLabel];
        if (!string.IsNullOrWhiteSpace(intentCategory) && !string.Equals(intentCategory, "informational", StringComparison.Ordinal))
        {
            summaryParts.Add(uiText.DetectedActionKindLabel(intentCategory));
        }

        summaryParts.Add(stateLabel);
        if (!sourceRestricted && !isFailureState && classification is not null)
        {
            summaryParts.Add($"{uiText[ChatBotUiTextKey.ConfidenceLabel]}: {confidenceText}");
        }

        summaryParts.Add(guidanceText);
        string visibleSummary = string.Join(" · ", summaryParts);
        string accessibleName = uiText.Get(ChatBotUiTextKey.IntentEvidencePanelAccessible, item.ItemId);
        string accessibleDescription = $"{visibleSummary} {nonAuthorityNotice}";

        return new ChatBotIntentOffSurfaceProjection(
            item.ItemId,
            posture,
            evaluationState,
            intentCategory,
            detectorVersion,
            sourcePermitted,
            offSurfaceState,
            sourcePermitted ? rawSource : null,
            segments,
            validatedOffsets,
            visibleSummary,
            accessibleName,
            accessibleDescription,
            guidanceText,
            nonAuthorityNotice);
    }

    /// <summary>Builds a redaction-safe off-surface affordance contract using the exact visible summary.</summary>
    /// <param name="kind">Target off-surface affordance kind.</param>
    /// <param name="uiText">Phrase-level UI localizer.</param>
    /// <param name="restrictedMarkers">Optional restricted source markers to verify absence against.</param>
    /// <returns>The validated <see cref="ChatBotOffSurfaceAffordanceContract"/>.</returns>
    public ChatBotOffSurfaceAffordanceContract BuildContract(
        ChatBotOffSurfaceAffordanceKind kind,
        ChatBotUiTextLocalizer uiText,
        IReadOnlyList<string>? restrictedMarkers = null)
    {
        ArgumentNullException.ThrowIfNull(uiText);
        string notice = RedactionState == ChatBotOffSurfaceRedactionState.Available
            ? string.Empty
            : SafeGuidanceText;
        return new ChatBotOffSurfaceAffordanceContract(
            kind,
            VisibleSummaryText,
            VisibleSummaryText,
            RedactionState,
            AccessibleName,
            AccessibleDescription,
            SafeGuidanceText,
            NonAuthorityNotice,
            notice,
            restrictedMarkers ?? []);
    }

    /// <summary>
    /// Splits <paramref name="fullSource"/> into contiguous plain-text segments marking validated non-overlapping evidence ranges.
    /// </summary>
    /// <param name="fullSource">Permitted immutable source text.</param>
    /// <param name="offsets">Validated evidence offsets.</param>
    /// <returns>Ordered plain-text segments covering <paramref name="fullSource"/> verbatim.</returns>
    public static IReadOnlyList<ChatBotIntentSourceSegment> BuildHighlightedSourceSegments(
        string fullSource,
        IReadOnlyList<ProjectConversationIntentEvidenceModel> offsets)
    {
        if (string.IsNullOrEmpty(fullSource))
        {
            return [];
        }

        if (offsets is null || offsets.Count == 0)
        {
            return [new ChatBotIntentSourceSegment(fullSource, false, null, 0, fullSource.Length)];
        }

        List<ChatBotIntentSourceSegment> segments = [];
        int cursor = 0;
        foreach (ProjectConversationIntentEvidenceModel offset in offsets
            .Where(offset => offset.StartOffset >= 0 && offset.EndOffset > offset.StartOffset && offset.EndOffset <= fullSource.Length)
            .OrderBy(static offset => offset.StartOffset)
            .ThenBy(static offset => offset.EndOffset))
        {
            if (offset.StartOffset < cursor)
            {
                continue;
            }

            if (offset.StartOffset > cursor)
            {
                segments.Add(new ChatBotIntentSourceSegment(
                    fullSource[cursor..offset.StartOffset],
                    false,
                    null,
                    cursor,
                    offset.StartOffset));
            }

            segments.Add(new ChatBotIntentSourceSegment(
                fullSource[offset.StartOffset..offset.EndOffset],
                true,
                offset.EvidenceReference,
                offset.StartOffset,
                offset.EndOffset));
            cursor = offset.EndOffset;
        }

        if (cursor < fullSource.Length)
        {
            segments.Add(new ChatBotIntentSourceSegment(
                fullSource[cursor..],
                false,
                null,
                cursor,
                fullSource.Length));
        }

        return segments;
    }

    private static ProjectConversationIntentEvidenceModel[] ValidateOffsetsForDisplay(
        string? rawSource,
        IReadOnlyList<ProjectConversationIntentEvidenceModel> offsets,
        bool sourcePermitted)
    {
        if (!sourcePermitted || string.IsNullOrEmpty(rawSource) || offsets is null || offsets.Count == 0)
        {
            return [];
        }

        List<ProjectConversationIntentEvidenceModel> safe = new(offsets.Count);
        foreach (ProjectConversationIntentEvidenceModel offset in offsets)
        {
            if (offset is null ||
                offset.StartOffset < 0 ||
                offset.EndOffset <= offset.StartOffset ||
                offset.EndOffset > rawSource.Length ||
                !string.Equals(offset.RedactionState, "permitted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string exactSlice = rawSource[offset.StartOffset..offset.EndOffset];
            if (ContainsRedactedPlaceholder(exactSlice))
            {
                continue;
            }

            if (offset.Excerpt is not null && !string.Equals(offset.Excerpt, exactSlice, StringComparison.Ordinal))
            {
                continue;
            }

            safe.Add(offset with
            {
                RedactionState = "permitted",
                Excerpt = exactSlice,
            });
        }

        return safe.ToArray();
    }

    private static bool ContainsRedactedPlaceholder(string text)
        => RedactedPlaceholderMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static string ResolveEvaluationState(ProjectConversationItemClassificationModel? classification, bool sourceRestricted)
    {
        if (sourceRestricted)
        {
            return "redacted";
        }

        if (!string.IsNullOrWhiteSpace(classification?.EvaluationState))
        {
            return classification!.EvaluationState!;
        }

        if (string.Equals(classification?.RedactionState, "unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return "detector-unavailable";
        }

        return "classified";
    }

    private static string? ResolveIntentCategory(
        ProjectConversationItemClassificationModel? classification,
        ProjectConversationDetectedIntentModel? detectedIntent,
        string evaluationState)
    {
        if (!string.Equals(evaluationState, "classified", StringComparison.Ordinal))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(classification?.IntentCategory))
        {
            return classification!.IntentCategory;
        }

        if (string.Equals(classification?.Kind, "actionable", StringComparison.OrdinalIgnoreCase))
        {
            return detectedIntent?.ActionKind switch
            {
                "request-information" or "RequestInformation" => "request-information",
                "request-action" or "RequestAction" => "request-action",
                "request-decision" or "RequestDecision" => "request-decision",
                _ => null,
            };
        }

        return "informational";
    }

    private static string ResolvePosture(
        ProjectConversationItemClassificationModel? classification,
        string evaluationState,
        string? intentCategory)
        => evaluationState switch
        {
            "redacted" => "redacted",
            "indeterminate" or "low-confidence" or "conflicting-evidence" => "indeterminate",
            "source-version-mismatch" or "malformed-offsets" or "detector-failure" or "detector-unavailable" or "provider-unavailable" => "failure",
            _ when intentCategory is "request-information" or "request-action" or "request-decision" => "actionable",
            _ when string.Equals(classification?.Kind, "actionable", StringComparison.OrdinalIgnoreCase) => "actionable",
            _ => "informational",
        };
}
