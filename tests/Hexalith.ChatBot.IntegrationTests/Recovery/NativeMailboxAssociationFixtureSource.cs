using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

internal sealed class NativeMailboxAssociationFixtureSource(DaprReadModelStore store, MailboxAssociationProjectionBinding binding, string intakeId) : IAuthoritativeEventStreamReader
{
    private const string SourceKey = "fixture-source-prefix";
    public Task SeedAsync(ProjectionEventDto[] events, CancellationToken token) => store.SaveAsync(binding.StoreName, SourceKey, events, token);
    public Task<ReadModelEntry<ProjectionEventDto[]>> ReadPersistedAsync(CancellationToken token) => store.GetAsync<ProjectionEventDto[]>(binding.StoreName, SourceKey, token);
    public async Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
    {
        if (identity.TenantId != binding.TenantId || identity.Domain != MailboxAssociationProjectionBinding.Domain || identity.AggregateId != intakeId)
        {
            return new(null, "source-unverified");
        }

        ProjectionEventDto[] events = (await ReadPersistedAsync(cancellationToken).ConfigureAwait(false)).Value.ShouldNotBeNull();
        return new(new(identity, events.Length, events[0].Timestamp, [.. events.Select(item => new StreamReadEvent(item.SequenceNumber, item.EventTypeName,
            item.Payload, item.SerializationFormat, 1, item.MessageId!, item.CorrelationId, null, item.Timestamp, null))], "fixture"), null);
    }
}
