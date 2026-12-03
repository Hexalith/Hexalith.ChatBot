namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>A fixture stream event stamped with the owner's fenced position.</summary>
/// <param name="Tenant">The owner tenant.</param>
/// <param name="Resource">The owner resource.</param>
/// <param name="Operation">The operation that produced the event.</param>
/// <param name="From">The prior state.</param>
/// <param name="To">The new state.</param>
/// <param name="Sequence">The owner-assigned stream position.</param>
/// <param name="Predecessor">The preceding committed envelope digest, or the genesis sentinel.</param>
internal sealed record SyntheticAtomicEvent(
    string Tenant, string Resource, string Operation, string From, string To, long Sequence, string Predecessor);
