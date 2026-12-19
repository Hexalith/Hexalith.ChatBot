namespace Hexalith.ChatBot.Server.Queries;

internal sealed record AssociationRoutingStatusQuery(string AssociationId, string? TaskId, string? IntakeId = null);
