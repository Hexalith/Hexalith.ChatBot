using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Authentication;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

using ChatBotClock = Hexalith.ChatBot.Server.Audit.ISystemClock;
using ContractCaptureMailboxMessageIntake = Hexalith.ChatBot.Contracts.Commands.CaptureMailboxMessageIntake;
using ContractMailboxAuthenticityMetadata = Hexalith.ChatBot.Contracts.Commands.MailboxAuthenticityMetadata;
using ContractMailboxAuthenticityStrictness = Hexalith.ChatBot.Contracts.Enums.MailboxAuthenticityStrictness;
using ContractMailboxAuthenticityStrictnessPolicySnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxAuthenticityStrictnessPolicySnapshot;
using ContractMailboxAuthenticationResultSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxAuthenticationResultSnapshot;
using ContractMailboxAuthenticationVerdictKind = Hexalith.ChatBot.Contracts.Enums.MailboxAuthenticationVerdictKind;
using ContractMailboxContentProvenance = Hexalith.ChatBot.Contracts.Commands.MailboxContentProvenance;
using ContractMailboxDelegatedSenderSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxDelegatedSenderSnapshot;
using ContractMailboxDelegatedSenderState = Hexalith.ChatBot.Contracts.Enums.MailboxDelegatedSenderState;
using ContractMailboxExternalSenderPosture = Hexalith.ChatBot.Contracts.Commands.MailboxExternalSenderPosture;
using ContractMailboxHeaderDiscrepancyKind = Hexalith.ChatBot.Contracts.Enums.MailboxHeaderDiscrepancyKind;
using ContractMailboxHeaderInspectionSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxHeaderInspectionSnapshot;
using ContractMailboxHeaderValueState = Hexalith.ChatBot.Contracts.Enums.MailboxHeaderValueState;
using ContractMailboxIntakeConsentBasisSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxIntakeConsentBasisSnapshot;
using ContractMailboxIntakeOutcomeState = Hexalith.ChatBot.Contracts.Enums.MailboxIntakeOutcomeState;
using ContractMailboxMessageSourceIdentity = Hexalith.ChatBot.Contracts.Commands.MailboxMessageSourceIdentity;
using ContractMailboxParticipantIdentity = Hexalith.ChatBot.Contracts.Commands.MailboxParticipantIdentity;
using ContractMailboxPartyResolutionState = Hexalith.ChatBot.Contracts.Enums.MailboxPartyResolutionState;
using ContractMailboxRecipientIdentity = Hexalith.ChatBot.Contracts.Commands.MailboxRecipientIdentity;
using ContractMailboxAttachmentReference = Hexalith.ChatBot.Contracts.Commands.MailboxAttachmentReference;
using ContractMailboxSelectedHeaderSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxSelectedHeaderSnapshot;
using ContractMailboxSourceDataClassContract = Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract;
using ContractMailboxSourceRecordResponse = Hexalith.ChatBot.Contracts.Queries.MailboxSourceRecordResponse;

namespace Hexalith.ChatBot.Server.Tests.Governance.Mailbox;

public sealed class MailboxSourceCaptureGovernanceTests
{
    private const string TenantId = "tenant-alpha";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

    [Fact]
    public void AuthenticityEvaluatorShouldClassifyStrictReviewParanoidTerminalAndRejectPermissive()
    {
        MailboxAuthenticityEvaluator evaluator = new();

        ContractCaptureMailboxMessageIntake clean = GovernedCommand(authenticity: CleanAuthenticity(ContractMailboxAuthenticityStrictness.Strict));
        MailboxAuthenticityDecision cleanDecision = evaluator.Evaluate(clean);
        cleanDecision.IsInvalidPolicy.ShouldBeFalse();
        cleanDecision.HasAnomaly.ShouldBeFalse();
        cleanDecision.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Captured);
        cleanDecision.VerdictProvenance.ShouldBe("provider-supplied-unverified");
        cleanDecision.ReviewReasonCodes.ShouldBeEmpty();

