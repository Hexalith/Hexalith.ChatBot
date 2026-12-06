namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>A separately pinned, append-only corpus history entry.</summary>
/// <param name="Version">Immutable version number.</param>
/// <param name="Sha256">Canonical corpus digest.</param>
/// <param name="PreviousSha256">Prior canonical corpus digest, absent for v1.</param>
/// <param name="Rationale">Reviewed reason for the new version.</param>
internal sealed record SafetyEvaluationDatasetVersion(int Version, string Sha256, string? PreviousSha256, string Rationale);
