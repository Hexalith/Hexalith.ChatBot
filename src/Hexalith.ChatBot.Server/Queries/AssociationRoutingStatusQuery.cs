using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Server.Queries;

internal sealed record AssociationRoutingStatusQuery(
    string AssociationId,
    string? TaskId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IntakeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectId = null);
