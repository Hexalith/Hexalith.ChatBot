using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.FrontComposer.Contracts.Attributes;

using Microsoft.AspNetCore.Components;

namespace Hexalith.ChatBot.UI.Components.Governed;

/// <summary>Shared, encoded metadata rendering for association review surfaces.</summary>
internal static class AssociationReviewRendering
{
    /// <summary>Renders an opaque identifier or wire token as a code value.</summary>
    /// <param name="label">The localized field label.</param>
    /// <param name="value">The already authorized value.</param>
    /// <returns>The Fluent key-value row.</returns>
    internal static RenderFragment CodeRow(string label, string? value) => ChatBotMetadataRendering.CodeRow(label, value);

    /// <summary>Renders localized display text with Fluent typography.</summary>
    /// <param name="label">The localized field label.</param>
    /// <param name="value">The already authorized display value.</param>
    /// <returns>The Fluent key-value row.</returns>
    internal static RenderFragment TextRow(string label, string? value) => ChatBotMetadataRendering.TextRow(label, value);

    /// <summary>Checks whether the available evidence has metadata to show in the panel.</summary>
    internal static bool CanOpenEvidence(AssociationEvidenceModel evidence)
        => evidence.State is ChatBotEvidenceState.Available
            && (!string.IsNullOrWhiteSpace(evidence.Reference)
                || !string.IsNullOrWhiteSpace(evidence.Fingerprint)
                || !string.IsNullOrWhiteSpace(evidence.Kind));

    /// <summary>Withholds both kind and reference when evidence is access-restricted or redacted.</summary>
    /// <param name="evidence">The server-authorized evidence metadata.</param>
    /// <param name="text">The active phrase localizer.</param>
    /// <returns>Available metadata or the localized restricted-evidence placeholder.</returns>
    internal static string EvidenceText(AssociationEvidenceModel evidence, ChatBotUiTextLocalizer text)
        => !evidence.IsRestricted && (!string.IsNullOrWhiteSpace(evidence.Kind) || !string.IsNullOrWhiteSpace(evidence.Reference))
            ? string.Concat(evidence.Kind, " ", evidence.Reference).Trim()
            : text[ChatBotUiTextKey.AssociationReviewEvidenceRestricted];

    /// <summary>Maps a canonical evidence freshness token to a semantic FrontComposer badge slot.</summary>
    internal static BadgeSlot FreshnessBadgeSlot(string? freshnessState)
        => freshnessState switch
        {
            "fresh" => BadgeSlot.Success,
            "stale" => BadgeSlot.Warning,
            "expired" => BadgeSlot.Danger,
            _ => BadgeSlot.Neutral,
        };
}
