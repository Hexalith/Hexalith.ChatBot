namespace Hexalith.ChatBot.Server.Projections;

/// <summary>The native association stream's exact intake and Project references, never its candidate detail.</summary>
internal sealed record AssociationRoutingScope(string IntakeId, IReadOnlySet<string> ProjectIds, long Head, string? CurrentProjectId);
