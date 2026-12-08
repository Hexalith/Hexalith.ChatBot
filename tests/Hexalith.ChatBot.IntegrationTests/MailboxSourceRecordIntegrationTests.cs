using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;

using Microsoft.AspNetCore.Http;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>
/// Story 2.2 end-to-end state-store integration tests proving persisted <see cref="IReadModelStore"/> end-state
/// for immutable mailbox source capture, zero Project association on receipt, immutability across derived workflow
/// transitions, legal-hold/redaction projection, and authorized same-tenant inspection.
/// </summary>
public sealed class MailboxSourceRecordIntegrationTests
{
    private const string TenantAlpha = "tenant-alpha";
    private const string TenantBeta = "tenant-beta";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";

    [Fact]
    public async Task CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes()
    {
        DateTimeOffset serverCaptureUtc = new(2026, 12, 8, 12, 30, 0, TimeSpan.Zero);
        FixedClock clock = new(serverCaptureUtc);
        InMemoryReadModelStore readModelStore = new();
        ReadModelProjectConversationProjectionStore conversationStore = new(readModelStore);
        AssociationProjectionHandler projectionHandler = new(
            new InMemoryAssociationProjectionStore(),
            clock,
            conversationStore);

        CaptureMailboxMessageIntake command = GovernedIntakeCommand(legalHoldActive: true, legalHoldRef: "hold-case-42");
        CommandEnvelope envelope = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FB1",
            TenantAlpha,
            "chatbot",
            IntakeId,
            nameof(CaptureMailboxMessageIntake),
            JsonSerializer.SerializeToUtf8Bytes(command, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CorrelationId,
            null,
            "mailbox-ingestion-client",
            null);

        // 1. Aggregate stamps server-UTC CapturedAtUtc and folds write-once MailboxSourceRecord with zero Project association.
        DomainResult captureResult = GovernedOperationAggregate.HandleCaptureMailboxMessageIntakeAt(command, null, envelope, clock);
        captureResult.IsSuccess.ShouldBeTrue();
        MailboxMessageIntakeCaptured captured = captureResult.Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>();
        captured.CapturedAtUtc.ShouldBe(serverCaptureUtc);

        GovernedOperationState state = new();
        state.Apply(captured);
        MailboxSourceRecord initialRecord = state.MailboxSourceRecord.ShouldNotBeNull();
        initialRecord.CapturedAtUtc.ShouldBe(serverCaptureUtc);
        initialRecord.AssociatedProjectId.ShouldBeNull();

        // 2. Translate through PublishedMailboxIntakeEvent -> MailboxIntakeProjectionTranslator -> AssociationProjectionHandler -> ReadModelStore.
        PublishedMailboxIntakeEvent published = new(
            TenantAlpha,
            ChatBotEventStore.DomainName,
            MailboxIntakeProjectionTranslator.IntakeCapturedEventType,
            SequenceNumber: 7,
            CorrelationId,
            captured.IntakeId,
            captured.ProviderMessageId,
            captured.InternetMessageId,
            captured.ConversationId,
            captured.ThreadId,
            captured.MailboxId,
            captured.Sender,
            captured.Recipients,
            captured.ReceivedAtUtc,
            captured.SentAtUtc,
            captured.CreatedAtUtc,
            captured.AttachmentReferences,
            captured.SourceTimezone,
            captured.SourceContext,
            captured.SourceProvenance,
            captured.DerivationKernelVersion,
            captured.RedactionState,
            captured.RetentionClass,
            captured.SchemaVersion,
            captured.Authenticity,
            captured.DelegatedSender,
            captured.ExternalSender,
            captured.CapturedAtUtc,
            captured.ProviderEventId,
            captured.ContentProvenance,
            captured.ConsentBasis,
            captured.DataClassContract,
            captured.IntakeOutcomeState,
            captured.AuthenticityReviewReasonCodes,
            captured.AuthenticityVerdictProvenance);

        MailboxIntakeProjectionNotification notification = MailboxIntakeProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull();
        AssociationProjectionHandler.ProjectionOutcome outcome = await projectionHandler.HandleAsync(
            notification.Captured,
            notification.TenantId,
            notification.SourceVersion,
            notification.CorrelationId,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        // 3. Assert persisted IReadModelStore state-store end-state directly: source email persisted, zero project items created.
        string expectedKey = ProjectConversationSourceEmailView.KeyFor(TenantAlpha, IntakeId);
        readModelStore.Keys.ShouldContain(expectedKey);
        readModelStore.Keys.ShouldNotContain(static key => key.Contains(":project-conversation:project-", StringComparison.Ordinal));

        ProjectConversationSourceEmailView persisted = (await conversationStore
            .ReadSourceEmailAsync(TenantAlpha, IntakeId, TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        persisted.CapturedAtUtc.ShouldBe(serverCaptureUtc);
        persisted.ProviderEventId.ShouldBe("graph-event-001");
        persisted.ContentProvenance.ShouldNotBeNull();
        persisted.ContentProvenance.ContentMediaType.ShouldBe("text/html");
        persisted.ConsentBasis.ShouldNotBeNull();
        persisted.DataClassContract.ShouldNotBeNull();
        persisted.DataClassContract.LegalHoldActive.ShouldBeTrue();

        // 4. Derived workflow transitions (rejected / retry / quarantine) never mutate the write-once MailboxSourceRecord.
        state.Apply(new MailboxEmailAssociationRejected(
            "01ARZ3NDEKTSV4RRFFQ69G5FC1",
            IntakeId,
            TenantAlpha,
            "actor-reviewer",
            "human",
            "controlled-mailbox-001",
            "graph-conversation-001",
            "graph-thread-001",
            AssociationDecisionKind.Reject,
            [],
            [],
            0.25,
            AssociationThresholdBand.Ambiguous,
            [AssociationReasonCode.NoAuthorizedCandidate],
            "v1",
            "kernel.v1",
            serverCaptureUtc,
            serverCaptureUtc.AddMinutes(1),
            "m365-mailbox-intake",
            "metadata_only",
            ComplianceRetentionClassIds.SourceEmailMetadata,
            8,
            "v1",
            CorrelationId,
            "ui",
            null,
            "metadata_only",
            "policy-v1"));
        state.Apply(new WorkflowRetryRequested(
            "01ARZ3NDEKTSV4RRFFQ69G5FC2",
            "01ARZ3NDEKTSV4RRFFQ69G5FC3",
            "message-intake",
            "graph_throttled",
            8,
            "retry-rationale"));
        state.MailboxSourceRecord.ShouldBe(initialRecord);

        // 5. Authorized same-tenant query over the persisted IReadModelStore returns intact provenance under legal hold.
        AllowingOwnerAuthorityProvider ownerAuthority = new(clock);
        MailboxSourceRecordQueryHandler handler = new(
            ResolverFor(TenantAlpha, "actor-alpha"),
            new ChatBotRequestAuthorizer(new ChatBotAuthorityCatalog(), ownerAuthority, clock, new ServiceClientGrantProjectionCache(clock)),
            conversationStore);

        QueryEnvelope query = new(
            TenantAlpha,
            ChatBotReadQueryTypes.Domain,
            IntakeId,
            ChatBotReadQueryTypes.MailboxSourceRecord,
            JsonSerializer.SerializeToUtf8Bytes(new MailboxSourceRecordQuery(IntakeId), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CorrelationId,
            "actor-alpha");

        QueryResult result = await handler.ExecuteAsync(query, TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Success.ShouldBeTrue();
        string json = Encoding.UTF8.GetString(result.PayloadBytes.ShouldNotBeNull());
        json.ShouldNotContain("@", Case.Sensitive);
        MailboxSourceRecordResponse response = JsonSerializer.Deserialize<MailboxSourceRecordResponse>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
        response.IntakeId.ShouldBe(IntakeId);
        response.CapturedAtUtc.ShouldBe(serverCaptureUtc);
        response.ProviderEventId.ShouldBe("graph-event-001");
        response.LegalHoldActive.ShouldBeTrue();
        response.LegalHoldRef.ShouldBe("hold-case-42");
        response.IsTombstoned.ShouldBeFalse();
        response.RecipientCount.ShouldBe(1);
        response.AttachmentCount.ShouldBe(1);

        // 6. Cross-tenant inspection fails closed with SafeNotFound.
        MailboxSourceRecordQueryHandler foreignHandler = new(
            ResolverFor(TenantBeta, "actor-beta"),
            new ChatBotRequestAuthorizer(new ChatBotAuthorityCatalog(), ownerAuthority, clock, new ServiceClientGrantProjectionCache(clock)),
            conversationStore);
        QueryEnvelope foreignQuery = new(
            TenantBeta,
            ChatBotReadQueryTypes.Domain,
            IntakeId,
            ChatBotReadQueryTypes.MailboxSourceRecord,
            JsonSerializer.SerializeToUtf8Bytes(new MailboxSourceRecordQuery(IntakeId), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CorrelationId,
            "actor-beta");

        QueryResult foreignResult = await foreignHandler.ExecuteAsync(foreignQuery, TestContext.Current.CancellationToken).ConfigureAwait(true);
        foreignResult.Success.ShouldBeFalse();
        foreignResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    private static ChatBotRequestContextResolver ResolverFor(string tenant, string subject)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("sub", subject),
            new Claim("eventstore:tenant", tenant),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, "human"),
        ], "synthetic-authenticated"));
        return new ChatBotRequestContextResolver(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } });
    }

