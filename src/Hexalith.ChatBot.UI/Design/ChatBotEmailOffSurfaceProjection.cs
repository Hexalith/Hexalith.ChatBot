using System.Globalization;

using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.ProjectConversation;

namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Single canonical redacted projection for associated email conversation items, shared identically by
/// visible UI rendering, accessible names/descriptions, copy, transcript, export, and read-aloud artifacts.
/// </summary>
public sealed record ChatBotEmailOffSurfaceProjection(
    string ContentState,
    ChatBotEvidenceState EvidenceState,
    ChatBotOffSurfaceRedactionState RedactionState,
    string VisibleSummaryText,
    string AccessibleName,
    string AccessibleDescription,
    string RedactionNotice,
    string DisabledReason,
    string EscalationGuidance)
{
    /// <summary>Creates the canonical visible and off-surface projection for an associated email item.</summary>
    /// <param name="item">The associated email conversation item.</param>
    /// <param name="uiText">The phrase-level UI localizer.</param>
    /// <returns>A redaction-safe projection shared by visible and off-surface consumers.</returns>
    public static ChatBotEmailOffSurfaceProjection Create(
        ProjectConversationItemModel item,
        ChatBotUiTextLocalizer uiText)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(uiText);

        string contentState = ResolveContentState(item);
        ChatBotEvidenceState evidenceState = ResolveEvidenceState(contentState);
        ChatBotOffSurfaceRedactionState offSurfaceState = ResolveOffSurfaceRedactionState(contentState);
        string lifecycleLabel = uiText.AssociationLifecycleStateLabel(item.LifecycleState);
        string stateHeadline = uiText.EmailContentStateLabel(contentState);
        bool isRestricted = contentState is "redacted" or "audit-only" or "stale" or "unavailable" or "unauthorized";
        bool isAvailable = string.Equals(contentState, "available", StringComparison.Ordinal);

        string redactionNotice = isRestricted
            ? uiText.EmailContentStateDetail(contentState)
            : uiText[ChatBotUiTextKey.OffSurfaceRedactedNotice];
        string disabledReason = uiText[ChatBotUiTextKey.EmailOffSurfaceDisabledReason];
        string escalationGuidance = uiText[ChatBotUiTextKey.EmailOffSurfaceEscalationGuidance];

        string actorLabel = ResolveSafeActorLabel(item, isAvailable);
        string accessibleName = string.Equals(item.ActorKind, "SystemDecision", StringComparison.Ordinal)
            ? uiText.Get(ChatBotUiTextKey.ProjectConversationSystemDecisionAccessible, actorLabel, item.LifecycleState)
            : uiText.Get(ChatBotUiTextKey.ProjectConversationEmailItemAccessible, actorLabel, item.LifecycleState);

        string visibleSummary;
        if (isAvailable)
        {
            List<string> parts = [stateHeadline, lifecycleLabel];
            if (!string.IsNullOrWhiteSpace(item.EmailSenderDisplay))
            {
                parts.Add($"{uiText[ChatBotUiTextKey.EmailConversationSenderLabel]}: {item.EmailSenderDisplay}");
            }

            if (item.EmailRecipients.Count > 0)
            {
                parts.Add($"{uiText[ChatBotUiTextKey.EmailConversationRecipientsLabel]}: {string.Join(", ", item.EmailRecipients)}");
            }

            if (!string.IsNullOrWhiteSpace(item.EmailSubjectContext))
            {
                parts.Add($"{uiText[ChatBotUiTextKey.EmailConversationSubjectLabel]}: {item.EmailSubjectContext}");
            }

            if (!string.IsNullOrWhiteSpace(item.EmailBodyContext))
            {
                parts.Add(item.EmailBodyContext);
            }

            visibleSummary = string.Join(" · ", parts);
        }
        else if (isRestricted)
        {
            visibleSummary = $"{stateHeadline}. {redactionNotice}";
        }
        else
        {
            string sourceType = item.SourceProvenanceDisplayToken ?? item.SourceProvenance;
            visibleSummary = $"{stateHeadline} · {sourceType} · {lifecycleLabel} ({item.OccurredAt.ToUniversalTime().ToString("u", CultureInfo.InvariantCulture)})";
        }

        string accessibleDescription = isRestricted
            ? $"{stateHeadline}. {redactionNotice}"
            : visibleSummary;

        return new ChatBotEmailOffSurfaceProjection(
            contentState,
            evidenceState,
            offSurfaceState,
            visibleSummary,
            accessibleName,
            accessibleDescription,
            redactionNotice,
            disabledReason,
            escalationGuidance);
    }

    /// <summary>Builds a redaction-safe off-surface affordance contract using the exact visible text.</summary>
    /// <param name="kind">The target off-surface affordance kind (copy, transcript, export, read-aloud, evidence copy).</param>
    /// <param name="restrictedMarkers">Optional restricted source markers to verify absence against.</param>
    /// <returns>The validated <see cref="ChatBotOffSurfaceAffordanceContract"/>.</returns>
    public ChatBotOffSurfaceAffordanceContract BuildContract(
        ChatBotOffSurfaceAffordanceKind kind,
        IReadOnlyList<string>? restrictedMarkers = null)
        => new(
            kind,
            VisibleSummaryText,
            VisibleSummaryText,
            RedactionState,
            AccessibleName,
            AccessibleDescription,
            DisabledReason,
            EscalationGuidance,
            RedactionNotice,
            restrictedMarkers ?? []);

    /// <summary>Resolves the canonical content state token from item content and redaction state.</summary>
    /// <param name="item">The associated email conversation item.</param>
    /// <returns>One of <c>available</c>, <c>metadata-only</c>, <c>redacted</c>, <c>audit-only</c>, <c>stale</c>, <c>unavailable</c>, or <c>unauthorized</c>.</returns>
    public static string ResolveContentState(ProjectConversationItemModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.SourceContentState, "unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return "unauthorized";
        }

        if (string.Equals(item.RedactionState, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.RedactionState, "audit-only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.SourceContentState, "audit-only", StringComparison.OrdinalIgnoreCase))
        {
            return "audit-only";
        }

        if (string.Equals(item.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.SourceContentState, "redacted", StringComparison.OrdinalIgnoreCase))
        {
            return "redacted";
        }

        if (string.Equals(item.SourceContentState, "stale", StringComparison.OrdinalIgnoreCase) ||
            item.IsCorrectedContextStale == true ||
            string.Equals(item.LifecycleState, "Correcting", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.LifecycleState, "CorrectionDelayed", StringComparison.OrdinalIgnoreCase))
        {
            return "stale";
        }

        if (string.Equals(item.RedactionState, "unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.SourceContentState, "unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return "unavailable";
        }

        if (string.Equals(item.SourceContentState, "available", StringComparison.OrdinalIgnoreCase) &&
            (!string.IsNullOrWhiteSpace(item.EmailSubjectContext) ||
             !string.IsNullOrWhiteSpace(item.EmailBodyContext) ||
             !string.IsNullOrWhiteSpace(item.EmailSenderDisplay) ||
             item.EmailRecipients.Count > 0))
        {
            return "available";
        }

        return "metadata-only";
    }

    private static string ResolveSafeActorLabel(ProjectConversationItemModel item, bool isAvailable)
        => isAvailable && !string.IsNullOrWhiteSpace(item.EmailSenderDisplay)
            ? item.EmailSenderDisplay
            : item.ActorLabel;

    private static ChatBotEvidenceState ResolveEvidenceState(string contentState)
        => contentState switch
        {
            "unauthorized" => ChatBotEvidenceState.Unauthorized,
            "redacted" or "audit-only" => ChatBotEvidenceState.Redacted,
            "unavailable" or "stale" => ChatBotEvidenceState.Unavailable,
            _ => ChatBotEvidenceState.Available,
        };

    private static ChatBotOffSurfaceRedactionState ResolveOffSurfaceRedactionState(string contentState)
        => contentState switch
        {
            "unauthorized" => ChatBotOffSurfaceRedactionState.Unauthorized,
            "redacted" or "audit-only" or "unavailable" or "stale" => ChatBotOffSurfaceRedactionState.Redacted,
            _ => ChatBotOffSurfaceRedactionState.Available,
        };
}
