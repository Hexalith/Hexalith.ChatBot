using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Freshness state of an authoritative source evidence reference.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<SourceEvidenceFreshness>))]
public enum SourceEvidenceFreshness
{
    /// <summary>Source evidence is current within its authoritative freshness window.</summary>
    [EnumMember(Value = "fresh")]
    Fresh,

    /// <summary>Source evidence is stale pending refresh or correction propagation.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>Source evidence has expired and requires refresh before trust-bearing decisions.</summary>
    [EnumMember(Value = "expired")]
    Expired,
}
