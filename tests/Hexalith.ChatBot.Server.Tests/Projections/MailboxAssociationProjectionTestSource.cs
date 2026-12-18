using System.Text.Json;

using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.Extensions.DependencyInjection;

namespace Hexalith.ChatBot.Server.Tests.Projections;

internal sealed class MailboxAssociationProjectionTestSource(ProjectionEventDto[] events, Action? observeRead = null,
    (string AssociationId, ProjectionEventDto Created)? association = null) : IAuthoritativeEventStreamReader
{
    public bool Unverified { get; set; }

    private ProjectionEventDto[] _later = [];

    internal void SetAssociationEvent(string associationId, ProjectionEventDto created, params ProjectionEventDto[] later)
    {
        association = (associationId, created);
        _later = later;
    }

    public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
    {
        observeRead?.Invoke();
        if (Unverified || identity.TenantId != MailboxAssociationProjectionTests.Tenant || identity.Domain != "chatbot")
        {
            return Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unverified"));
        }

        ProjectionEventDto[]? stream = identity.AggregateId == MailboxAssociationProjectionTests.Intake ? events
            : association is { } known && identity.AggregateId == known.AssociationId ? [known.Created, .. _later] : null;
        return Task.FromResult<AuthoritativeStreamReadResult>(stream is null ? new(null, "source-unverified") : new(
            new(identity, stream.Length, stream[0].Timestamp, [.. stream.Select(item => new StreamReadEvent(item.SequenceNumber,
                item.EventTypeName, item.Payload, item.SerializationFormat, 1, item.MessageId!, item.CorrelationId, null, item.Timestamp, null))],
                "fixture"), null));
    }

    internal static void RegisterCurrent(IServiceCollection services, AssociationCandidateView? association = null)
    {
        const string tenant = MailboxAssociationProjectionTests.Tenant;
        const string intake = MailboxAssociationProjectionTests.Intake;
        var binding = new MailboxAssociationProjectionBinding(tenant, $"mailbox-association-{tenant}");
        ProjectionEventDto[] events = MailboxAssociationProjectionTests.Events();
        (string, ProjectionEventDto)? link = null;
        if (association is not null)
        {
            var created = new MailboxAssociationCandidatesGenerated(association.AssociationId, intake, tenant,
                association.SourceMailboxId, association.SourceConversationId, association.SourceThreadId, association.Candidates, association.Exclusions,
                association.LifecycleState, association.ConfidenceScore, association.ThresholdBand, association.Outcome, [],
                association.ThresholdPolicyVersion, association.DerivationKernelVersion, association.DetectedAt, association.RedactionState,
                association.RetentionClass, 1, association.SchemaVersion, association.CorrelationId);
            link = (association.AssociationId, events[0] with
            {
                EventTypeName = typeof(MailboxAssociationCandidatesGenerated).FullName!,
                Payload = JsonSerializer.SerializeToUtf8Bytes(created, JsonSerializerOptions.Web),
            });
        }

        services.AddSingleton(binding);
        services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey,
            new MailboxAssociationProjectionTestSource(events, association: link));
        services.AddSingleton<IReadModelStore>(new MailboxAssociationProjectionTestStore(binding)
        {
            Entry = new(MailboxAssociationContextFold.Normalize(tenant, intake, events[1]), "current-fixture"),
        });
    }
}
