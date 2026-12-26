namespace Hexalith.ChatBot.Server.Audit;

/// <summary>
/// Reconstructed cross-operation recovery lineage stitched strictly from canonical audit envelopes
/// and their immutable predecessor/successor evidence references (Story 2.13 AC8).
/// </summary>
/// <param name="IsValid">True when every step reconstructed cleanly and no terminal record was reopened in place.</param>
/// <param name="FailureReason">Failure code when reconstruction or immutability verification failed; otherwise <see langword="null"/>.</param>
/// <param name="Steps">Ordered reconstructed operation states along the lineage.</param>
/// <param name="Links">Immutable directed <c>(PredecessorId, SuccessorId)</c> edges observed in audit evidence.</param>
/// <param name="TerminalImmutabilityPreserved">True when no closed terminal resource had a subsequent reopening mutation.</param>
internal sealed record ReconstructedOperationLineage(
    bool IsValid,
    string? FailureReason,
    IReadOnlyList<ReconstructedOperationState> Steps,
    IReadOnlyList<(string PredecessorId, string SuccessorId)> Links,
    bool TerminalImmutabilityPreserved);
