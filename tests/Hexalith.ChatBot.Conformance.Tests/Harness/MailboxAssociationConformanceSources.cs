using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Two independently addressed streams for API conformance. This is not a native-storage fixture.</summary>
internal sealed class MailboxAssociationConformanceSources(bool verifyLink = false, Action<AggregateIdentity>? observeRead = null,
    AssociationCandidate? linkedCandidate = null) : IAuthoritativeEventStreamReader
{
    public const string LinkedIntake = "01ARZ3NDEKTSV4RRFFQ69G5FBG";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        observeRead?.Invoke(identity);
        if (verifyLink && identity.Domain == "chatbot" && identity.TenantId == CrossTenantLeakageCorpus.BoundTenant &&
            identity.AggregateId == CrossTenantLeakageCorpus.OwnOperationId)
        {
            DateTimeOffset detected = DateTimeOffset.UtcNow;
            MailboxAssociationCandidatesGenerated linked = new(identity.AggregateId, LinkedIntake, identity.TenantId,
                "protected-mailbox", "protected-conversation", "protected-thread",
                linkedCandidate is null ? [] : [linkedCandidate], [], LifecycleState.NeedsReview, 0,
                AssociationThresholdBand.FailClosed, AssociationScoringOutcome.FailedClosed, [], "policy", "kernel", detected,
                "metadata_only", ComplianceRetentionClassIds.SourceEmailMetadata, 1, "schema", CrossTenantIsolationHarness.CorrelationId);
            StreamReadEvent link = new(1, typeof(MailboxAssociationCandidatesGenerated).FullName!, JsonSerializer.SerializeToUtf8Bytes(linked, JsonOptions),
                "json", 1, CrossTenantIsolationHarness.TaskId, CrossTenantIsolationHarness.CorrelationId, null, detected, CrossTenantIsolationHarness.BoundActorId);
            return Task.FromResult(new AuthoritativeStreamReadResult(new(identity, 1, detected, [link], "test-observation"), null));
        }

        bool own = identity.TenantId == CrossTenantLeakageCorpus.BoundTenant &&
            (identity.AggregateId == CrossTenantLeakageCorpus.OwnOperationId || identity.AggregateId == LinkedIntake);
        bool foreign = identity.TenantId == CrossTenantLeakageCorpus.ForeignTenant &&
            identity.AggregateId == CrossTenantLeakageCorpus.ForeignOperationId;
        if (identity.Domain != "chatbot" || (!own && !foreign))
        {
            return Task.FromResult(new AuthoritativeStreamReadResult(null, "source-unavailable"));
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        MailboxMessageIntakeCaptured captured = new(
            IntakeId: identity.AggregateId,
            ProviderMessageId: "protected-provider-id",
            InternetMessageId: "<protected@customer.example>",
            ConversationId: "protected-conversation",
            ThreadId: "protected-thread",
            MailboxId: "protected-mailbox",
            Sender: new MailboxParticipantIdentity("protected@customer.example", "Protected Name"),
            Recipients: [],
            ReceivedAtUtc: now.AddMinutes(-1),
            SentAtUtc: null,
            CreatedAtUtc: null,
            AttachmentReferences: [],
            SourceTimezone: "UTC",
            SourceContext: "graph-message-v1",
            SourceProvenance: "m365-mailbox-intake",
            DerivationKernelVersion: "mailbox-intake.kernel.v1",
            RedactionState: "metadata_only",
            RetentionClass: ComplianceRetentionClassIds.SourceEmailMetadata,
            SchemaVersion: 1,
            CapturedAtUtc: now);
        StreamReadEvent current = new(
            SequenceNumber: 1,
            typeof(MailboxMessageIntakeCaptured).FullName!,
            Payload: JsonSerializer.SerializeToUtf8Bytes(captured, JsonOptions),
            SerializationFormat: "json",
            MetadataVersion: 1,
            MessageId: CrossTenantIsolationHarness.TaskId,
            CorrelationId: CrossTenantIsolationHarness.CorrelationId,
            CausationId: null,
            Timestamp: now,
            UserId: CrossTenantIsolationHarness.BoundActorId);
        return Task.FromResult(new AuthoritativeStreamReadResult(new(identity, 1, now, [current], "test-observation"), null));
    }
}
