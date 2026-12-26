using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// User-safe operational state surfaced on authorized status views for retries and failures.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<OperationalStatusIndicator>))]
public enum OperationalStatusIndicator
{
    /// <summary>Operation is active and ready for its next authorized step.</summary>
    [EnumMember(Value = "ready")]
    Ready,

    /// <summary>Operation is waiting for backoff, asynchronous execution, or an external acknowledgement.</summary>
    [EnumMember(Value = "waiting")]
    Waiting,

    /// <summary>Evidence, policy, or derived context is stale and requires refresh or rescoring.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>Operation is blocked by authorization, policy, quarantine, or dependency degradation.</summary>
    [EnumMember(Value = "blocked")]
    Blocked,

    /// <summary>Operation reached a terminal state; further work requires a declared linked successor.</summary>
    [EnumMember(Value = "terminal")]
    Terminal,
}
