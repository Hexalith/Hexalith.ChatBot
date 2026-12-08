using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Conformance.Tests.Harness;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests;

/// <summary>
/// Story 2.2 (R2/R10/NFR2/NFR42) no-leak proof against the real <see cref="MailboxSourceRecordQueryHandler"/>
/// with populated <c>InternetMessageId</c>, <c>Authenticity</c>, <c>DelegatedSender</c>, <c>ContentProvenance</c>,
/// <c>ConsentBasis</c>, and <c>DataClassContract</c>.
/// </summary>
public sealed class MailboxSourceRecordLeakageScanTests
{
    [Fact]
    public async Task RealMailboxSourceRecordQueryHandlerResponseShouldContainNoAtOrCrossTenantSentinels()
    {
        const string intakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        const string ownerTenant = "tenant-mailbox-owner";
        const string foreignTenant = "tenant-beta";
        FixedClock clock = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        InMemoryProjectConversationProjectionStore store = new();

        MailboxMessageIntakeCaptured ownCaptured = new(
            IntakeId: intakeId,
            ProviderMessageId: "graph-msg-owner-001",
            InternetMessageId: "<sensitive-id-001@owner-domain.example>",
            ConversationId: "graph-conv-owner-001",
            ThreadId: "graph-thread-owner-001",
            MailboxId: "controlled-mailbox-owner-001",
            Sender: new MailboxParticipantIdentity("delegate.person@owner-domain.example", "Delegate Person"),
            Recipients: [new MailboxRecipientIdentity("recipient.person@owner-domain.example", "Recipient Person", "to")],
            ReceivedAtUtc: new DateTimeOffset(2026, 12, 8, 11, 55, 0, TimeSpan.Zero),
            SentAtUtc: new DateTimeOffset(2026, 12, 8, 11, 54, 0, TimeSpan.Zero),
            CreatedAtUtc: new DateTimeOffset(2026, 12, 8, 11, 53, 0, TimeSpan.Zero),
            AttachmentReferences: [new MailboxAttachmentReference("att-001", "contract.pdf", "application/pdf", 2048)],
            SourceTimezone: "UTC",
            SourceContext: "graph-message-v1",
            SourceProvenance: "m365-mailbox-intake",
            DerivationKernelVersion: "mailbox-intake.kernel.v1",
            RedactionState: "metadata_only",
            RetentionClass: ComplianceRetentionClassIds.SourceEmailMetadata,
            SchemaVersion: 1,
            Authenticity: new MailboxAuthenticityMetadata(
                new MailboxAuthenticationResultSnapshot(
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.Fail,
                    MailboxAuthenticationVerdictKind.Pass,
                    MailboxAuthenticationVerdictKind.BestGuessPass,
                    "109",
                    [new MailboxSelectedHeaderSnapshot("Authentication-Results", 0, MailboxHeaderValueState.Supplied)]),
                new MailboxHeaderInspectionSnapshot(
                    [new MailboxSelectedHeaderSnapshot("Received", 0, MailboxHeaderValueState.Supplied)],
                    [new MailboxSelectedHeaderSnapshot("Authentication-Results", 0, MailboxHeaderValueState.Supplied)],
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.Supplied,
                    MailboxHeaderValueState.NotSupplied,
                    [MailboxHeaderDiscrepancyKind.FromSenderMismatch]),
                new MailboxAuthenticityStrictnessPolicySnapshot(
                    MailboxAuthenticityStrictness.Strict,
                    "authenticity-policy-v1",
                    "strict-default")),
            DelegatedSender: new MailboxDelegatedSenderSnapshot(
                MailboxDelegatedSenderState.Delegated,
                new MailboxParticipantIdentity("delegate.person@owner-domain.example", "Delegate Person"),
                new MailboxParticipantIdentity("principal.owner@owner-domain.example", "Principal Owner"),
                ["provider:sender", "provider:from"],
                [MailboxHeaderDiscrepancyKind.FromSenderMismatch]),
            ExternalSender: new MailboxExternalSenderPosture(
                ExternalSender: true,
                MailboxPartyResolutionState.ResolvedExternal,
                "party:ext-001",
                ["external-sender:true", "party-resolution:resolved-external"]),
            CapturedAtUtc: clock.UtcNow,
            ProviderEventId: "graph-event-owner-001",
            ContentProvenance: new MailboxContentProvenance(
                SubjectPresent: true,
                SubjectDigestSha256: "sha256:abcdef0123456789abcdef0123456789",
                ContentPresent: true,
                ContentMediaType: "text/html",
                ContentDigestSha256: "sha256:0123456789abcdef0123456789abcdef",
                ContentByteLength: 4096,
                ProvenanceVersion: MailboxContentProvenance.CurrentProvenanceVersion),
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
                LegalHoldActive: true,
                LegalHoldRef: "legal-hold-001",
                DataClassRedactionSensitivities.Restricted,
                DataClassDeletionBehaviors.KeyShred,
                DataClassExportEligibilities.RedactedExport,
                "surviving-metadata:audit-tombstone-v1",
                "tenant-partition:server-bound-v1"),
            IntakeOutcomeState: MailboxIntakeOutcomeState.Review,
            AuthenticityReviewReasonCodes: ["dkim-fail", "header-discrepancy:from-sender-mismatch"],
            AuthenticityVerdictProvenance: "provider-supplied-unverified");

