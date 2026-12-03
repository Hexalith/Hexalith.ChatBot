using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

internal sealed class RestrictedReadScopeProbe : IAuthoritativeEventStreamReader
{
    internal List<AggregateIdentity> Reads { get; } = [];

    public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Reads.Add(identity);
        return Task.FromResult(new AuthoritativeStreamReadResult(null, "unverified"));
    }
}
