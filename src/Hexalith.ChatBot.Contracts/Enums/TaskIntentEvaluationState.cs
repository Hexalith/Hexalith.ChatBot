using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Typed evaluation state for TaskIntentDetector outcomes, distinguishing determinate classification
/// from indeterminate review and fail-closed error states.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<TaskIntentEvaluationState>))]
public enum TaskIntentEvaluationState
{
    /// <summary>Intent was determinately classified with validated offsets.</summary>
    [EnumMember(Value = "classified")]
    Classified,

    /// <summary>Intent could not be determinately classified and requires manual review.</summary>
    [EnumMember(Value = "indeterminate")]
    Indeterminate,

    /// <summary>Confidence fell below the detector's independent calibration threshold.</summary>
    [EnumMember(Value = "low-confidence")]
    LowConfidence,

    /// <summary>Conflicting intent cues were detected across distinct categories.</summary>
    [EnumMember(Value = "conflicting-evidence")]
    ConflictingEvidence,

    /// <summary>Evaluated source version did not match the exact immutable source version.</summary>
    [EnumMember(Value = "source-version-mismatch")]
    SourceVersionMismatch,

    /// <summary>Evidence offsets were out of range, inverted, or referenced redacted content.</summary>
    [EnumMember(Value = "malformed-offsets")]
    MalformedOffsets,

    /// <summary>The detector encountered an unexpected failure and failed closed without automation.</summary>
    [EnumMember(Value = "detector-failure")]
    DetectorFailure,

    /// <summary>The independently versioned detector artifact is unavailable or unqualified.</summary>
    [EnumMember(Value = "detector-unavailable")]
    DetectorUnavailable,

    /// <summary>The AI provider is unavailable; non-AI conversation and review workflows remain available.</summary>
    [EnumMember(Value = "provider-unavailable")]
    ProviderUnavailable,

    /// <summary>Source content is redacted, audit-only, or unauthorized so no source evidence can be disclosed.</summary>
    [EnumMember(Value = "redacted")]
    Redacted,
}