    private static CaptureMailboxMessageIntake GovernedIntakeCommand(bool legalHoldActive, string? legalHoldRef)
        => new(
            IntakeId,
            new MailboxMessageSourceIdentity(
                "graph-message-001",
                "<message-001@example.test>",
                "graph-conversation-001",
                "graph-thread-001",
                "controlled-mailbox-001",
                new MailboxParticipantIdentity("sender@example.test", "Sender"),
                new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 8, 11, 59, 0, TimeSpan.Zero),
                null,
                "UTC",
                "graph-message-v1",
                1,
                DelegatedSender: null,
                ExternalSender: new MailboxExternalSenderPosture(
                    ExternalSender: true,
                    MailboxPartyResolutionState.ResolvedExternal,
                    "party:ext-01",
                    ["external-sender:true"]),
                ProviderEventId: "graph-event-001",
                ContentProvenance: new MailboxContentProvenance(
                    SubjectPresent: true,
                    SubjectDigestSha256: "sha256:1111222233334444",
                    ContentPresent: true,
                    ContentMediaType: "text/html",
                    ContentDigestSha256: "sha256:5555666677778888",
                    ContentByteLength: 1024,
                    ProvenanceVersion: MailboxContentProvenance.CurrentProvenanceVersion)),
            [new MailboxRecipientIdentity("project@example.test", "Project", "to")],
            [new MailboxAttachmentReference("attachment-001", "evidence.pdf", "application/pdf", 1024)],
            Authenticity: new MailboxAuthenticityMetadata(
                new MailboxAuthenticationResultSnapshot(
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Pass,
                    null,
                    [new MailboxSelectedHeaderSnapshot("Authentication-Results", 0, MailboxHeaderValueState.Supplied)]),
                new MailboxHeaderInspectionSnapshot(
                    [new MailboxSelectedHeaderSnapshot("Received", 0, MailboxHeaderValueState.Supplied)],
                    [new MailboxSelectedHeaderSnapshot("Authentication-Results", 0, MailboxHeaderValueState.Supplied)],
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.NotSupplied,
                    MailboxHeaderValueState.NotSupplied,
                    MailboxHeaderValueState.NotSupplied,
                    []),
                new MailboxAuthenticityStrictnessPolicySnapshot(
                    MailboxAuthenticityStrictness.Strict,
                    "authenticity-policy-v1",
                    "strict-default")),
            ConsentBasis: new MailboxIntakeConsentBasisSnapshot(
                [ConsentSubjectKinds.ExternalParticipant, ConsentSubjectKinds.RetainedContent, ConsentSubjectKinds.Attachment],
                ConsentLawfulBases.LegitimateInterests,
                "mailbox-intake-preservation",
                "consent-policy-v1",
                ComplianceRetentionClassIds.SourceEmailMetadata,
                "sha256:consentref001",
                ConsentRecordStatuses.Active,
                "consent-record-001"),
            DataClassContract: new MailboxSourceDataClassContract(
                MailboxSourceDataClassContract.CurrentContractVersion,
                DataClassInventoryCatalog.Published.Version,
                MailboxSourceDataClassContract.ApprovedCurrentStatus,
                "a6-approval-001",
                ComplianceRetentionClassIds.SourceEmailMetadata,
                ComplianceRetentionClassIds.Attachments,
                ComplianceRetentionClassIds.EvidenceSnapshots,
                ComplianceRetentionClassIds.SourceEmailMetadata,
                365,
                legalHoldActive,
                legalHoldRef,
                DataClassRedactionSensitivities.Restricted,
                DataClassDeletionBehaviors.KeyShred,
                DataClassExportEligibilities.RedactedExport,
                "surviving-metadata:audit-tombstone-v1",
                "tenant-partition:server-bound-v1"));

    private sealed class FixedClock(DateTimeOffset utcNow) : ISystemClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class AllowingOwnerAuthorityProvider(ISystemClock clock) : IChatBotOwnerAuthorityProvider
    {
        public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(
            ChatBotOwnerAuthorityRequest request,
            CancellationToken cancellationToken)
        {
            DateTimeOffset now = clock.UtcNow;
            return ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(
                new ChatBotOwnerAuthorityEvidence(request, "synthetic-evidence", "v1", now, now, now.AddMinutes(5), true, false, null));
        }
    }

    private sealed class InMemoryReadModelStore : IReadModelStore
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Keys => _values.Keys.ToArray();

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_values.TryGetValue(key, out object? value)
                ? new ReadModelEntry<TValue>((TValue)value, _versions[key].ToString(System.Globalization.CultureInfo.InvariantCulture))
                : new ReadModelEntry<TValue>(null, null));
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            _values[key] = value;
            _versions[key] = _versions.GetValueOrDefault(key) + 1;
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = _versions.TryGetValue(key, out long version)
                ? version.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;
            if (!string.Equals(current, etag, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            _values[key] = value;
            _versions[key] = version + 1;
            return Task.FromResult(true);
        }
    }
}
