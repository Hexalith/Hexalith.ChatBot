using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Visibility and redaction state of associated email source content on the project conversation surface.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<EmailSourceContentState>))]
public enum EmailSourceContentState
{
    /// <summary>Permitted sanitized source content is available for the authorized viewer.</summary>
    [EnumMember(Value = "available")]
    Available,

    /// <summary>Only metadata-only provenance is exposed without source body text.</summary>
    [EnumMember(Value = "metadata-only")]
    MetadataOnly,

    /// <summary>Source content or metadata has been redacted by policy or viewer authority.</summary>
    [EnumMember(Value = "redacted")]
    Redacted,

    /// <summary>Source record is retained only for compliance audit and not exposed in conversation.</summary>
    [EnumMember(Value = "audit-only")]
    AuditOnly,

    /// <summary>Source evidence or association context is stale pending propagation or refresh.</summary>
    [EnumMember(Value = "stale")]
    Stale,

    /// <summary>Source content is currently unavailable from the backing source.</summary>
    [EnumMember(Value = "unavailable")]
    Unavailable,

    /// <summary>The current viewer is not authorized to inspect source content details.</summary>
    [EnumMember(Value = "unauthorized")]
    Unauthorized,
}
