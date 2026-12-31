namespace Hexalith.ChatBot.Server.Projections;

/// <summary>The native association stream's exact intake and Project references, never its candidate detail.</summary>
internal sealed record AssociationRoutingScope(string IntakeId, IReadOnlySet<string> ProjectIds, long Head, string? CurrentProjectId)
{
    /// <summary>Number of correction generations in the verified association stream.</summary>
    internal int CorrectionCount { get; init; }

    /// <summary>Immutable explanation context extracted from the same verified association stream.</summary>
    internal AssociationStreamExplanationContext? ExplanationContext { get; init; }

    /// <summary>Maximum distinct Projects across every source of routing evidence.</summary>
    internal const int MaximumProjects = 32;
}
