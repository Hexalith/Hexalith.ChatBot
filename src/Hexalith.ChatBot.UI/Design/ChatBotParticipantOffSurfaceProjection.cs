using System.Globalization;

using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.ProjectConversation;

namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Single canonical redacted projection for participant attribution conversation items, shared identically by
/// visible UI rendering, accessible names/descriptions, copy, transcript, export, and read-aloud artifacts.
/// </summary>
public sealed record ChatBotParticipantOffSurfaceProjection(
    string DisplayState,
    string FreshnessState,
    ChatBotEvidenceState EvidenceState,
    ChatBotOffSurfaceRedactionState RedactionState,
    ChatBotActorCategory ActorCategory,
    string SafeActorLabel,
    string SafeDisplayKindLabel,
    string? SafeSourceRoleLabel,
    string SafeOriginLabel,
    string AuthorityPostureToken,
    string? SafeAuthorityPostureLabel,
    string? SafeBlockedReason,
    string? SafePartyId,
    string? SafeEvidenceReference,
    string? SafeEvidenceFingerprint,
    IReadOnlyList<string> SafeAllowedReviewActions,
    bool IsResolved,
    bool IsAuthorityActionUnavailable,
    string SafeUnavailableReason,
    string VisibleSummaryText,
    string AccessibleName,
    string AccessibleDescription,
    string RedactionNotice,
    string DisabledReason,
    string EscalationGuidance)
{
    /// <summary>Creates the canonical visible and off-surface projection for a participant conversation item.</summary>
    /// <param name="item">The participant conversation item.</param>
    /// <param name="uiText">The phrase-level UI localizer.</param>
    /// <returns>A redaction-safe projection shared identically across visible markup, ARIA, and off-surface outputs.</returns>
    public static ChatBotParticipantOffSurfaceProjection Create(
        ProjectConversationItemModel item,
        ChatBotUiTextLocalizer uiText)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(uiText);

        HashSet<string> redactedFields = new(item.ParticipantFieldRedactions ?? [], StringComparer.OrdinalIgnoreCase);
        string displayState = ResolveDisplayState(item, redactedFields);
        bool isUnauthorized = string.Equals(displayState, "unauthorized", StringComparison.Ordinal) ||
            string.Equals(item.ParticipantDisplayKind, "RestrictedParticipant", StringComparison.Ordinal) ||
            string.Equals(item.ParticipantRedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase);
        bool isUnresolved = !isUnauthorized && (
            string.Equals(item.ParticipantDisplayKind, "UnresolvedParticipant", StringComparison.Ordinal) ||
            !string.Equals(item.ParticipantStatus, "Resolved", StringComparison.Ordinal));
        bool isResolved = !isUnauthorized && !isUnresolved;

        bool suppressDisplayLabel = isUnauthorized || isUnresolved || redactedFields.Contains("display-label") ||
            string.Equals(displayState, "stale", StringComparison.Ordinal) ||
            string.Equals(displayState, "unavailable", StringComparison.Ordinal) ||
            string.Equals(displayState, "redacted", StringComparison.Ordinal);
        bool suppressPartyId = isUnauthorized || isUnresolved || redactedFields.Contains("party-id");
        bool suppressSourceRole = isUnauthorized || redactedFields.Contains("source-role") ||
            string.Equals(item.ParticipantSourceRole, "redacted", StringComparison.OrdinalIgnoreCase);
        bool suppressEvidenceRef = isUnauthorized || redactedFields.Contains("evidence-reference");
        bool suppressEvidenceFingerprint = isUnauthorized || redactedFields.Contains("evidence-fingerprint");
        bool suppressReviewActions = isUnauthorized || redactedFields.Contains("review-actions");

        string? safePartyId = !suppressPartyId && !string.IsNullOrWhiteSpace(item.PartyId)
            ? item.PartyId
            : null;
        string? safeEvidenceRef = !suppressEvidenceRef && !string.IsNullOrWhiteSpace(item.ParticipantEvidenceReference)
            ? item.ParticipantEvidenceReference
            : null;
        string? safeEvidenceFingerprint = !suppressEvidenceFingerprint && !string.IsNullOrWhiteSpace(item.ParticipantEvidenceFingerprint)
            ? item.ParticipantEvidenceFingerprint
            : null;
        string[] safeReviewActions = suppressReviewActions
            ? []
            : (item.ParticipantAllowedReviewActions ?? []).ToArray();

        string displayKindLabel = isUnauthorized
            ? uiText[ChatBotUiTextKey.ParticipantRestrictedLabel]
            : item.ParticipantDisplayKind switch
            {
                "InternalParticipant" => uiText[ChatBotUiTextKey.ParticipantInternalLabel],
                "ExternalParticipant" => uiText[ChatBotUiTextKey.ParticipantExternalLabel],
                "UnresolvedParticipant" => uiText[ChatBotUiTextKey.ParticipantUnresolvedLabel],
                _ => uiText[ChatBotUiTextKey.ParticipantRestrictedLabel],
            };

        string safeActorLabel;
        if (isUnauthorized)
        {
            safeActorLabel = uiText[ChatBotUiTextKey.ParticipantRestrictedLabel];
        }
        else if (isUnresolved)
        {
            safeActorLabel = uiText[ChatBotUiTextKey.ParticipantUnresolvedLabel];
        }
        else if (!suppressDisplayLabel && !string.IsNullOrWhiteSpace(item.ActorLabel))
        {
            safeActorLabel = item.ActorLabel;
        }
        else if (safePartyId is not null)
        {
            safeActorLabel = safePartyId;
        }
        else
        {
            safeActorLabel = uiText[ChatBotUiTextKey.ParticipantRestrictedLabel];
        }

        string originToken = ChatBotActorAttribution.ResolveOriginToken(
            item.ActorKind,
            item.ParticipantOrigin,
            item.SurfaceOrigin,
            item.SourceProvenance);
        string safeOriginLabel = uiText.ActorOriginText(originToken);

        string? safeSourceRoleLabel = suppressSourceRole
            ? uiText[ChatBotUiTextKey.ParticipantSourceRoleRedacted]
            : !string.IsNullOrWhiteSpace(item.ParticipantSourceRole)
                ? uiText.ParticipantSourceRoleText(item.ParticipantSourceRole)
                : null;

        ChatBotActorCategory actorCategory = isUnauthorized || isUnresolved
            ? ChatBotActorCategory.ExternalParty
            : ChatBotActorAttribution.ResolveCategory(
                item.ActorKind,
                item.ParticipantOrigin ?? item.SurfaceOrigin,
                string.Equals(item.ParticipantDisplayKind, "ExternalParticipant", StringComparison.Ordinal),
                ChatBotActorCategory.ExternalParty);

        string? authorityPostureToken = ChatBotActorAttribution.ResolveAuthorityPostureToken(
            item.ActorKind,
            actorCategory,
            item.ParticipantAuthorityPosture,
            isExternalSender: string.Equals(item.ParticipantDisplayKind, "ExternalParticipant", StringComparison.Ordinal));
        if (isUnauthorized)
        {
            authorityPostureToken = "restricted-no-authority";
        }
        else if (isUnresolved)
        {
            authorityPostureToken = "unresolved-no-authority";
        }
        else if (string.Equals(displayState, "stale", StringComparison.Ordinal) ||
                 string.Equals(displayState, "unavailable", StringComparison.Ordinal))
        {
            authorityPostureToken = "stale-no-authority";
        }
        else if (string.Equals(displayState, "redacted", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(authorityPostureToken))
        {
            authorityPostureToken = suppressPartyId ? "restricted-no-authority" : "non-authoritative-display";
        }

        string effectiveAuthorityPostureToken = !string.IsNullOrWhiteSpace(authorityPostureToken)
            ? authorityPostureToken!
            : "resolved-party";
        string? safeAuthorityPostureLabel = !string.IsNullOrWhiteSpace(authorityPostureToken)
            ? uiText.ActorAuthorityPostureText(authorityPostureToken)
            : null;
        string? safeBlockedReason = isUnauthorized || string.IsNullOrWhiteSpace(item.ParticipantBlockedReason)
            ? null
            : item.ParticipantBlockedReason;

        string freshnessState = ResolveFreshnessState(item, displayState, isUnauthorized, isUnresolved);
        bool isAuthorityActionUnavailable = !isResolved ||
            !string.IsNullOrWhiteSpace(authorityPostureToken) ||
            !string.IsNullOrWhiteSpace(item.ParticipantBlockedReason) ||
            !string.IsNullOrWhiteSpace(item.ParticipantAuthorityUnavailableReason);

        string safeUnavailableReason = ResolveUnavailableReason(
            item,
            uiText,
            displayState,
            isUnauthorized,
            isUnresolved);

        ChatBotEvidenceState evidenceState = isUnauthorized
            ? ChatBotEvidenceState.Unauthorized
            : string.Equals(displayState, "redacted", StringComparison.Ordinal) || redactedFields.Count > 0
                ? ChatBotEvidenceState.Redacted
                : isUnresolved || string.Equals(displayState, "stale", StringComparison.Ordinal) || string.Equals(displayState, "unavailable", StringComparison.Ordinal)
                    ? ChatBotEvidenceState.Unavailable
                    : ChatBotEvidenceState.Available;

        ChatBotOffSurfaceRedactionState offSurfaceState = isUnauthorized
            ? ChatBotOffSurfaceRedactionState.Unauthorized
            : string.Equals(displayState, "redacted", StringComparison.Ordinal) || redactedFields.Count > 0 || isUnresolved || string.Equals(displayState, "stale", StringComparison.Ordinal) || string.Equals(displayState, "unavailable", StringComparison.Ordinal)
                ? ChatBotOffSurfaceRedactionState.Redacted
                : ChatBotOffSurfaceRedactionState.Available;

        string statusLabel = uiText.ParticipantStatusLabel(item.ParticipantStatus);
        string displayStateLabel = uiText.ParticipantDisplayStateText(displayState);
        string freshnessLabel = uiText.EvidenceFreshnessLabel(freshnessState);

        List<string> summaryParts =
        [
            displayKindLabel,
            safeActorLabel,
            $"{uiText[ChatBotUiTextKey.ParticipantStatusLabel]}: {statusLabel}",
        ];
        if (!string.IsNullOrWhiteSpace(safeSourceRoleLabel))
        {
            summaryParts.Add($"{uiText[ChatBotUiTextKey.ParticipantSourceRoleLabel]}: {safeSourceRoleLabel}");
        }

        summaryParts.Add($"{uiText[ChatBotUiTextKey.ActorOriginLabel]}: {safeOriginLabel}");
        summaryParts.Add($"{uiText[ChatBotUiTextKey.ParticipantDisplayStateLabel]}: {displayStateLabel}");
        summaryParts.Add($"{uiText[ChatBotUiTextKey.ParticipantDisplayFreshnessLabel]}: {freshnessLabel}");
        if (!string.IsNullOrWhiteSpace(safeAuthorityPostureLabel))
        {
            summaryParts.Add(safeAuthorityPostureLabel);
        }

        if (safePartyId is not null && !string.Equals(safeActorLabel, safePartyId, StringComparison.Ordinal))
        {
            summaryParts.Add($"{uiText[ChatBotUiTextKey.PartyIdLabel]}: {safePartyId}");
        }

        if (isAuthorityActionUnavailable)
        {
            summaryParts.Add(safeUnavailableReason);
        }

        string visibleSummary = string.Join(" · ", summaryParts);
        string accessibleName = uiText.Get(
            ChatBotUiTextKey.ProjectConversationParticipantItemAccessible,
            displayKindLabel,
            safeActorLabel,
            item.LifecycleState);

        string redactionNotice = offSurfaceState is ChatBotOffSurfaceRedactionState.Redacted or ChatBotOffSurfaceRedactionState.Unauthorized
            ? safeUnavailableReason
            : uiText[ChatBotUiTextKey.OffSurfaceRedactedNotice];

        return new ChatBotParticipantOffSurfaceProjection(
            displayState,
            freshnessState,
            evidenceState,
            offSurfaceState,
            actorCategory,
            safeActorLabel,
            displayKindLabel,
            safeSourceRoleLabel,
            safeOriginLabel,
            effectiveAuthorityPostureToken,
            safeAuthorityPostureLabel,
            safeBlockedReason,
            safePartyId,
            safeEvidenceRef,
            safeEvidenceFingerprint,
            safeReviewActions,
            isResolved,
            isAuthorityActionUnavailable,
            safeUnavailableReason,
            visibleSummary,
            accessibleName,
            visibleSummary,
            redactionNotice,
            uiText[ChatBotUiTextKey.ParticipantOffSurfaceDisabledReason],
            uiText[ChatBotUiTextKey.ParticipantOffSurfaceEscalationGuidance]);
    }

    /// <summary>Builds a redaction-safe off-surface affordance contract using the exact visible text.</summary>
    /// <param name="kind">The target off-surface affordance kind (copy, transcript, export, read-aloud, evidence copy).</param>
    /// <param name="restrictedMarkers">Optional suppressed identity markers to assert absence against.</param>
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

    /// <summary>Formats a single UTC timestamped freshness chip label when an observation timestamp is present.</summary>
    public static string FormatFreshnessChipText(
        ChatBotUiTextLocalizer uiText,
        string freshnessState,
        DateTimeOffset? observedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(uiText);
        string label = uiText.EvidenceFreshnessLabel(freshnessState);
        return observedAtUtc is { } timestamp
            ? uiText.Get(
                ChatBotUiTextKey.AssociationReviewFreshnessTimestampTemplate,
                label,
                timestamp.ToUniversalTime().ToString("u", CultureInfo.InvariantCulture))
            : label;
    }

    private static string ResolveDisplayState(
        ProjectConversationItemModel item,
        HashSet<string> redactedFields)
    {
        if (string.Equals(item.ParticipantDisplayState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.ParticipantRedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.ParticipantDisplayKind, "RestrictedParticipant", StringComparison.Ordinal))
        {
            return "unauthorized";
        }

        if (string.Equals(item.ParticipantDisplayState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.ParticipantRedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            redactedFields.Count > 0)
        {
            return "redacted";
        }

        if (string.Equals(item.ParticipantDisplayState, "stale", StringComparison.OrdinalIgnoreCase) ||
            item.IsCorrectedContextStale == true ||
            string.Equals(item.LifecycleState, "Correcting", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.LifecycleState, "CorrectionDelayed", StringComparison.OrdinalIgnoreCase))
        {
            return "stale";
        }

        if (string.Equals(item.ParticipantDisplayState, "unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.ParticipantRedactionState, "unavailable", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(item.ParticipantStatus, "Resolved", StringComparison.Ordinal))
        {
            return "unavailable";
        }

        if (string.Equals(item.ParticipantDisplayState, "stable-id-fallback", StringComparison.OrdinalIgnoreCase))
        {
            return "stable-id-fallback";
        }

        if (string.Equals(item.ParticipantDisplayState, "available", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(item.ActorLabel))
        {
            return "available";
        }

        return !string.IsNullOrWhiteSpace(item.PartyId) ? "stable-id-fallback" : "unavailable";
    }

    private static string ResolveFreshnessState(
        ProjectConversationItemModel item,
        string displayState,
        bool isUnauthorized,
        bool isUnresolved)
    {
        if (!string.IsNullOrWhiteSpace(item.ParticipantDisplayFreshness))
        {
            string normalized = item.ParticipantDisplayFreshness.Trim().ToLowerInvariant();
            if (normalized is "fresh" or "stale" or "expired")
            {
                return normalized;
            }
        }

        if (isUnauthorized)
        {
            return "expired";
        }

        if (isUnresolved || displayState is "stale" or "unavailable")
        {
            return "stale";
        }

        return "fresh";
    }

    private static string ResolveUnavailableReason(
        ProjectConversationItemModel item,
        ChatBotUiTextLocalizer uiText,
        string displayState,
        bool isUnauthorized,
        bool isUnresolved)
    {
        if (isUnauthorized)
        {
            return uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableUnauthorized];
        }

        if (!string.IsNullOrWhiteSpace(item.ParticipantBlockedReason))
        {
            string blockedLabel = uiText.ParticipantBlockedReasonLabel(item.ParticipantBlockedReason);
            string baseReason = uiText.Get(ChatBotUiTextKey.ParticipantUnavailableReasonTemplate, blockedLabel);
            return $"{baseReason} {uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableUnresolved]}";
        }

        if (!string.IsNullOrWhiteSpace(item.ParticipantAuthorityUnavailableReason))
        {
            return uiText.ParticipantAuthorityUnavailableText(item.ParticipantAuthorityUnavailableReason);
        }

        if (isUnresolved)
        {
            return uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableUnresolved];
        }

        return displayState switch
        {
            "stale" => uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableStale],
            "unavailable" => uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableDirectory],
            "redacted" => uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableRedacted],
            _ when string.Equals(item.ParticipantDisplayKind, "ExternalParticipant", StringComparison.Ordinal) =>
                uiText[ChatBotUiTextKey.ParticipantAuthorityUnavailableNonAuthoritative],
            _ => uiText[ChatBotUiTextKey.ParticipantUnavailableReason],
        };
    }
}
