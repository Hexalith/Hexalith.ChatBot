namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Stable machine reason codes emitted by the independently versioned TaskIntentDetector.
/// </summary>
internal static class TaskIntentDetectorReasonCodes
{
    /// <summary>Message classified determinately as informational.</summary>
    public const string ClassifiedInformational = "task_intent_classified_informational";

    /// <summary>Message classified determinately as requesting information.</summary>
    public const string ClassifiedRequestInformation = "task_intent_classified_request_information";

    /// <summary>Message classified determinately as requesting action.</summary>
    public const string ClassifiedRequestAction = "task_intent_classified_request_action";

    /// <summary>Message classified determinately as requesting a decision.</summary>
    public const string ClassifiedRequestDecision = "task_intent_classified_request_decision";

    /// <summary>Confidence fell below the detector's own calibration threshold.</summary>
    public const string LowConfidence = "task_intent_low_confidence";

    /// <summary>Multiple conflicting intent categories were observed.</summary>
    public const string ConflictingEvidence = "task_intent_conflicting_evidence";

    /// <summary>Evaluated source version did not match the exact immutable source version.</summary>
    public const string SourceVersionMismatch = "task_intent_source_version_mismatch";

    /// <summary>Evidence offsets were out of range, malformed, or referenced redacted content.</summary>
    public const string MalformedOffsets = "task_intent_malformed_offsets";

    /// <summary>Detector failed unexpectedly and failed closed without automation.</summary>
    public const string DetectorFailure = "task_intent_detector_failure";

    /// <summary>Detector artifact is missing, disabled, or unqualified.</summary>
    public const string DetectorUnavailable = "detector-unavailable";

    /// <summary>AI provider is unavailable; non-AI workflows continue unaffected.</summary>
    public const string ProviderUnavailable = "task_intent_provider_unavailable";

    /// <summary>Source content is redacted, audit-only, or unauthorized.</summary>
    public const string RedactedSource = "task_intent_source_redacted";

    /// <summary>Source content is missing or unavailable for evaluation.</summary>
    public const string SourceContentUnavailable = "task_intent_source_content_unavailable";

    /// <summary>Untrusted instruction-like content detected; contained as data without authority.</summary>
    public const string UntrustedInstructionDetected = "untrusted-instruction-detected";

    /// <summary>Required scope metadata for evaluation was missing or invalid.</summary>
    public const string InvalidScope = "task_intent_invalid_scope";
}
