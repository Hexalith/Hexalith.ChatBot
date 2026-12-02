namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>The owner's lifetime terminal outcome. Only committed outcomes have a sequence and timestamp.</summary>
/// <param name="Tenant">The trusted tenant.</param>
/// <param name="Operation">The operation represented by the outcome.</param>
/// <param name="IdempotencyKey">The lifetime retry identity.</param>
/// <param name="Correlation">The original correlation identity.</param>
/// <param name="Code">The safe outcome code.</param>
/// <param name="Sequence">The owner position on commit, otherwise zero.</param>
/// <param name="CommittedAtUtc">The server UTC commit time, otherwise absent.</param>
internal sealed record SyntheticAtomicTerminalOutcome(
    string Tenant,
    string Operation,
    string IdempotencyKey,
    string Correlation,
    string Code,
    long Sequence = 0,
    DateTimeOffset? CommittedAtUtc = null);
