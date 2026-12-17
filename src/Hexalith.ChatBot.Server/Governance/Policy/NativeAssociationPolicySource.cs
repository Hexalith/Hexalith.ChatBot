using Hexalith.ChatBot.Server.Audit;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;

using Microsoft.Extensions.DependencyInjection;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Uses the authoritative tenant stream to verify absence of an association override.</summary>
/// <param name="reader">The authoritative reader requiring native prefix proof.</param>
/// <param name="clock">The clock used to check the observation freshness.</param>
internal sealed class NativeAssociationPolicySource(
    [FromKeyedServices(NativeAssociationPolicySource.ReaderKey)] IAuthoritativeEventStreamReader reader,
    ISystemClock clock) : IAssociationPolicySource
{
    internal const string ReaderKey = "association-policy-native";

    /// <inheritdoc />
    public async ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken token)
    {
        var identity = new AggregateIdentity(tenantId, "chatbot", TenantPolicySnapshotHistory.AssociationStreamId);
        var result = await reader.ReadAsync(identity, token).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        // The native owner currently returns 503 for never-created aggregates. Its non-native
        // 404 does not distinguish absence from erasure. Only a verified native empty head can
        // establish absence. A nonempty stream needs independently qualified activation and audit.
        return result.IsAuthoritative &&
            result.Stream is { Head: 0, Events.Count: 0, NativeProof: { Erased: false, RetainedFloor: 1 } proof } stream &&
            stream.Identity == identity && NativeSourceProofCodec.IsValid(proof, identity, head: 0, floor: 1) && !string.IsNullOrWhiteSpace(stream.ObservationId) &&
            stream.ObservedAt.Offset == TimeSpan.Zero && stream.ObservedAt <= now &&
            now - stream.ObservedAt < TimeSpan.FromMinutes(1)
            ? AssociationPolicyResolution.Missing
            : default;
    }
}
