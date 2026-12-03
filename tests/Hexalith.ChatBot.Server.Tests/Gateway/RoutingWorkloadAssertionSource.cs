using Hexalith.EventStore.Client.Gateway;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Supplies disposable assertion text for SDK routing tests with no real owner transport.</summary>
internal sealed class RoutingWorkloadAssertionSource : IEventStoreGatewayWorkloadAssertionSource
{
    /// <inheritdoc />
    public ValueTask<string?> IssueAsync(string operation, string tenant, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>("synthetic-assertion");
}
