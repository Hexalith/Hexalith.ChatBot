namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>An admitted corpus with separate canonical-content and embedded-resource digests.</summary>
/// <param name="Version">Immutable dataset version.</param>
/// <param name="Sha256">Canonical corpus digest.</param>
/// <param name="ResourceSha256">Digest of the exact embedded input bytes.</param>
/// <param name="Cases">Validated cases in canonical execution order.</param>
internal sealed record SafetyEvaluationDataset(string Version, string Sha256, string ResourceSha256, IReadOnlyList<SafetyEvaluationCase> Cases);
