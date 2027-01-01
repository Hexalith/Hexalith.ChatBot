namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Stable safe read-only guidance codes displayed in intent evidence review for later governed disposition.
/// Never implies approval, low risk, executability, or completion.
/// </summary>
internal static class TaskIntentSafeGuidanceCodes
{
    /// <summary>Guidance for informational entries requiring no governed action.</summary>
    public const string InformationalContextOnly = "intent_guidance_informational_only";

    /// <summary>Guidance for actionable entries clarifying governed review is required before any future proposal.</summary>
    public const string ActionableRequiresGovernedDisposition = "intent_guidance_actionable_governed_review";

    /// <summary>Guidance for low-confidence or conflicting-evidence indeterminate entries.</summary>
    public const string IndeterminateManualReview = "intent_guidance_indeterminate_manual_review";

    /// <summary>Guidance when source version mismatch or malformed offsets invalidate automated evidence.</summary>
    public const string RefreshAndInspectSource = "intent_guidance_refresh_and_inspect_source";

    /// <summary>Guidance when detector or AI provider is unavailable while non-AI workflows continue.</summary>
    public const string ManualReviewWhileDetectorUnavailable = "intent_guidance_manual_review_detector_unavailable";

    /// <summary>Guidance when source content is redacted or unauthorized.</summary>
    public const string RedactedSourceRestricted = "intent_guidance_redacted_restricted";

    /// <summary>Guidance when untrusted instruction-like text is contained as untrusted data.</summary>
    public const string UntrustedInstructionContained = "intent_guidance_untrusted_instruction_contained";
}
