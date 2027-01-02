using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Explicit FR22 AI-outcome category distinguishing proposals, allowed responses, denials, failures, completed executions, and summaries.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<AiOutcomeCategory>))]
public enum AiOutcomeCategory
{
    /// <summary>An AI proposal awaiting or linked to human review and approval.</summary>
    [EnumMember(Value = "proposal")]
    Proposal,

    /// <summary>An explicitly policy-allowed low-risk AI response.</summary>
    [EnumMember(Value = "allowed-response")]
    AllowedResponse,

    /// <summary>An AI request denied or refused by policy, authority, or untrusted-instruction containment.</summary>
    [EnumMember(Value = "denied-request")]
    DeniedRequest,

    /// <summary>An AI request or execution that failed safely.</summary>
    [EnumMember(Value = "failed-request")]
    FailedRequest,

    /// <summary>A completed approved AI command execution outcome.</summary>
    [EnumMember(Value = "completed-execution")]
    CompletedExecution,

    /// <summary>An AI-generated summary visually and structurally separated from source evidence.</summary>
    [EnumMember(Value = "ai-summary")]
    AiSummary,
}
