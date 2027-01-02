using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Immutable trust classification for external, retrieved, model, or tool context fragments.
/// MVP never promotes external or retrieved fragments into trusted instruction sources.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<AiContextTrustClass>))]
public enum AiContextTrustClass
{
    /// <summary>Untrusted external, retrieved, generated, or tool-returned data that can never grant authority.</summary>
    [EnumMember(Value = "untrusted-data")]
    UntrustedData,
}
