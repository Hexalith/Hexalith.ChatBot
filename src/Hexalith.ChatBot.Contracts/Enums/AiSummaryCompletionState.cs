using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Explicit completion and availability posture for an AI-generated summary or outcome.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<AiSummaryCompletionState>))]
public enum AiSummaryCompletionState
{
    /// <summary>The AI summary or outcome completed against all required authorized sources.</summary>
    [EnumMember(Value = "complete")]
    Complete,

    /// <summary>The AI output is partial and must not be treated as a committed Project message.</summary>
    [EnumMember(Value = "partial")]
    Partial,

    /// <summary>The AI output is stale because underlying source or association state changed.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>The AI output was superseded by a newer AI outcome or summary.</summary>
    [EnumMember(Value = "superseded")]
    Superseded,

    /// <summary>AI generation failed safely without replacing authoritative source evidence.</summary>
    [EnumMember(Value = "failed")]
    Failed,

    /// <summary>AI output was withheld or redacted because the viewer lacks required authority.</summary>
    [EnumMember(Value = "redacted")]
    Redacted,

    /// <summary>One or more required source references are missing or unavailable.</summary>
    [EnumMember(Value = "missing-source")]
    MissingSource,

    /// <summary>AI summary output is unavailable under current runtime or gate conditions.</summary>
    [EnumMember(Value = "unavailable")]
    Unavailable,
}
