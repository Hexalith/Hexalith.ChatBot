namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Exactly one applied reference or an explicit reason that evidence does not apply.</summary>
/// <param name="Reference">The applied evidence reference, if applicable.</param>
/// <param name="NotApplicableReason">The declared reason for intentionally absent evidence.</param>
internal sealed record SyntheticAtomicEvidence(string? Reference, string? NotApplicableReason);
