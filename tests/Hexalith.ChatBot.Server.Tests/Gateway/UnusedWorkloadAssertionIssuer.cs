using Hexalith.EventStore.ServiceDefaults.Authentication;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Rejects assertion issuance in routing tests that never send bound commands.</summary>
internal sealed class UnusedWorkloadAssertionIssuer : IWorkloadAssertionIssuer
{
    /// <inheritdoc />
    public bool CanBindResources => false;

    /// <inheritdoc />
    public ValueTask<string?> IssueAsync(WorkloadAssertionRequest request, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("Routing-only requests do not issue workload assertions.");
}
