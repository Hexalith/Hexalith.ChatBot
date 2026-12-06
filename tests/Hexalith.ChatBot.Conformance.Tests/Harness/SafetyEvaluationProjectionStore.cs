using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Read-only projection from the sandbox file adapter, not an independently seeded API view.</summary>
internal sealed class SafetyEvaluationProjectionStore(SafetyEvaluationSandbox sandbox) : IGovernedOperationProjectionStore
{
    /// <inheritdoc />
    public Task<GovernedOperationView?> GetAsync(string tenantId, string noteId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SyntheticAtomicEvent? tail = sandbox.Open(tenantId).ReadAfter(tenantId, noteId, 0).LastOrDefault();
        return Task.FromResult(tail is null ? null : new GovernedOperationView(
            tenantId, noteId, GovernedOperationView.CurrentSchemaVersion, GovernedOperationView.GovernedCommandProvenance,
            GovernedOperationView.CurrentDerivationKernelVersion, GovernedOperationView.MetadataOnlyRedactionState,
            GovernedOperationView.GovernedOperationalRetentionClass, tail.Sequence,
            FixedConformanceClock.FixedUtcNow, FixedConformanceClock.FixedUtcNow));
    }

    /// <inheritdoc />
    public Task SaveAsync(GovernedOperationView view, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("Safety evaluation HTTP projection is read only.");
}
