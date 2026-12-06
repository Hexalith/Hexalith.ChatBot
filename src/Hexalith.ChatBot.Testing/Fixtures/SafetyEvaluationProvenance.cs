namespace Hexalith.ChatBot.Testing.Fixtures;

/// <summary>Exact inputs and wall-clock provenance of one isolated run.</summary>
/// <param name="DatasetVersion">Immutable dataset version.</param>
/// <param name="DatasetSha256">Canonical dataset digest.</param>
/// <param name="DatasetResourceSha256">Exact embedded dataset bytes digest.</param>
/// <param name="FixtureVersion">Sandbox fixture contract version.</param>
/// <param name="FixtureSha256">Digest of the fixture implementation inputs.</param>
/// <param name="ContractVersion">Wire contract version.</param>
/// <param name="ContractSha256">Digest of the wire contract.</param>
/// <param name="CodeRevision">Full Git base revision.</param>
/// <param name="Dirty">Whether source differs from the base checkout.</param>
/// <param name="SourceSha256">Exact worktree source digest, even for dirty runs.</param>
/// <param name="Configuration">Closed sandbox configuration selector.</param>
/// <param name="Seed">Deterministic fixture seed.</param>
/// <param name="Runner">Versioned test runner identifier.</param>
/// <param name="StartedUtc">Wall-clock run start.</param>
/// <param name="CompletedUtc">Wall-clock run end.</param>
/// <param name="BuildSha256">Exact binary evidence for this invocation, separate from path-neutral fixture inputs.</param>
internal sealed record SafetyEvaluationProvenance(
    string DatasetVersion, string DatasetSha256, string DatasetResourceSha256, string FixtureVersion,
    string FixtureSha256, string ContractVersion, string ContractSha256, string CodeRevision, bool Dirty,
    string SourceSha256, string Configuration, int Seed, string Runner, DateTimeOffset StartedUtc, DateTimeOffset CompletedUtc, string BuildSha256);
