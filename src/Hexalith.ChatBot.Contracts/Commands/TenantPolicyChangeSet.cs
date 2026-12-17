using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TenantPolicyChangeSet(
    IReadOnlyList<TenantPolicyValue> Values);
