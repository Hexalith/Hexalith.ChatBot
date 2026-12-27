using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Visibility and freshness state for participant display metadata resolved through an authorized owner-context read.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<ParticipantDisplayState>))]
public enum ParticipantDisplayState
{
    /// <summary>Authorized fresh owner-context display label is available.</summary>
    [EnumMember(Value = "available")]
    Available,

    /// <summary>Display label is omitted and a safe stable Party ID fallback is shown.</summary>
    [EnumMember(Value = "stable-id-fallback")]
    StableIdFallback,

    /// <summary>Owner-context display metadata is stale and cannot authorize a trust-bearing action.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>Participant display metadata is temporarily unavailable or unresolved.</summary>
    [EnumMember(Value = "unavailable")]
    Unavailable,

    /// <summary>One or more participant identity fields are redacted for the current viewer.</summary>
    [EnumMember(Value = "redacted")]
    Redacted,

    /// <summary>The viewer is no longer authorized to view participant details.</summary>
    [EnumMember(Value = "unauthorized")]
    Unauthorized,
}
