namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Canonical fixture evidence binds the admitted facts to an owner-assigned position and outcome.</summary>
/// <param name="Admitted">The immutable admitted snapshot.</param>
/// <param name="Sequence">The owner-assigned stream position.</param>
/// <param name="Predecessor">The owner-bound predecessor.</param>
/// <param name="CommittedAtUtc">The server UTC commit time.</param>
/// <param name="Outcome">The retained lifetime outcome.</param>
internal sealed record SyntheticAtomicEnvelope(
    SyntheticAtomicMutation Admitted,
    long Sequence,
    string Predecessor,
    DateTimeOffset CommittedAtUtc,
    SyntheticAtomicTerminalOutcome Outcome);
