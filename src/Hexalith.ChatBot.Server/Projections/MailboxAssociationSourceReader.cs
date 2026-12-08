using System.Text.Json;

using Hexalith.ChatBot.Server.Association;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Reads exact committed stream facts using the EventStore native-proof reader, never a read-model copy.</summary>
internal sealed class MailboxAssociationSourceReader(
    [FromKeyedServices(MailboxAssociationSourceReader.ReaderKey)] IAuthoritativeEventStreamReader source)
{
    /// <summary>The registered native-proof stream reader.</summary>
    public const string ReaderKey = "mailbox-association-native";

    /// <summary>Returns the normalized first capture of the verified stream, never the head sequence.</summary>
    public async Task<MailboxAssociationContextView?> ReadCaptureAsync(
        string tenantId, string intakeId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId)) { return null; }
        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        return FirstCapture(stream, tenantId, intakeId);
    }

    /// <summary>Checks every supplied capture in one committed read and independently selects the immutable first capture.</summary>
    public async Task<(MailboxAssociationContextView? Capture, bool ConflictingDelivery)> VerifyDeliveryAsync(
        string tenantId, string intakeId, IReadOnlyList<ProjectionEventDto> deliveries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deliveries);
        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, intakeId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return default; }
        foreach (ProjectionEventDto delivery in deliveries)
        {
            if (delivery.SequenceNumber <= 0 || delivery.SequenceNumber > stream.Head ||
                !SameEvent(stream.Events[(int)delivery.SequenceNumber - 1], delivery))
            {
                return (null, true);
            }
        }

        return (FirstCapture(stream, tenantId, intakeId), false);
    }

    /// <summary>Matches the SDK's exact raw delivery fingerprint and metadata against the committed event.</summary>
    public async Task<(MailboxAssociationContextView? Capture, bool ConflictingDelivery)> VerifyDeliveryAsync(
        EventStoreDomainEventContext delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        AuthoritativeEventStream? stream = await ReadExactAsync(delivery.TenantId, delivery.AggregateId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return default; }
        if (delivery.SequenceNumber <= 0 || delivery.SequenceNumber > stream.Head) { return (null, true); }

        StreamReadEvent committed = stream.Events[(int)delivery.SequenceNumber - 1];
        if (committed.EventTypeName != delivery.EventType || committed.SerializationFormat != "json" || committed.MessageId != delivery.MessageId ||
            committed.Timestamp != delivery.Timestamp || (committed.CorrelationId ?? string.Empty) != delivery.CorrelationId ||
            EventStorePayloadFingerprint.Compute(committed.Payload) != delivery.PayloadFingerprint)
        {
            return (null, true);
        }

        return (FirstCapture(stream, delivery.TenantId, delivery.AggregateId), false);
    }

    private static MailboxAssociationContextView? FirstCapture(AuthoritativeEventStream? stream, string tenantId, string intakeId)
    {
        StreamReadEvent? capture = stream?.Events.FirstOrDefault(static item => MailboxAssociationContextFold.IsCapture(item.EventTypeName));
        return capture is null ? null : MailboxAssociationContextFold.Normalize(tenantId, intakeId, ToProjectionEvent(capture));
    }

    /// <summary>Proves the rebuild prefix is the exact current EventStore event set before projecting any content.</summary>
    public async Task<bool> IsExactReplayAsync(ProjectionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        AuthoritativeEventStream? stream = await ReadExactAsync(request.TenantId, request.AggregateId, cancellationToken).ConfigureAwait(false);
        return stream is not null && stream.Head == request.RebuildSourceHeadSequence &&
            stream.Events.Count == request.Events.Length && stream.Events.Zip(request.Events).All(static pair => SameEvent(pair.First, pair.Second));
    }

    /// <summary>Checks an exact association-to-intake link in canonical events rather than trusting a pointer in a view.</summary>
    public async Task<bool> IsAssociationLinkedAsync(string tenantId, string associationId, string intakeId, CancellationToken cancellationToken)
    {
        if (!MailboxAssociationProjectionBinding.IsIntakeId(intakeId) || !MailboxAssociationProjectionBinding.IsIntakeId(associationId) || associationId == intakeId)
        {
            return false;
        }

        AuthoritativeEventStream? stream = await ReadExactAsync(tenantId, associationId, cancellationToken).ConfigureAwait(false);
        if (stream is null) { return false; }
        // Check the original committed association creation/evidence event. Corrections can replace targets,
        // but cannot change the mailbox intake on this stream.
        foreach (StreamReadEvent item in stream.Events)
        {
            if (item.SerializationFormat != "json") { continue; }
            if (MailboxAssociationContextFold.ExactType(item.EventTypeName, typeof(MailboxAssociationCandidatesGenerated).FullName!))
            {
                MailboxAssociationCandidatesGenerated? link = JsonSerializer.Deserialize<MailboxAssociationCandidatesGenerated>(item.Payload, JsonSerializerOptions.Web);
                return link is not null && link.TenantId == tenantId && link.AssociationId == associationId && link.IntakeId == intakeId;
            }

            if (MailboxAssociationContextFold.ExactType(item.EventTypeName, typeof(MailboxEmailAssociatedToProject).FullName!))
            {
                MailboxEmailAssociatedToProject? link = JsonSerializer.Deserialize<MailboxEmailAssociatedToProject>(item.Payload, JsonSerializerOptions.Web);
                return link is not null && link.TenantId == tenantId && link.AssociationId == associationId && link.IntakeId == intakeId;
            }
        }

        return false;
    }

    private async Task<AuthoritativeEventStream?> ReadExactAsync(string tenantId, string aggregateId, CancellationToken cancellationToken)
    {
        var identity = new AggregateIdentity(tenantId, MailboxAssociationProjectionBinding.Domain, aggregateId);
        if (identity.TenantId != tenantId || tenantId == "system") { return null; }
        AuthoritativeStreamReadResult result = await source.ReadAsync(identity, cancellationToken).ConfigureAwait(false);
        return result.IsAuthoritative && result.Stream is { } stream && stream.Identity == identity &&
            stream.Head == stream.Events.Count && !stream.Events.Where(static (item, index) => item.SequenceNumber != index + 1L).Any() ? stream : null;
    }

    private static ProjectionEventDto ToProjectionEvent(StreamReadEvent item)
        => new(item.EventTypeName, item.Payload, item.SerializationFormat, item.SequenceNumber, item.Timestamp,
            item.CorrelationId ?? string.Empty, item.MessageId);

    private static bool SameEvent(StreamReadEvent source, ProjectionEventDto delivery)
        => source.SequenceNumber == delivery.SequenceNumber && source.MessageId == delivery.MessageId &&
            source.EventTypeName.Split(',', 2)[0] == delivery.EventTypeName.Split(',', 2)[0] &&
            source.SerializationFormat == delivery.SerializationFormat && source.Timestamp == delivery.Timestamp &&
            (source.CorrelationId ?? string.Empty) == delivery.CorrelationId && source.Payload.AsSpan().SequenceEqual(delivery.Payload);
}