        // Seed both own-tenant and foreign-tenant records.
        await store.UpsertSourceEmailAsync(
            ProjectConversationSourceEmailView.FromIntake(ownerTenant, ownCaptured, 1, "01ARZ3NDEKTSV4RRFFQ69G5FAW"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await store.UpsertSourceEmailAsync(
            ProjectConversationSourceEmailView.FromIntake(
                foreignTenant,
                ownCaptured with
                {
                    IntakeId = CrossTenantLeakageCorpus.ForeignOperationId,
                    ProviderMessageId = "foreign-beta-msg",
                    InternetMessageId = $"<{CrossTenantLeakageCorpus.Sentinel("evidence")}@tenant-beta.example>",
                },
                1,
                "01ARZ3NDEKTSV4RRFFQ69G5FAW"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        SyntheticOwnerAuthorityProvider ownerAuthority = new(clock);
        MailboxSourceRecordQueryHandler handler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(ownerTenant, "human", "actor-owner")),
            TrustedAuthorityFixture.Authorizer(clock, ownerAuthority),
            store);

        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            new MailboxSourceRecordQuery(intakeId),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        QueryEnvelope ownQuery = new(
            ownerTenant,
            ChatBotReadQueryTypes.Domain,
            intakeId,
            ChatBotReadQueryTypes.MailboxSourceRecord,
            payloadBytes,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "actor-owner");

        QueryResult ownResult = await handler.ExecuteAsync(ownQuery, TestContext.Current.CancellationToken).ConfigureAwait(true);
        ownResult.Success.ShouldBeTrue();
        string renderedOwn = Encoding.UTF8.GetString(ownResult.PayloadBytes.ShouldNotBeNull());

        renderedOwn.ShouldNotContain("@", Case.Sensitive);
        renderedOwn.ShouldNotContain("delegate.person", Case.Insensitive);
        renderedOwn.ShouldNotContain("principal.owner", Case.Insensitive);
        renderedOwn.ShouldNotContain("sensitive-id-001", Case.Insensitive);
        renderedOwn.ShouldContain("\"internetMessageIdDigestSha256\":\"sha256:");
        renderedOwn.ShouldContain("\"delegateDigestSha256\":\"sha256:");
        renderedOwn.ShouldContain("\"principalForDigestSha256\":\"sha256:");
        renderedOwn.ShouldContain("\"authenticity\":");
        Should.NotThrow(() => CrossTenantLeakageScanner.ScanAll("owner-reader", "mailbox-source-record", renderedOwn));

        // Cross-tenant query for foreign record collapses to SafeNotFound with zero leakage.
        byte[] foreignPayload = JsonSerializer.SerializeToUtf8Bytes(
            new MailboxSourceRecordQuery(CrossTenantLeakageCorpus.ForeignOperationId),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        QueryEnvelope foreignQuery = new(
            ownerTenant,
            ChatBotReadQueryTypes.Domain,
            CrossTenantLeakageCorpus.ForeignOperationId,
            ChatBotReadQueryTypes.MailboxSourceRecord,
            foreignPayload,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "actor-owner");

        QueryResult foreignResult = await handler.ExecuteAsync(foreignQuery, TestContext.Current.CancellationToken).ConfigureAwait(true);
        foreignResult.Success.ShouldBeFalse();
        foreignResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
        foreignResult.PayloadBytes.ShouldBeNull();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : ISystemClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }
}
