using System.Runtime.Serialization;
using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Serialization;

namespace Hexalith.ChatBot.Contracts.Enums;

/// <summary>
/// Provenance posture distinguishing verified live AI invocations from A5-blocked or non-production fixture records.
/// </summary>
[JsonConverter(typeof(JsonEnumMemberStringConverter<AiInvocationOrigin>))]
public enum AiInvocationOrigin
{
    /// <summary>Produced by a live production AI invocation backed by an approved-current A5 gate.</summary>
    [EnumMember(Value = "live-production")]
    LiveProduction,

    /// <summary>Live AI provider invocation is blocked because the A5 gate is not approved-current.</summary>
    [EnumMember(Value = "a5-blocked")]
    A5Blocked,

    /// <summary>Produced by a non-production conformance or evaluation fixture; never a live invocation.</summary>
    [EnumMember(Value = "conformance-fixture")]
    ConformanceFixture,
}
