using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MailboxRoutingRule(
    string RoutingRuleId,
    MailboxRoutingRuleKind Kind,
    string SourceContext,
    string TargetRef,
    [property: JsonRequired] int Priority,
    string ReasonCode);