        ContractCaptureMailboxMessageIntake strictAnomaly = GovernedCommand(authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Strict));
        MailboxAuthenticityDecision strictDecision = evaluator.Evaluate(strictAnomaly);
        strictDecision.IsInvalidPolicy.ShouldBeFalse();
        strictDecision.HasAnomaly.ShouldBeTrue();
        strictDecision.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Review);
        strictDecision.ReasonCode.ShouldBe("authenticity_review_required");
        strictDecision.VerdictProvenance.ShouldBe("provider-supplied-unverified");
        strictDecision.ReviewReasonCodes.ShouldContain("dkim-fail");
        strictDecision.ReviewReasonCodes.ShouldContain("header-discrepancy:from-sender-mismatch");

        ContractCaptureMailboxMessageIntake paranoidAnomaly = GovernedCommand(authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Paranoid));
        MailboxAuthenticityDecision paranoidDecision = evaluator.Evaluate(paranoidAnomaly);
        paranoidDecision.IsInvalidPolicy.ShouldBeFalse();
        paranoidDecision.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Terminal);
        paranoidDecision.ReasonCode.ShouldBe("authenticity_blocked");

        ContractCaptureMailboxMessageIntake permissive = GovernedCommand(authenticity: CleanAuthenticity(ContractMailboxAuthenticityStrictness.Permissive));
        MailboxAuthenticityDecision permissiveDecision = evaluator.Evaluate(permissive);
        permissiveDecision.IsInvalidPolicy.ShouldBeTrue();
        permissiveDecision.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Terminal);
        permissiveDecision.ReasonCode.ShouldBe(ChatBotMessageCodes.AuthenticityStrictnessInvalid);

        ContractCaptureMailboxMessageIntake outOfRange = GovernedCommand(authenticity: CleanAuthenticity((ContractMailboxAuthenticityStrictness)77));
        evaluator.Evaluate(outOfRange).IsInvalidPolicy.ShouldBeTrue();
    }

    [Fact]
    public void ConsentEvaluatorShouldReuseConsentGateAndBlockMissingOrInactiveBasis()
    {
        MailboxIntakeConsentEvaluator evaluator = new();

        MailboxIntakeConsentDecision satisfied = evaluator.Evaluate(GovernedCommand());
        satisfied.IsSatisfied.ShouldBeTrue();
        satisfied.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Captured);
        satisfied.SafeMetadataRefs.ShouldContain("consent-basis:legitimate-interests");
        satisfied.SafeMetadataRefs.ShouldContain("consent-policy:consent-policy-v1");
        satisfied.SafeMetadataRefs.ShouldAllBe(static r => !r.Contains('@', StringComparison.Ordinal));

        MailboxIntakeConsentDecision missing = evaluator.Evaluate(GovernedCommand() with { ConsentBasis = null });
        missing.IsSatisfied.ShouldBeFalse();
        missing.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Review);
        missing.ReasonCode.ShouldBe(ChatBotMessageCodes.ConsentBasisMissing);
        missing.MissingSubjectKinds.ShouldContain(ConsentSubjectKinds.ExternalParticipant);
        missing.MissingSubjectKinds.ShouldContain(ConsentSubjectKinds.Attachment);

        MailboxIntakeConsentDecision withdrawn = evaluator.Evaluate(GovernedCommand() with
        {
            ConsentBasis = ValidConsentBasis() with { RecordStatus = ConsentRecordStatuses.Withdrawn },
        });
        withdrawn.IsSatisfied.ShouldBeFalse();
        withdrawn.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Review);
        withdrawn.ReasonCode.ShouldBe(ChatBotMessageCodes.ConsentBasisMissing);

        // Unrecognized @-bearing subject kind must normalize to "unknown-subject" with zero '@' leakage.
        MailboxIntakeConsentDecision unknownSubject = evaluator.Evaluate(GovernedCommand() with
        {
            ConsentBasis = ValidConsentBasis() with { SubjectKinds = ["leaked.user@example.test"] },
        });
        unknownSubject.IsSatisfied.ShouldBeFalse();
        unknownSubject.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Review);
        unknownSubject.ReasonCode.ShouldBe(ChatBotMessageCodes.ConsentBasisMissing);
        unknownSubject.MissingSubjectKinds.ShouldContain("unknown-subject");
        unknownSubject.RequiredSubjectKinds.ShouldAllBe(static s => !s.Contains('@', StringComparison.Ordinal));
        unknownSubject.MissingSubjectKinds.ShouldAllBe(static s => !s.Contains('@', StringComparison.Ordinal));
    }

    [Fact]
    public void DataClassContractEvaluatorShouldBindPublishedCatalogAndFailClosedWhenUnapproved()
    {
        MailboxSourceDataClassContractEvaluator evaluator = new();

        MailboxSourceDataClassContractDecision approved = evaluator.Evaluate(GovernedCommand());
        approved.IsApproved.ShouldBeTrue();
        approved.OutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Captured);
        approved.EffectiveRetentionClassId.ShouldBe(ComplianceRetentionClassIds.SourceEmailMetadata);
        approved.BoundDataClassIds.ShouldContain(ComplianceRetentionClassIds.SourceEmailMetadata);
        approved.BoundDataClassIds.ShouldContain(ComplianceRetentionClassIds.Attachments);
        approved.BoundDataClassIds.ShouldContain(ComplianceRetentionClassIds.EvidenceSnapshots);

        evaluator.Evaluate(GovernedCommand() with { DataClassContract = null }).IsApproved.ShouldBeFalse();
        evaluator.Evaluate(GovernedCommand() with
        {
            DataClassContract = ValidDataClassContract() with { ApprovalStatus = "open" },
        }).IsApproved.ShouldBeFalse();
        evaluator.Evaluate(GovernedCommand() with
        {
            DataClassContract = ValidDataClassContract() with { LegalHoldActive = true, LegalHoldRef = null },
        }).IsApproved.ShouldBeFalse();
        evaluator.Evaluate(GovernedCommand() with
        {
            DataClassContract = ValidDataClassContract() with { DeletionBehavior = DataClassDeletionBehaviors.HardDelete },
        }).IsApproved.ShouldBeFalse();
    }

    [Fact]
    public async Task GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.Zero));
        InMemoryCoarseIdempotencyStore idempotencyStore = new(clock);
        RecordingDispatcher dispatcher = new();
        InMemoryAuditWriter auditWriter = new();
        RecordingAttemptSink attemptSink = new();
        CommandGateway gateway = BuildGateway(clock, idempotencyStore, dispatcher, auditWriter, attemptSink);

        // 1. Missing consent blocks before idempotency with HTTP 400 consent_basis_missing, pre-commit audit + attempt, 0 reservations.
        ChatBotGatewayResult missingConsent = await gateway.SubmitAsync(
            Submission(GovernedCommand() with { ConsentBasis = null }),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        missingConsent.IsAccepted.ShouldBeFalse();
        missingConsent.Problem.ShouldNotBeNull();
        missingConsent.Problem.Status.ShouldBe(400);
        missingConsent.Problem.Code.ShouldBe(ChatBotMessageCodes.ConsentBasisMissing);
        idempotencyStore.RecordCount.ShouldBe(0);
        dispatcher.Count.ShouldBe(0);
        auditWriter.Envelopes.Count.ShouldBe(1);
        auditWriter.Envelopes[^1].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        attemptSink.Records.Count.ShouldBe(1);
        attemptSink.Records[^1].ReasonCode.ShouldBe(ChatBotMessageCodes.ConsentBasisMissing);

        // 2. Unapproved A6 contract blocks before idempotency with HTTP 400 a6_contract_unapproved, pre-commit audit + attempt, 0 reservations.
        ChatBotGatewayResult unapprovedA6 = await gateway.SubmitAsync(
            Submission(GovernedCommand() with { DataClassContract = null }),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        unapprovedA6.IsAccepted.ShouldBeFalse();
        unapprovedA6.Problem!.Status.ShouldBe(400);
        unapprovedA6.Problem.Code.ShouldBe(ChatBotMessageCodes.A6ContractUnapproved);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.Count.ShouldBe(2);
        auditWriter.Envelopes[^1].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        attemptSink.Records.Count.ShouldBe(2);
        attemptSink.Records[^1].ReasonCode.ShouldBe(ChatBotMessageCodes.A6ContractUnapproved);

        // 3. Permissive strictness blocks before idempotency with HTTP 400 authenticity_strictness_invalid, pre-commit audit + attempt.
        ChatBotGatewayResult permissive = await gateway.SubmitAsync(
            Submission(GovernedCommand(authenticity: CleanAuthenticity(ContractMailboxAuthenticityStrictness.Permissive))),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        permissive.IsAccepted.ShouldBeFalse();
        permissive.Problem!.Status.ShouldBe(400);
        permissive.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthenticityStrictnessInvalid);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.Count.ShouldBe(3);
        auditWriter.Envelopes[^1].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        attemptSink.Records.Count.ShouldBe(3);
        attemptSink.Records[^1].ReasonCode.ShouldBe(ChatBotMessageCodes.AuthenticityStrictnessInvalid);

        // 4. Malformed payload (null Source) fails closed with HTTP 400 command_contract_invalid, pre-commit audit + attempt, NEVER HTTP 503.
        ContractCaptureMailboxMessageIntake malformed = new(IntakeId, null!, [], []);
        ChatBotGatewayResult malformedResult = await gateway.SubmitAsync(
            Submission(malformed),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        malformedResult.IsAccepted.ShouldBeFalse();
        malformedResult.Problem!.Status.ShouldBe(400);
        malformedResult.Problem.Code.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.Count.ShouldBe(4);
        auditWriter.Envelopes[^1].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        attemptSink.Records.Count.ShouldBe(4);
        attemptSink.Records[^1].ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);

        // 4b. Pre-commit audit failure on mailbox refusal fails closed with HTTP 503 audit_unavailable + replay/alert.
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        CommandGateway auditFailGateway = BuildGateway(
            clock,
            new InMemoryCoarseIdempotencyStore(clock),
            new RecordingDispatcher(),
            new FailingAuditWriter(),
            new RecordingAttemptSink(),
            replayQueue,
            alertSink);
        ChatBotGatewayResult auditFailed = await auditFailGateway.SubmitAsync(
            Submission(GovernedCommand() with { ConsentBasis = null }),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        auditFailed.IsAccepted.ShouldBeFalse();
        auditFailed.Problem!.Status.ShouldBe(503);
        auditFailed.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        replayQueue.Intents.ShouldHaveSingleItem();
        alertSink.Alerts.ShouldHaveSingleItem();

        // 5. Remediation: resubmitting the exact same (tenant, mailbox, providerMessageId) with valid consent & A6 now succeeds!
        ChatBotGatewayResult remediated = await gateway.SubmitAsync(
            Submission(GovernedCommand(), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB2"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        remediated.IsAccepted.ShouldBeTrue();
        idempotencyStore.RecordCount.ShouldBe(1);
        dispatcher.Count.ShouldBe(1);

        // 5b. Redelivery with a different transient ProviderEventId on the same canonical (tenant, mailbox, providerMessageId) replays stored outcome.
        ContractCaptureMailboxMessageIntake redelivered = GovernedCommand(intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FB5");
        redelivered = redelivered with { Source = redelivered.Source with { ProviderEventId = "graph-event-redelivery-999" } };
        ChatBotGatewayResult replayed = await gateway.SubmitAsync(
            Submission(redelivered, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB6"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        replayed.IsAccepted.ShouldBeTrue();
        replayed.Accepted!.CommandId.ShouldBe(remediated.Accepted!.CommandId);
        dispatcher.Count.ShouldBe(1);

        // 6. Differing canonical content (e.g. ConsentBasis change) on same key conflicts with HTTP 409 idempotency_conflict_message_intake.
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(
                GovernedCommand(intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FB3") with
                {
                    ConsentBasis = ValidConsentBasis() with { Purpose = "different-purpose" },
                },
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FB4"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem!.Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe(ChatBotMessageCodes.IdempotencyConflictMessageIntake);
        dispatcher.Count.ShouldBe(1);
    }

    [Fact]
    public void AuditEnvelopeFactoryShouldHashDelegateEmailsEmitMediaTypeSafelyHandleUnsafeHeadersAndMatchEvaluators()
    {
        DateTimeOffset now = new(2026, 12, 8, 13, 0, 0, TimeSpan.Zero);
        LifecycleTransitionDefinition transition = new("Received", "Proposed");

        // 1. Delegated email addresses replaced with SHA-256 digests, media-type with '/' emitted, intake-state matches evaluator.
        ContractCaptureMailboxMessageIntake delegated = GovernedCommand(
            authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Strict),
            delegatedSender: new ContractMailboxDelegatedSenderSnapshot(
                ContractMailboxDelegatedSenderState.Delegated,
                new ContractMailboxParticipantIdentity("delegate.user@example.test", "Delegate"),
                new ContractMailboxParticipantIdentity("principal.user@example.test", "Principal"),
                ["provider:sender", "provider:from"],
                []));

        AuditEnvelope envelope = AuditEnvelopeFactory.PreCommit(GatewayContextFor(delegated), transition, now);
        envelope.SourceEvidenceRefs.ShouldContain("content-media-type:text/html");
        envelope.SourceEvidenceRefs.ShouldContain("intake-state:review");
        envelope.SourceEvidenceRefs.ShouldContain(static r => r.StartsWith("delegate-digest:", StringComparison.Ordinal));
        envelope.SourceEvidenceRefs.ShouldContain(static r => r.StartsWith("principal-for-digest:", StringComparison.Ordinal));
        envelope.SourceEvidenceRefs.ShouldAllBe(static r => !r.Contains('@', StringComparison.Ordinal));
        string serialized = JsonSerializer.Serialize(envelope, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("delegate.user@example.test", Case.Insensitive);
        serialized.ShouldNotContain("principal.user@example.test", Case.Insensitive);

        // 2. Paranoid anomaly -> intake-state:terminal; missing A6 -> intake-state:terminal; missing consent -> intake-state:review.
        AuditEnvelope paranoidEnv = AuditEnvelopeFactory.PreCommit(
            GatewayContextFor(GovernedCommand(authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Paranoid))),
            transition,
            now);
        paranoidEnv.SourceEvidenceRefs.ShouldContain("intake-state:terminal");

        AuditEnvelope unapprovedEnv = AuditEnvelopeFactory.PreCommit(
            GatewayContextFor(GovernedCommand() with { DataClassContract = null }),
            transition,
            now);
        unapprovedEnv.SourceEvidenceRefs.ShouldContain("intake-state:terminal");

        AuditEnvelope missingConsentEnv = AuditEnvelopeFactory.PreCommit(
            GatewayContextFor(GovernedCommand() with { ConsentBasis = null }),
            transition,
            now);
        missingConsentEnv.SourceEvidenceRefs.ShouldContain("intake-state:review");

        // 3. Raw JSON with unsafe header names & discrepancies (which previously caused SafeOptionalToken -> null -> NRE) does not crash.
        using JsonDocument unsafePayload = JsonDocument.Parse(
            """
            {
              "intakeId": "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
              "authenticity": {
                "headerInspection": {
                  "discrepancies": ["bad password token", "from-sender-mismatch"],
                  "receivedHeaders": [{ "name": "secret header value" }],
                  "authenticationResultsHeaders": [{ "name": "evil@header" }]
                }
              }
            }
            """);
        AuditEnvelope unsafeEnv = Should.NotThrow(() =>
            AuditEnvelopeFactory.PreCommit(GatewayContextFor(unsafePayload.RootElement.Clone()), transition, now));
        unsafeEnv.SourceEvidenceRefs.ShouldContain("intake-state:terminal");
        unsafeEnv.SourceEvidenceRefs.ShouldAllBe(static r => !r.Contains('@', StringComparison.Ordinal));
    }

    [Fact]
    public async Task HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero));
        InMemoryProjectConversationProjectionStore store = new();
        SyntheticOwnerAuthorityProvider ownerAuthority = new(clock);

        // Seed normal record and tombstoned (no legal hold) record.
        const string tombstonedIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FC9";
        ContractCaptureMailboxMessageIntake normalCmd = GovernedCommand();
        DomainResult capturedNormal = GovernedOperationAggregate.HandleCaptureMailboxMessageIntakeAt(
            normalCmd,
            null,
            EnvelopeFor(normalCmd),
            clock);
        MailboxMessageIntakeCaptured normalEvent = capturedNormal.Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>();
        await store.UpsertSourceEmailAsync(
            ProjectConversationSourceEmailView.FromIntake(TenantId, normalEvent, 1, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        ProjectConversationSourceEmailView tombstonedView = ProjectConversationSourceEmailView.FromIntake(
            TenantId,
            normalEvent with
            {
                IntakeId = tombstonedIntakeId,
                RedactionState = "tombstoned",
                DataClassContract = ValidDataClassContract() with { LegalHoldActive = false, LegalHoldRef = null },
            },
            2,
            CorrelationId);
        await store.UpsertSourceEmailAsync(tombstonedView, TestContext.Current.CancellationToken).ConfigureAwait(true);

        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ChatBotClock>();
                services.AddSingleton<ChatBotClock>(clock);
                services.RemoveAll<IProjectConversationProjectionStore>();
                services.AddSingleton<IProjectConversationProjectionStore>(store);
                services.RemoveAll<IChatBotOwnerAuthorityProvider>();
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(ownerAuthority);
                services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                    new TrustedAuthorityPrincipalStartupFilter(_ => TrustedAuthorityFixture.Principal(TenantId, "human", "actor-alpha")));
            });
        });
        using HttpClient client = factory.CreateClient();

        // 1. Same-tenant authorized actor receives HTTP 200 with intact metadata-only provenance.
        using HttpResponseMessage okResponse = await client
            .GetAsync($"/api/v1/mailbox-sources/{IntakeId}", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        okResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        string okBody = await okResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        okBody.ShouldNotContain("@", Case.Sensitive);
        ContractMailboxSourceRecordResponse parsed = JsonSerializer.Deserialize<ContractMailboxSourceRecordResponse>(
            okBody,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
        parsed.IntakeId.ShouldBe(IntakeId);
        parsed.CapturedAtUtc.ShouldBe(clock.UtcNow);
        parsed.ContentProvenance.ShouldNotBeNull();
        parsed.IsTombstoned.ShouldBeFalse();

        // 2. Lowercase ULID rejected with HTTP 403 SafeNotFound (exact ordinal ULID enforcement).
        using HttpResponseMessage lowerResponse = await client
            .GetAsync($"/api/v1/mailbox-sources/{IntakeId.ToLowerInvariant()}", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        lowerResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // 3. Tombstoned record without legal hold redacts sensitive provenance while keeping surviving metadata.
        using HttpResponseMessage tombResponse = await client
            .GetAsync($"/api/v1/mailbox-sources/{tombstonedIntakeId}", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        tombResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        ContractMailboxSourceRecordResponse tombParsed = JsonSerializer.Deserialize<ContractMailboxSourceRecordResponse>(
            await tombResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
        tombParsed.IsTombstoned.ShouldBeTrue();
        tombParsed.ContentProvenance.ShouldBeNull();
        tombParsed.Authenticity.ShouldBeNull();
        tombParsed.InternetMessageIdDigestSha256.ShouldBeNull();
        tombParsed.SurvivingMetadataPolicyRef.ShouldBe("surviving-metadata:audit-tombstone-v1");

        // 4. Unauthorized actor fails closed with HTTP 403 SafeNotFound.
        ownerAuthority.Allows = static _ => false;
        using HttpResponseMessage deniedResponse = await client
            .GetAsync($"/api/v1/mailbox-sources/{IntakeId}", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        deniedResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task MailboxSourceRecordQueryHandlerShouldSanitizeUpnMailboxIdAndControlCharacters()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero));
        InMemoryProjectConversationProjectionStore store = new();
        SyntheticOwnerAuthorityProvider ownerAuthority = new(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, ownerAuthority);
        ClaimsPrincipal principal = TrustedAuthorityFixture.Principal(TenantId, "human", "actor-alpha");
        ChatBotRequestContextResolver resolver = new(new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = principal },
        });

        ContractCaptureMailboxMessageIntake baseCmd = GovernedCommand();
        DomainResult captured = GovernedOperationAggregate.HandleCaptureMailboxMessageIntakeAt(
            baseCmd,
            null,
            EnvelopeFor(baseCmd),
            clock);
        MailboxMessageIntakeCaptured capturedEvent = captured.Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>() with
        {
            MailboxId = "invoices@contoso.test",
            ProviderEventId = "event@contoso.test\r\n",
            SourceTimezone = "UTC\t+00",
        };
        await store.UpsertSourceEmailAsync(
            ProjectConversationSourceEmailView.FromIntake(TenantId, capturedEvent, 1, CorrelationId),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        MailboxSourceRecordQueryHandler handler = new(resolver, authorizer, store);
        QueryEnvelope envelope = new(
            TenantId,
            ChatBotReadQueryTypes.Domain,
            IntakeId,
            ChatBotReadQueryTypes.MailboxSourceRecord,
            JsonSerializer.SerializeToUtf8Bytes(new MailboxSourceRecordQuery(IntakeId), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CorrelationId,
            "actor-alpha");

        QueryResult result = await handler.ExecuteAsync(envelope, TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Success.ShouldBeTrue();
        string json = Encoding.UTF8.GetString(result.PayloadBytes.ShouldNotBeNull());
        json.ShouldNotContain("@", Case.Sensitive);
        json.ShouldNotContain("invoices@contoso.test", Case.Insensitive);
        ContractMailboxSourceRecordResponse response = JsonSerializer.Deserialize<ContractMailboxSourceRecordResponse>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
        response.MailboxId.ShouldStartWith("sha256:");
        response.ProviderEventId!.ShouldStartWith("sha256:");
        response.SourceTimezone!.ShouldStartWith("sha256:");
    }

    [Fact]
    public async Task AssociationProjectionHandlerShouldSkipAttachmentCaptureForReviewAndTerminalOutcomes()
    {
        FixedClock clock = new(new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero));
        InMemoryAssociationProjectionStore associationStore = new();
        InMemoryProjectConversationProjectionStore conversationStore = new();
        RecordingAttachmentCaptureCoordinator coordinator = new();
        AssociationProjectionHandler handler = new(associationStore, clock, conversationStore, coordinator);

        ContractCaptureMailboxMessageIntake reviewCmd = GovernedCommand(
            intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FD1",
            authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Strict));
        MailboxMessageIntakeCaptured reviewEvent = GovernedOperationAggregate
            .HandleCaptureMailboxMessageIntakeAt(reviewCmd, null, EnvelopeFor(reviewCmd), clock)
            .Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>();
        reviewEvent.IntakeOutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Review);

        ContractCaptureMailboxMessageIntake terminalCmd = GovernedCommand(
            intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FD2",
            authenticity: AnomalousAuthenticity(ContractMailboxAuthenticityStrictness.Paranoid));
        MailboxMessageIntakeCaptured terminalEvent = GovernedOperationAggregate
            .HandleCaptureMailboxMessageIntakeAt(terminalCmd, null, EnvelopeFor(terminalCmd), clock)
            .Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>();
        terminalEvent.IntakeOutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Terminal);

        ContractCaptureMailboxMessageIntake cleanCmd = GovernedCommand(intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FD3");
        MailboxMessageIntakeCaptured cleanEvent = GovernedOperationAggregate
            .HandleCaptureMailboxMessageIntakeAt(cleanCmd, null, EnvelopeFor(cleanCmd), clock)
            .Events.Single().ShouldBeOfType<MailboxMessageIntakeCaptured>();
        cleanEvent.IntakeOutcomeState.ShouldBe(ContractMailboxIntakeOutcomeState.Captured);

        (await handler.HandleAsync(reviewEvent, TenantId, 1, CorrelationId, runSideEffects: true, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        (await handler.HandleAsync(terminalEvent, TenantId, 2, CorrelationId, runSideEffects: true, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);

        (await conversationStore.ReadSourceEmailAsync(TenantId, reviewEvent.IntakeId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        (await conversationStore.ReadSourceEmailAsync(TenantId, terminalEvent.IntakeId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        coordinator.CapturedIntakeIds.ShouldBeEmpty();

        (await handler.HandleAsync(cleanEvent, TenantId, 3, CorrelationId, runSideEffects: true, TestContext.Current.CancellationToken).ConfigureAwait(true))
            .ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        coordinator.CapturedIntakeIds.ShouldBe([cleanEvent.IntakeId]);
    }

    private static CommandGateway BuildGateway(
        ChatBotClock clock,
        IIdempotencyStore idempotencyStore,
        ICommandDispatcher dispatcher,
        IAuditWriter? auditWriter = null,
        IChatBotAttemptSink? attemptSink = null,
        IAuditReplayIntentQueue? replayQueue = null,
        IOperatorAlertSink? alertSink = null)
    {
        SyntheticOwnerAuthorityProvider ownerAuthority = new(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, ownerAuthority);
        IAuditWriter effectiveAudit = auditWriter ?? new InMemoryAuditWriter();
        IAuditReplayIntentQueue effectiveReplay = replayQueue ?? new InMemoryAuditReplayIntentQueue();
        IOperatorAlertSink effectiveAlert = alertSink ?? new InMemoryOperatorAlertSink();
        ChatBotAttemptRecorder? attemptRecorder = attemptSink is null ? null : new ChatBotAttemptRecorder(clock, attemptSink);
        ChatBotCommandAdmissionPipeline pipeline = new(
            new ClaimsAuthenticationStage(),
            new ClaimsTenantBindingStage(),
            new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(),
            new PassThroughApprovalGate(),
            idempotencyStore,
            effectiveAudit,
            effectiveReplay,
            effectiveAlert,
            new InMemoryOperationStatusStore(),
            clock,
            new CommandSubmissionLifecycleTransitionGuard(),
            new ChatBotSpineCommandAllowlist(),
            authorizer,
            admissionEvidence: new AlwaysAllowingAdmissionEvidenceValidator(),
            attempts: attemptRecorder);

        return new CommandGateway(
            pipeline,
            idempotencyStore,
            effectiveAudit,
            effectiveReplay,
            effectiveAlert,
            new InMemoryOperationStatusStore(),
            clock,
            dispatcher,
            new ChatBotProblemDetailsFactory(new CoarseUserFacingRedactionStage(), new InMemoryUserFacingMessageTelemetry()));
    }

    private static ChatBotCommandSubmission Submission(object command, string commandId = CommandId)
        => new(
            TrustedAuthorityFixture.Principal(TenantId, "human", "actor-alpha"),
            new CommandSubmissionRequest
            {
                CommandId = commandId,
                CommandType = nameof(Contracts.Commands.CaptureMailboxMessageIntake),
                Command = command,
                RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            ChatBotSurfaceOrigin.Mailbox);

    private static ChatBotGatewayContext GatewayContextFor(object command)
    {
        ClaimsPrincipal principal = TrustedAuthorityFixture.Principal(TenantId, "human", "actor-alpha");
        return new ChatBotGatewayContext(
            Submission(command),
            new ChatBotAuthenticatedActor("actor-alpha", principal),
            new ChatBotTenantBinding(TenantId));
    }

    private static CommandEnvelope EnvelopeFor(ContractCaptureMailboxMessageIntake command)
        => new(
            CommandId,
            TenantId,
            "chatbot",
            command.IntakeId,
            nameof(Contracts.Commands.CaptureMailboxMessageIntake),
            JsonSerializer.SerializeToUtf8Bytes(command, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CorrelationId,
            null,
            "mailbox-ingestion-client",
            null);

    private static ContractCaptureMailboxMessageIntake GovernedCommand(
        string intakeId = IntakeId,
        ContractMailboxAuthenticityMetadata? authenticity = null,
        ContractMailboxDelegatedSenderSnapshot? delegatedSender = null)
        => new(
            intakeId,
            new ContractMailboxMessageSourceIdentity(
                "graph-message-001",
                "<message-001@example.test>",
                "graph-conversation-001",
                "graph-thread-001",
                "controlled-mailbox-001",
                new ContractMailboxParticipantIdentity("sender@example.test", "Sender"),
                new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 8, 11, 59, 0, TimeSpan.Zero),
                null,
                "UTC",
                "graph-message-v1",
                1,
                DelegatedSender: delegatedSender,
                ExternalSender: new ContractMailboxExternalSenderPosture(
                    ExternalSender: true,
                    ContractMailboxPartyResolutionState.ResolvedExternal,
                    "party:ext-01",
                    ["external-sender:true"]),
                ProviderEventId: "graph-event-001",
                ContentProvenance: new ContractMailboxContentProvenance(
                    SubjectPresent: true,
                    SubjectDigestSha256: "sha256:1111222233334444",
                    ContentPresent: true,
                    ContentMediaType: "text/html",
                    ContentDigestSha256: "sha256:5555666677778888",
                    ContentByteLength: 2048,
                    ProvenanceVersion: ContractMailboxContentProvenance.CurrentProvenanceVersion)),
            [new ContractMailboxRecipientIdentity("project@example.test", "Project", "to")],
            [new ContractMailboxAttachmentReference("attachment-001", "evidence.pdf", "application/pdf", 1024)],
            authenticity ?? CleanAuthenticity(ContractMailboxAuthenticityStrictness.Strict),
            ValidConsentBasis(),
            ValidDataClassContract());

    private static ContractMailboxAuthenticityMetadata CleanAuthenticity(ContractMailboxAuthenticityStrictness strictness)
        => new(
            new ContractMailboxAuthenticationResultSnapshot(
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.Pass,
                null,
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)]),
            new ContractMailboxHeaderInspectionSnapshot(
                [new ContractMailboxSelectedHeaderSnapshot("Received", 0, ContractMailboxHeaderValueState.Supplied)],
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)],
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.NotSupplied,
                ContractMailboxHeaderValueState.NotSupplied,
                ContractMailboxHeaderValueState.NotSupplied,
                []),
            new ContractMailboxAuthenticityStrictnessPolicySnapshot(strictness, "policy-v1", "strict-default"));

    private static ContractMailboxAuthenticityMetadata AnomalousAuthenticity(ContractMailboxAuthenticityStrictness strictness)
        => new(
            new ContractMailboxAuthenticationResultSnapshot(
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.Fail,
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.BestGuessPass,
                "109",
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)]),
            new ContractMailboxHeaderInspectionSnapshot(
                [new ContractMailboxSelectedHeaderSnapshot("Received", 0, ContractMailboxHeaderValueState.Supplied)],
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)],
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.NotSupplied,
                [ContractMailboxHeaderDiscrepancyKind.FromSenderMismatch]),
            new ContractMailboxAuthenticityStrictnessPolicySnapshot(strictness, "policy-v1", "strict-default"));

    private static ContractMailboxIntakeConsentBasisSnapshot ValidConsentBasis()
        => new(
            [ConsentSubjectKinds.ExternalParticipant, ConsentSubjectKinds.RetainedContent, ConsentSubjectKinds.Attachment],
            ConsentLawfulBases.LegitimateInterests,
            "mailbox-intake-preservation",
            "consent-policy-v1",
            ComplianceRetentionClassIds.SourceEmailMetadata,
            "sha256:consentref001",
            ConsentRecordStatuses.Active,
            "consent-record-001");

    private static ContractMailboxSourceDataClassContract ValidDataClassContract()
        => new(
            ContractMailboxSourceDataClassContract.CurrentContractVersion,
            DataClassInventoryCatalog.Published.Version,
            ContractMailboxSourceDataClassContract.ApprovedCurrentStatus,
            "a6-approval-001",
            ComplianceRetentionClassIds.SourceEmailMetadata,
            ComplianceRetentionClassIds.Attachments,
            ComplianceRetentionClassIds.EvidenceSnapshots,
            ComplianceRetentionClassIds.SourceEmailMetadata,
            365,
            LegalHoldActive: false,
            LegalHoldRef: null,
            DataClassRedactionSensitivities.Restricted,
            DataClassDeletionBehaviors.KeyShred,
            DataClassExportEligibilities.RedactedExport,
            "surviving-metadata:audit-tombstone-v1",
            "tenant-partition:server-bound-v1");

    private sealed class FixedClock(DateTimeOffset utcNow) : ChatBotClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class RecordingDispatcher : ICommandDispatcher
    {
        public int Count { get; private set; }

        public ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            Count++;
            return ValueTask.FromResult(new ChatBotDispatchResult(
                DateTimeOffset.UtcNow,
                context.Submission.Request.CommandId));
        }
    }

    private sealed class PassThroughAuthorizationStage : IAuthorizationStage
    {
        public ValueTask<ChatBotAuthorizationResult> AuthorizeAsync(
            ChatBotCommandSubmission submission,
            ChatBotAuthenticatedActor actor,
            ChatBotTenantBinding tenant,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(ChatBotAuthorizationResult.Allowed());
    }

    private sealed class PassThroughRiskClassifier : IRiskClassifier
    {
        public ValueTask<ChatBotRiskClassification> ClassifyAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult(ChatBotRiskClassification.PassThrough);
    }

    private sealed class PassThroughApprovalGate : IApprovalGate
    {
        public ValueTask<ChatBotApprovalResult> EvaluateAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult(ChatBotApprovalResult.Approved);
    }

    private sealed class AlwaysAllowingAdmissionEvidenceValidator : IChatBotAdmissionEvidenceValidator
    {
        public ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
        public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
        public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
        public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
    }

    private sealed class RecordingAttemptSink : IChatBotAttemptSink
    {
        public List<ChatBotAttemptRecord> Records { get; } = [];

        public ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken)
        {
            Records.Add(attempt);
            return ValueTask.FromResult(true);
        }
    }

    private sealed class FailingAuditWriter : IAuditWriter
    {
        public ValueTask<AuditWriteResult> RecordPreCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => ValueTask.FromResult(AuditWriteResult.Unavailable());

        public ValueTask<AuditWriteResult> RecordPostCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => ValueTask.FromResult(AuditWriteResult.Unavailable());

        public ValueTask RecordAuthorizationFailureAsync(ChatBotAuthorizationFailureAuditFact failure, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private sealed class RecordingAttachmentCaptureCoordinator : IAttachmentCaptureCoordinator
    {
        public List<string> CapturedIntakeIds { get; } = [];

        public Task<AttachmentCaptureCoordinatorResult> CaptureAsync(
            AttachmentCaptureCoordinatorRequest request,
            CancellationToken cancellationToken = default)
        {
            CapturedIntakeIds.Add(request.IntakeId);
            return Task.FromResult(new AttachmentCaptureCoordinatorResult(1, 1, 0));
        }
    }
}
