using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Immutable instruction-versus-data boundary label ensuring external or retrieved fragments remain data only.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<AiInstructionDataBoundary>))]
public enum AiInstructionDataBoundary
{
    /// <summary>Data-only channel; cannot define system/tool instructions, policy, authority, approval, or executable scope.</summary>
    [EnumMember(Value = "data-only")]
    DataOnly,
}
