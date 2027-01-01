using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed categorical output label emitted by the independently versioned TaskIntentDetector.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<TaskIntentCategory>))]
public enum TaskIntentCategory
{
    /// <summary>Informational project context with no actionable request.</summary>
    [EnumMember(Value = "informational")]
    Informational,

    /// <summary>Actionable request asking for information or clarification.</summary>
    [EnumMember(Value = "request-information")]
    RequestInformation,

    /// <summary>Actionable request asking for a concrete task or project action.</summary>
    [EnumMember(Value = "request-action")]
    RequestAction,

    /// <summary>Actionable request asking for a human decision or sign-off.</summary>
    [EnumMember(Value = "request-decision")]
    RequestDecision,
}
