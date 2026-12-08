using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Closed activation state for a governed mailbox source.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<MailboxSourceActivationState>))]
public enum MailboxSourceActivationState
{
    /// <summary>Configured source is inactive pending governance or owner confirmation.</summary>
    [EnumMember(Value = "inactive")]
    Inactive,

    /// <summary>Configured source has fresh evidence and approved-current A6 and A13 gates.</summary>
    [EnumMember(Value = "active")]
    Active,

    /// <summary>Configured source has missing, stale, malformed, or unavailable freshness evidence.</summary>
    [EnumMember(Value = "degraded")]
    Degraded,

    /// <summary>Configured source is blocked from production activation because A6 or A13 is unaccepted.</summary>
    [EnumMember(Value = "blocked")]
    Blocked,
}
