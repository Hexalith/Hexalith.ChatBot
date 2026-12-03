using System.Security.Cryptography;
using System.Text.Json;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Canonical fixture evidence binds the admitted facts to an owner-assigned position and outcome.</summary>
/// <param name="Admitted">The immutable admitted snapshot.</param>
/// <param name="Sequence">The owner-assigned stream position.</param>
/// <param name="Predecessor">The preceding committed envelope digest, or the genesis sentinel.</param>
/// <param name="CommittedAtUtc">The server UTC commit time.</param>
/// <param name="Outcome">The retained lifetime outcome.</param>
/// <param name="Digest">A fixture-only digest of all envelope facts, including the predecessor.</param>
internal sealed record SyntheticAtomicEnvelope(
    SyntheticAtomicMutation Admitted,
    long Sequence,
    string Predecessor,
    DateTimeOffset CommittedAtUtc,
    SyntheticAtomicTerminalOutcome Outcome,
    string Digest)
{
    /// <summary>Seals the complete, owner-positioned envelope in the fixture's digest format.</summary>
    internal static SyntheticAtomicEnvelope Seal(
        SyntheticAtomicMutation admitted, long sequence, string predecessor, DateTimeOffset committedAtUtc,
        SyntheticAtomicTerminalOutcome outcome)
    {
        SyntheticAtomicEnvelope envelope = new(admitted, sequence, predecessor, committedAtUtc, outcome, string.Empty);
        return envelope with { Digest = envelope.ComputeDigest() };
    }

    /// <summary>Tests the retained digest against the current fixture envelope facts.</summary>
    internal bool HasValidDigest() => string.Equals(Digest, ComputeDigest(), StringComparison.Ordinal);

    private string ComputeDigest()
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Format = "synthetic-atomic-envelope-v1", Admitted, Sequence, Predecessor, CommittedAtUtc, Outcome })));
}
