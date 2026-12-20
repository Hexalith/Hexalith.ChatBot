using System.Diagnostics.Metrics;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Outbound;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Tests.Observability;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Shouldly;

using ContractMailboxAuthenticationResultSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxAuthenticationResultSnapshot;
using ContractMailboxAuthenticationVerdictKind = Hexalith.ChatBot.Contracts.Enums.MailboxAuthenticationVerdictKind;
using ContractMailboxAuthenticityMetadata = Hexalith.ChatBot.Contracts.Commands.MailboxAuthenticityMetadata;
using ContractMailboxHeaderDiscrepancyKind = Hexalith.ChatBot.Contracts.Enums.MailboxHeaderDiscrepancyKind;
using ContractMailboxHeaderInspectionSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxHeaderInspectionSnapshot;
using ContractMailboxHeaderValueState = Hexalith.ChatBot.Contracts.Enums.MailboxHeaderValueState;
using ContractMailboxSelectedHeaderSnapshot = Hexalith.ChatBot.Contracts.Commands.MailboxSelectedHeaderSnapshot;
using ContractMailboxConfigurationChangeSet = Hexalith.ChatBot.Contracts.Commands.MailboxConfigurationChangeSet;
using ContractMailboxPermissionStatus = Hexalith.ChatBot.Contracts.Commands.MailboxPermissionStatus;
using ContractMailboxProviderConnectionMetadata = Hexalith.ChatBot.Contracts.Commands.MailboxProviderConnectionMetadata;
using ContractMailboxRoutingRule = Hexalith.ChatBot.Contracts.Commands.MailboxRoutingRule;
using ContractMonitoredMailboxPattern = Hexalith.ChatBot.Contracts.Commands.MonitoredMailboxPattern;
using ContractSubmitMailboxConfigurationChange = Hexalith.ChatBot.Contracts.Commands.SubmitMailboxConfigurationChange;
using ContractMailboxPermissionFreshnessState = Hexalith.ChatBot.Contracts.Enums.MailboxPermissionFreshnessState;
using ContractMailboxProviderKind = Hexalith.ChatBot.Contracts.Enums.MailboxProviderKind;
using ContractMailboxRoutingRuleKind = Hexalith.ChatBot.Contracts.Enums.MailboxRoutingRuleKind;
using ContractRequestComplianceInvestigation = Hexalith.ChatBot.Contracts.Commands.RequestComplianceInvestigation;
using ContractRetentionConfigurationChangeSet = Hexalith.ChatBot.Contracts.Commands.RetentionConfigurationChangeSet;
using ContractRetentionWindow = Hexalith.ChatBot.Contracts.Commands.RetentionWindow;
using ContractSubmitRetentionConfigurationChange = Hexalith.ChatBot.Contracts.Commands.SubmitRetentionConfigurationChange;
using ApproveMailboxSourceDisable = Hexalith.ChatBot.Contracts.Commands.ApproveMailboxSourceDisable;
using ApproveMailboxSourceQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveMailboxSourceQuarantine;
using MailboxSourceControlState = Hexalith.ChatBot.Contracts.Enums.MailboxSourceControlState;
using ApproveServiceClientDisable = Hexalith.ChatBot.Contracts.Commands.ApproveServiceClientDisable;
using ApproveServiceClientQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveServiceClientQuarantine;
using ServiceClientControlState = Hexalith.ChatBot.Contracts.Enums.ServiceClientControlState;
using ApproveAiActorDisable = Hexalith.ChatBot.Contracts.Commands.ApproveAiActorDisable;
using ApproveAiActorQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveAiActorQuarantine;
using AiActorControlState = Hexalith.ChatBot.Contracts.Enums.AiActorControlState;
using ApproveCommandCapabilityDisable = Hexalith.ChatBot.Contracts.Commands.ApproveCommandCapabilityDisable;
using ApproveCommandCapabilityQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveCommandCapabilityQuarantine;
using CommandCapabilityControlState = Hexalith.ChatBot.Contracts.Enums.CommandCapabilityControlState;
using ApproveOutboundChannelDisable = Hexalith.ChatBot.Contracts.Commands.ApproveOutboundChannelDisable;
using ApproveOutboundChannelQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveOutboundChannelQuarantine;
using OutboundChannelControlState = Hexalith.ChatBot.Contracts.Enums.OutboundChannelControlState;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayTests
{
    private const double ProposedTenantPolicyThreshold = 0.93;
    private const string ActorId = "actor-alpha";
    private const string BoundTenant = "tenant-alpha";
    private const string OtherTenant = "tenant-beta";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string ConfigurationAuditCommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

    [Fact]
    public async Task GatewayShouldExecuteAdmissionStagesBeforeDispatch()
    {
        List<string> stages = [];
        RecordingDispatcher dispatcher = new(stages);
        CommandGateway gateway = new(
            new RecordingAuthenticationStage(stages),
            new RecordingTenantBindingStage(stages),
            new RecordingAuthorizationStage(stages, ChatBotAuthorizationResult.Allowed()),
            new RecordingRiskClassifier(stages),
            new RecordingApprovalGate(stages),
            new RecordingIdempotencyStore(stages),
            new RecordingAuditWriter(stages),
            new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(),
            TrustedAuthorityBoundaryProxy.Create<IOperationStatusStore>(
                new InMemoryOperationStatusStore(), method => { if (method == "TryGetAsync") { stages.Add("operation-status-collision"); } }),
            new FixedClock(),
            new RecordingLifecycleTransitionGuard(stages),
            dispatcher,
            DefaultProblemDetailsFactory(),
            new PermissiveSpineCommandAllowlist(),
            requestAuthorizer: Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(new FixedClock()), admissionEvidence: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyAdmissionEvidenceValidator());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        stages.ShouldBe(
            [
                "auth",
                "tenant-bind",
                "authorize",
                "lifecycle-validation",
                "operation-status-collision",
                "coarse-idempotency",
                "pre-commit-audit",
                "dispatch",
                "post-commit-audit",
            ]);
    }

    [Fact]
    public async Task EquivalentDuplicateShouldReplayPriorOutcomeAndNeverDispatchAgain()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            idempotencyStore: idempotencyStore);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        ChatBotGatewayResult second = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        second.IsAccepted.ShouldBeTrue();
        second.Accepted.ShouldNotBeNull();
        second.Accepted.CommandId.ShouldBe(first.Accepted!.CommandId);
        second.Accepted.CorrelationId.ShouldBe(first.Accepted.CorrelationId);
        second.Accepted.TaskId.ShouldBe(first.Accepted.TaskId);
        second.Accepted.LifecycleState.ShouldBe(first.Accepted.LifecycleState);
        second.Accepted.AcceptedAt.ShouldBe(first.Accepted.AcceptedAt);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.Select(static envelope => envelope.StateTransition).ShouldBe(
            ["Received->Proposed", "Received->Proposed"]);
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(1);
    }

    [Fact]
    public async Task ConflictingDuplicateShouldReturnMetadataOnlyProblemAndSkipAuditAndDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            idempotencyStore: new ConflictingIdempotencyStore());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(409);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Conflict);
        result.Problem.Code.ShouldBe("idempotency_conflict_command_execution");
        result.Problem.Retryable.ShouldBeFalse();
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        Serialized(result.Problem).ShouldNotContain(BoundTenant, Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidLifecycleTransitionRecordsOnlyAnAttemptAndDoesNotReserveOrDispatch(bool attemptAvailable)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        var attempts = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink(attemptAvailable);
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            idempotencyStore: idempotency,
            lifecycleTransitionGuard: new FixedLifecycleTransitionGuard(
                LifecycleTransitionValidation.Invalid(new LifecycleTransitionDefinition("Received", "Associated"))),
            attempts: new(new FixedClock(), attempts));

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        result.Problem.Code.ShouldBe(LifecycleTransitionReasonCodes.InvalidTransition);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.Records.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
        if (attemptAvailable)
        {
            ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
            attempt.ActorId.ShouldBe(ActorId);
            attempt.ActorType.ShouldBe("human");
            attempt.CorrelationId.ShouldBe(CorrelationId);
            attempt.Decision.ShouldBe(ChatBotAttemptKind.InvalidTransition);
            attempt.ReasonCode.ShouldBe(LifecycleTransitionReasonCodes.InvalidTransition);
        }
        else
        {
            attempts.Records.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task AuditEnvelopeShouldUseGatewayComputedIdempotencyMetadata()
    {
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        ClaimsPrincipal principal = Principal(
            BoundTenant,
            new Claim("idempotency_key", "untrusted-secret-token"));
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(principal, new TenantScopedCommand(BoundTenant, "allowed-resource")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.IdempotencyKey != null && envelope.IdempotencyKey.Length == 64);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.IdempotencyKey != "untrusted-secret-token");
        JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .ShouldNotContain("untrusted-secret-token", Case.Insensitive);
    }

    [Fact]
    public static void CanonicalizationShouldNormalizePropertyOrderWhitespaceAndUnicode()
    {
        using JsonDocument first = JsonDocument.Parse(
            """
            { "name": "caf\u00e9", "items": [1, 2], "nested": { "b": true, "a": "x" } }
            """);
        using JsonDocument second = JsonDocument.Parse(
            """
            {
              "nested": { "a": "x", "b": true },
              "items": [ 1, 2 ],
              "name": "cafe\u0301"
            }
            """);
        using JsonDocument changed = JsonDocument.Parse(
            """
            { "name": "caf\u00e9", "items": [2, 1], "nested": { "b": true, "a": "x" } }
            """);
        using JsonDocument changedValue = JsonDocument.Parse(
            """
            { "name": "caf\u00e9", "items": [1, 2], "nested": { "b": true, "a": "y" } }
            """);

        string firstHash = CoarseIdempotencyCanonicalizer.HashCanonicalJson(first.RootElement);
        string secondHash = CoarseIdempotencyCanonicalizer.HashCanonicalJson(second.RootElement);
        string changedHash = CoarseIdempotencyCanonicalizer.HashCanonicalJson(changed.RootElement);
        string changedValueHash = CoarseIdempotencyCanonicalizer.HashCanonicalJson(changedValue.RootElement);

        secondHash.ShouldBe(firstHash);
        changedHash.ShouldNotBe(firstHash);
        changedValueHash.ShouldNotBe(firstHash);
    }

    [Fact]
    public async Task StateStoreEquivalentRepeatShouldMatchSingleSubmitEndState()
    {
        InMemoryCoarseIdempotencyStore store = new(new FixedClock());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult single = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        CoarseIdempotencyRecord storedAfterSingle = store.Records.Single();
        ChatBotGatewayResult repeat = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        CoarseIdempotencyRecord storedAfterRepeat = store.Records.Single();

        single.IsAccepted.ShouldBeTrue();
        repeat.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        storedAfterRepeat.ShouldBe(storedAfterSingle);
    }

    [Fact]
    public async Task DaprStateStoreShouldReplayCommittedDomainWhenIdentityOutcomeCasFails()
    {
        FakeCoarseIdempotencyStateClient state = new() { RejectIdentityOutcomeSaves = 3 };
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        ChatBotGatewayResult retry = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        retry.IsAccepted.ShouldBeTrue();
        retry.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DaprStateStoreShouldReserveCallerIdAfterSpecializedDomainReplay()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(
            BoundTenant,
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-send"),
            new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "authenticated-user-send"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxIdClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxOwnerClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.OwnMailboxMailSendClaim, "true"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-001")), TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-002"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult reusedId = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-003"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        reusedId.IsAccepted.ShouldBeFalse();
        reusedId.Problem.ShouldNotBeNull().Code.ShouldBe("idempotency_conflict_outbound_send");
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DaprStateStoreShouldRetainCallerOutcomeAfterGenericDomainWindowExpires()
    {
        MutableClock clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, clock);
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock, idempotencyStore: store);
        ClaimsPrincipal principal = Principal(BoundTenant);
        ChatBotCommandSubmission original = Submission(principal, new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(original, TestContext.Current.CancellationToken);
        clock.UtcNow = clock.UtcNow.AddSeconds(61);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(original, TestContext.Current.CancellationToken);
        ChatBotGatewayResult changed = await gateway.SubmitAsync(
            Submission(principal, new TenantScopedCommand(BoundTenant, "changed-resource")),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        changed.IsAccepted.ShouldBeFalse();
        changed.Problem.ShouldNotBeNull().Code.ShouldBe("idempotency_conflict_command_execution");
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DaprStateStoreShouldNotReserveCallerIdWhenDomainWriteFails()
    {
        FakeCoarseIdempotencyStateClient state = new() { RejectDomainSaves = 1 };
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult denied = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        ChatBotGatewayResult accepted = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        denied.IsAccepted.ShouldBeFalse();
        accepted.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(TaskId, false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(TaskId, true)]
    public async Task DaprStateStoreShouldReplayUnexpiredPreUpgradeGenericRecordByLegacyKey(string? historicalTaskId, bool competingReceipt)
    {
        FixedClock clock = new();
        FakeCoarseIdempotencyStateClient previousState = new();
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));
        CommandGateway priorGateway = Gateway(new RecordingDispatcher(),
            idempotencyStore: new DaprCoarseIdempotencyStore(previousState, clock));
        ChatBotGatewayResult prior = await priorGateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        CoarseIdempotencyRecord stored = previousState.DomainRecords.Single();
        CommandSubmissionResponse oldOutcome = stored.PriorOutcome!;
        oldOutcome.OperationId = null!;
        oldOutcome.TaskId = historicalTaskId;
        CoarseIdempotencyRecord legacy = stored with
        {
            CoarseKeyHash = stored.LegacyKeyHash!,
            IdentityKeyHash = null,
            CallerFingerprint = null,
            PriorOutcome = oldOutcome,
        };
        FakeCoarseIdempotencyStateClient upgradedState = new();
        upgradedState.SeedDomain(legacy);
        RecordingDispatcher upgradedDispatcher = new();
        InMemoryOperationStatusStore statuses = new();
        string? competingStatus = null;
        if (competingReceipt)
        {
            CommandGateway competingGateway = Gateway(new RecordingDispatcher(), clock: clock, operationStatusStore: statuses);
            ChatBotGatewayResult accepted = await competingGateway.SubmitAsync(
                Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "competing-resource"), commandId: TaskId),
                TestContext.Current.CancellationToken);
            accepted.Accepted.ShouldNotBeNull().OperationId.ShouldBe(TaskId);
            OperationStatusRecord current = (await statuses.TryGetAsync(BoundTenant, TaskId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
            competingStatus = JsonSerializer.Serialize(current);
        }
        CommandGateway upgradedGateway = Gateway(upgradedDispatcher, clock: clock,
            idempotencyStore: new DaprCoarseIdempotencyStore(upgradedState, clock), operationStatusStore: statuses);

        ChatBotGatewayResult replay = await upgradedGateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        ChatBotGatewayResult changed = await upgradedGateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "changed-resource")),
            TestContext.Current.CancellationToken);

        prior.IsAccepted.ShouldBeTrue();
        CommandSubmissionResponse receipt = replay.Accepted.ShouldNotBeNull();
        string expectedOperationId = string.IsNullOrWhiteSpace(historicalTaskId) ? submission.Request.CommandId : historicalTaskId;
        using JsonDocument wire = JsonDocument.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(receipt));
        JsonElement root = wire.RootElement;
        JsonElement priorWire = root.GetProperty("priorOutcome");
        foreach (JsonElement outcome in new[] { root, priorWire })
        {
            outcome.GetProperty("operationId").GetString().ShouldBe(expectedOperationId);
            bool hasTask = outcome.TryGetProperty("taskId", out JsonElement wireTask);
            hasTask.ShouldBe(!string.IsNullOrWhiteSpace(historicalTaskId));
            if (hasTask)
            {
                wireTask.GetString().ShouldBe(historicalTaskId);
            }
        }
        changed.IsAccepted.ShouldBeFalse();
        changed.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        changed.Problem.Code.ShouldBe(ChatBotMessageCodes.IdempotencyConflictCommandExecution);
        OperationStatusRecord persisted = (await statuses.TryGetAsync(BoundTenant, expectedOperationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        if (competingReceipt)
        {
            JsonSerializer.Serialize(persisted).ShouldBe(competingStatus);
        }
        else
        {
            persisted.CommandId.ShouldBe(submission.Request.CommandId);
            persisted.OperationId.ShouldBe(expectedOperationId);
            CommandSubmissionResponse persistedPrior = persisted.PriorOutcome.ShouldNotBeNull();
            persistedPrior.CommandId.ShouldBe(submission.Request.CommandId);
            persistedPrior.OperationId.ShouldBeNull();
            persistedPrior.TaskId.ShouldBe(historicalTaskId);
        }
        upgradedDispatcher.DispatchCount.ShouldBe(0);
    }

    [Fact]
    public async Task PendingPreUpgradeGenericRecordShouldBlockNewKeyAdmission()
    {
        FixedClock clock = new();
        ChatBotGatewayContext context = DirectContext(
            new TenantScopedCommand(BoundTenant, "allowed-resource"), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        CoarseIdempotencyRecord proposed = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(context, clock.UtcNow);
        CoarseIdempotencyRecord legacy = proposed with
        {
            CoarseKeyHash = proposed.LegacyKeyHash!,
            IdentityKeyHash = null,
            CallerFingerprint = null,
        };
        FakeCoarseIdempotencyStateClient state = new();
        state.SeedDomain(legacy);
        DaprCoarseIdempotencyStore store = new(state, clock);

        CoarseIdempotencyDecision decision = await store.RecordAdmissionAsync(context, TestContext.Current.CancellationToken);

        decision.Kind.ShouldBe(CoarseIdempotencyDecisionKind.RecoveryPending);
        state.DomainRecords.ShouldHaveSingleItem().ShouldBe(legacy);
        state.IdentityRecords.ShouldBeEmpty();
    }

    [Fact]
    public async Task DaprDomainConflictShouldNotStrandTheRejectedCallerId()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(reasonCode: "graph_throttled"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(reasonCode: "graph_token_expired"),
                origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult corrected = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(reasonCode: "graph_token_expired") with
                { FailedEventId = "01ARZ3NDEKTSV4RRFFQ69G5FC3" },
                origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        conflict.IsAccepted.ShouldBeFalse();
        corrected.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Fact]
    public async Task DaprAbortedAdmissionShouldReleaseCallerIdAndDomain()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        RecordingDispatcher dispatcher = new();
        ClaimsPrincipal principal = Principal(BoundTenant);
        CommandGateway blockedGateway = Gateway(dispatcher, idempotencyStore: store,
            auditWriter: new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() });
        CommandGateway readyGateway = Gateway(dispatcher, idempotencyStore: store);

        ChatBotGatewayResult blocked = await blockedGateway.SubmitAsync(
            Submission(principal, new TenantScopedCommand(BoundTenant, "first-resource")),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult accepted = await readyGateway.SubmitAsync(
            Submission(principal, new TenantScopedCommand(BoundTenant, "corrected-resource")),
            TestContext.Current.CancellationToken);

        blocked.IsAccepted.ShouldBeFalse();
        accepted.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task PendingSpecializedDomainShouldNotExpireBeforeItsOutcome()
    {
        MutableClock clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore durable = new(state, clock);
        InMemoryCoarseIdempotencyStore memory = new(clock);
        ChatBotGatewayContext first = DirectContext(AssociationDecisionCommand(), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        CoarseIdempotencyDecision owned = await durable.RecordAdmissionAsync(first, TestContext.Current.CancellationToken);
        owned.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        (await durable.PrepareDispatchAsync(owned.Metadata, PreparedOutcome(first, clock.UtcNow), TestContext.Current.CancellationToken)).ShouldBeTrue();
        ChatBotGatewayContext memoryContext = DirectContext(AssociationDecisionCommand(), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        CoarseIdempotencyDecision memoryOwned = await memory.RecordAdmissionAsync(memoryContext, TestContext.Current.CancellationToken);
        memoryOwned.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        (await memory.PrepareDispatchAsync(memoryOwned.Metadata, PreparedOutcome(memoryContext, clock.UtcNow), TestContext.Current.CancellationToken)).ShouldBeTrue();

        clock.UtcNow = clock.UtcNow.AddHours(25);
        ChatBotGatewayContext competing = DirectContext(AssociationDecisionCommand(projectId: "project-002"), "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        (await durable.RecordAdmissionAsync(competing, TestContext.Current.CancellationToken)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.Conflict);
        (await memory.RecordAdmissionAsync(DirectContext(AssociationDecisionCommand(projectId: "project-002"), "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.Conflict);
        state.DomainRecords.ShouldHaveSingleItem().PriorOutcome.ShouldBeNull();
        memory.Records.ShouldHaveSingleItem().PriorOutcome.ShouldBeNull();
    }

    [Fact]
    public async Task FailedConditionalAbortShouldReportFailureAndAllowLaterCleanup()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        ChatBotGatewayContext first = DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        CoarseIdempotencyDecision admission = await store.RecordAdmissionAsync(first, TestContext.Current.CancellationToken);
        admission.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);

        state.RejectDeletes = 3;
        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await store.AbortAdmissionAsync(admission.Metadata, TestContext.Current.CancellationToken).ConfigureAwait(true)).ConfigureAwait(true);
        state.RejectDeletes = 0;
        await store.AbortAdmissionAsync(admission.Metadata, TestContext.Current.CancellationToken);
        state.DomainRecords.ShouldBeEmpty();
        state.IdentityRecords.ShouldBeEmpty();

        ChatBotGatewayContext corrected = DirectContext(new TenantScopedCommand(BoundTenant, "corrected"), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        (await store.RecordAdmissionAsync(corrected, TestContext.Current.CancellationToken)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
    }

    [Theory]
    [InlineData("domain")]
    [InlineData("receipt")]
    [InlineData("identity")]
    public async Task AcknowledgementLossBeforeAdmissionShouldCleanOnlyItsOwnReservation(string failurePoint)
    {
        FakeCoarseIdempotencyStateClient state = new()
        {
            ThrowAfterPendingDomainSave = failurePoint == "domain",
            ThrowAfterReceiptReservationSave = failurePoint == "receipt",
            ThrowAfterIdentityClaimSave = failurePoint == "identity",
        };
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        object command = failurePoint == "receipt"
            ? AssociationDecisionCommand()
            : new TenantScopedCommand(BoundTenant, "before");
        ChatBotGatewayContext first = DirectContext(command, "01ARZ3NDEKTSV4RRFFQ69G5FAY");

        await Should.ThrowAsync<IOException>(async () =>
            await store.RecordAdmissionAsync(first, TestContext.Current.CancellationToken).ConfigureAwait(true));

        state.DomainRecords.ShouldBeEmpty();
        state.ReceiptRecords.ShouldBeEmpty();
        state.IdentityRecords.ShouldBeEmpty();
        ChatBotGatewayContext corrected = DirectContext(
            failurePoint == "receipt" ? AssociationDecisionCommand() : new TenantScopedCommand(BoundTenant, "corrected"),
            "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        (await store.RecordAdmissionAsync(corrected, TestContext.Current.CancellationToken)).Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbortCleanupShouldNotDeleteAReplacementReservation(bool committedReplacement)
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        CoarseIdempotencyDecision admission = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        admission.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        CoarseIdempotencyRecord original = state.DomainRecords.ShouldHaveSingleItem();
        CoarseIdempotencyRecord replacement = original with
        {
            ReservationId = Guid.NewGuid().ToString("N"),
            PriorOutcome = committedReplacement ? new CommandSubmissionResponse
            {
                CommandId = original.CommandId,
                CorrelationId = CorrelationId,
                OperationId = TaskId,
                LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
                AcceptedAt = original.CreatedAt,
            } : null,
        };
        state.ReplacePendingDomainOnNextDelete = replacement;

        await store.AbortAdmissionAsync(admission.Metadata, TestContext.Current.CancellationToken);

        state.DomainRecords.ShouldHaveSingleItem().ShouldBe(replacement);
        state.IdentityRecords.ShouldBeEmpty();
    }

    [Fact]
    public async Task MissingDomainAfterDispatchShouldKeepIdentityScopedReplayReceipt()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        ChatBotGatewayContext first = DirectContext(new TenantScopedCommand(BoundTenant, "allowed"), "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        CoarseIdempotencyDecision admission = await store.RecordAdmissionAsync(first, TestContext.Current.CancellationToken);
        state.RemoveDomain(admission.Metadata.CoarseKeyHash);
        CommandSubmissionResponse outcome = new()
        {
            CommandId = first.Submission.Request.CommandId,
            CorrelationId = first.Submission.CorrelationId,
            OperationId = first.Submission.TaskId!,
            TaskId = first.Submission.TaskId,
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
            AcceptedAt = new FixedClock().UtcNow,
        };

        await store.RecordOutcomeAsync(admission.Metadata, outcome, TestContext.Current.CancellationToken);
        state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        CoarseIdempotencyDecision replay = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "allowed"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        replay.Kind.ShouldBe(CoarseIdempotencyDecisionKind.ReplayPriorOutcome);
        replay.PriorOutcome.ShouldNotBeNull().OperationId.ShouldBe(outcome.OperationId);
    }

    [Fact]
    public async Task GatewayShouldAcceptIdentityScopedReceiptWhenDomainDisappearsAfterDispatch()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            string domainKey = state.DomainRecords.ShouldHaveSingleItem().CoarseKeyHash;
            state.RemoveDomain(domainKey);
        });
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()));
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        replay.Accepted.OperationId.ShouldBe(first.Accepted.ShouldNotBeNull().OperationId);
        dispatcher.DispatchCount.ShouldBe(1);
        state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
    }

    [Fact]
    public async Task FailedIdentityClaimShouldReconcileTransientConditionalDomainDelete()
    {
        FakeCoarseIdempotencyStateClient state = new() { RejectIdentityClaims = 1, RejectDeletes = 1 };
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        CoarseIdempotencyDecision first = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        first.Kind.ShouldBe(CoarseIdempotencyDecisionKind.RecoveryPending);
        state.DomainRecords.ShouldBeEmpty();
        state.IdentityRecords.ShouldBeEmpty();

        CoarseIdempotencyDecision corrected = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "corrected"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        corrected.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedPostDispatchOutcomeWritesShouldFailClosedWithoutSecondDispatch(bool auditAvailable)
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        RecordingAuditWriter audit = new()
        {
            PostCommitResult = auditAvailable
                ? AuditWriteResult.Success
                : AuditWriteResult.Unavailable(AuditFailureReasonCodes.PostCommitAuditFailed),
        };
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectDomainSaves = 3;
            state.RejectIdentityOutcomeSaves = 3;
        });
        CommandGateway gateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            replayQueue: replayQueue,
            alertSink: alertSink,
            auditWriter: audit);
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        ChatBotGatewayResult retry = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeFalse();
        first.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        retry.IsAccepted.ShouldBeTrue();
        retry.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
        state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        string expectedReason = auditAvailable ? "idempotency_outcome_unavailable" : "post_commit_evidence_unavailable";
        replayQueue.Intents.ShouldHaveSingleItem().ReasonCode.ShouldBe(expectedReason);
        replayQueue.Intents[0].AcceptedOutcome.ShouldNotBeNull().OperationId.ShouldBe(request.Request.CommandId);
        replayQueue.Intents[0].CoarseKeyHash.ShouldNotBeNullOrWhiteSpace();
        replayQueue.Intents[0].IdentityKeyHash.ShouldNotBeNullOrWhiteSpace();
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PostCommitAuditReconciliation);
        alertSink.Alerts.ShouldHaveSingleItem().Kind.ShouldBe(OperatorAlertKind.PostCommitAuditReconciliationRequired);
        alertSink.Alerts[0].ReasonCode.ShouldBe(expectedReason);
    }

    [Fact]
    public async Task MissingPrimaryDomainAfterSpecializedDispatchShouldReplayByDomainReceipt()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.RemoveDomain(state.DomainRecords.ShouldHaveSingleItem().CoarseKeyHash));
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui), TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        replay.Accepted.CommandId.ShouldBe(first.Accepted.ShouldNotBeNull().CommandId);
        state.DomainRecords.ShouldBeEmpty();
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task ExpiredReceiptShouldProtectPendingSpecializedPrimaryFromSecondDispatch()
    {
        MutableClock clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.RejectPrimaryOutcomeSaves = 3);
        CommandGateway gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = UiReviewer();

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui), TestContext.Current.CancellationToken);
        state.DomainRecords.ShouldHaveSingleItem().PriorOutcome.ShouldBeNull();
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();

        clock.UtcNow = clock.UtcNow.AddHours(25);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(principal, AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().CommandId.ShouldBe(first.Accepted.ShouldNotBeNull().CommandId);
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task OldCallerIdentityShouldReplayAfterSpecializedDomainKeyIsReused()
    {
        MutableClock clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = UiReviewer();
        ChatBotCommandSubmission original = Submission(principal, AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);

        ChatBotGatewayResult first = await gateway.SubmitAsync(original, TestContext.Current.CancellationToken);
        clock.UtcNow = clock.UtcNow.AddHours(25);
        ChatBotGatewayResult replacement = await gateway.SubmitAsync(
            Submission(principal, AssociationDecisionCommand(projectId: "project-002"), origin: ChatBotSurfaceOrigin.Ui,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), TestContext.Current.CancellationToken);
        ChatBotGatewayResult oldReplay = await gateway.SubmitAsync(original, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replacement.IsAccepted.ShouldBeTrue();
        oldReplay.IsAccepted.ShouldBeTrue();
        oldReplay.Accepted.ShouldNotBeNull().CommandId.ShouldBe(first.Accepted.ShouldNotBeNull().CommandId);
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Fact]
    public async Task FailedSpecializedDomainReceiptShouldRepairFromCallerIdentityBeforeReplay()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.RejectReceiptOutcomeSaves = 100);
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui), TestContext.Current.CancellationToken);
        ChatBotGatewayResult sameIdWhileUnavailable = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui), TestContext.Current.CancellationToken);
        ChatBotGatewayResult newIdWhileUnavailable = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), TestContext.Current.CancellationToken);
        state.RejectReceiptOutcomeSaves = 0;
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeFalse();
        first.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        sameIdWhileUnavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        newIdWhileUnavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        replay.IsAccepted.ShouldBeTrue();
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DifferentCallerIdShouldRemainReservedWhileDomainReceiptRepairIsBlocked()
    {
        using ManualResetEventSlim repairEntered = new(false);
        using ManualResetEventSlim releaseRepair = new(false);
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.RejectReceiptOutcomeSaves = 100);
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);
        ChatBotCommandSubmission original = Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);
        ChatBotCommandSubmission differentId = Submission(principal, RetryCommand(), origin: ChatBotSurfaceOrigin.Ui,
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");

        (await gateway.SubmitAsync(original, TestContext.Current.CancellationToken)).Problem.ShouldNotBeNull().Status.ShouldBe(503);
        state.RejectReceiptOutcomeSaves = 0;
        state.ReceiptOutcomeWriteEntered = repairEntered;
        state.ReceiptOutcomeWriteRelease = releaseRepair;
        state.BlockNextReceiptOutcomeWrite();
        Task<ChatBotGatewayResult> repairing = Task.Run(() => gateway.SubmitAsync(original, TestContext.Current.CancellationToken).AsTask());
        try
        {
            repairEntered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ShouldBeTrue();
            ChatBotGatewayResult concurrent = await gateway.SubmitAsync(differentId, TestContext.Current.CancellationToken);
            concurrent.IsAccepted.ShouldBeTrue();
            concurrent.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
            concurrent.Accepted.CommandId.ShouldBe(original.Request.CommandId);
            dispatcher.DispatchCount.ShouldBe(1);
        }
        finally
        {
            releaseRepair.Set();
        }

        ChatBotGatewayResult repaired = await repairing.ConfigureAwait(true);
        repaired.IsAccepted.ShouldBeTrue();
        repaired.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        state.ReceiptOutcomeWriteEntered = null;
        state.ReceiptOutcomeWriteRelease = null;
        ChatBotGatewayResult replay = await gateway.SubmitAsync(differentId, TestContext.Current.CancellationToken);
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().CommandId.ShouldBe(original.Request.CommandId);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DoubleOutcomeFailureShouldRemainRetryableAndRecoverWithoutRedispatch()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue queue = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            replayQueue: queue, auditWriter: audit, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        ChatBotGatewayResult first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        ChatBotGatewayResult stillUnavailable = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        first.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        stillUnavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        queue.Intents.ShouldHaveSingleItem().AcceptedOutcome.ShouldNotBeNull().OperationId.ShouldBe(request.Request.CommandId);
        AuditEnvelope receipt = audit.Envelopes.Single(static envelope => envelope.Phase == AuditCommitPhase.PostCommit);
        receipt.SourceEvidenceRefs.ShouldContain($"command:{request.Request.CommandId}");
        receipt.SourceEvidenceRefs.ShouldContain($"operation:{request.Request.CommandId}");
        string acceptedAtRef = $"accepted-at:{queue.Intents[0].AcceptedOutcome!.AcceptedAt.UtcDateTime:O}";
        acceptedAtRef.ShouldEndWith("Z");
        receipt.SourceEvidenceRefs.ShouldContain(acceptedAtRef);

        // The Z-suffixed token stays inside the safe-token charset, so compliance detail retains it.
        AuditMetadata.SafeOptionalToken(acceptedAtRef).ShouldBe(acceptedAtRef);

        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;
        ChatBotGatewayResult recovered = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        recovered.IsAccepted.ShouldBeTrue();
        recovered.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull();
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedAuditIntentShouldReconcileAfterDaprStoreInstanceReplacement(bool historicalTaskIdentity)
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue queue = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        DaprCoarseIdempotencyStore firstStore = new(state, new FixedClock());
        CommandGateway firstGateway = Gateway(dispatcher, idempotencyStore: firstStore,
            replayQueue: queue, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        ChatBotGatewayResult failedReceipt = await firstGateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        failedReceipt.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        AuditReplayIntent intent = queue.Intents.ShouldHaveSingleItem();
        if (historicalTaskIdentity)
        {
            // Reproduce the retained preparation and audit intent written by the historical gateway.
            state.UpdateStoredPreparation(HistoricalTaskBasedOutcome);
            intent = intent with { AcceptedOutcome = HistoricalTaskBasedOutcome(intent.AcceptedOutcome!) };
        }
        CommandSubmissionResponse expected = intent.AcceptedOutcome.ShouldNotBeNull();
        expected.OperationId.ShouldBe(historicalTaskIdentity ? request.TaskId : request.Request.CommandId);
        expected.TaskId.ShouldNotBe(expected.CommandId);
        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;

        DaprCoarseIdempotencyStore restartedStore = new(state, new FixedClock());
        (await restartedStore.ReconcileOutcomeAsync(intent, TestContext.Current.CancellationToken)).ShouldBeTrue();
        CommandGateway restartedGateway = Gateway(dispatcher, idempotencyStore: restartedStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotGatewayResult replay = await restartedGateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        replay.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(replay.Accepted.PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.DomainRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public async Task RetainedPostCommitAuditEnvelopeShouldReconstructOutcomeAfterStoreRestart(
        bool legacyOffsetSpelling, bool historicalTaskIdentity, bool preparedReceipt)
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        CommandGateway gateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            auditWriter: audit, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        (await gateway.SubmitAsync(request, TestContext.Current.CancellationToken)).Problem.ShouldNotBeNull().Status.ShouldBe(503);
        AuditEnvelope retained = audit.Envelopes.Single(static envelope => envelope.Phase == AuditCommitPhase.PostCommit);
        CommandSubmissionResponse expected = state.IdentityRecords.ShouldHaveSingleItem().DomainReservation!.PreparedOutcome.ShouldNotBeNull();
        if (historicalTaskIdentity)
        {
            // The historical post-commit envelope identifies the operation by its distinct task identity.
            state.UpdateStoredPreparation(HistoricalTaskBasedOutcome);
            expected = HistoricalTaskBasedOutcome(expected);
            retained = HistoricalTaskBasedEnvelope(retained, expected.OperationId);
        }
        expected.OperationId.ShouldBe(historicalTaskIdentity ? request.TaskId : request.Request.CommandId);
        expected.TaskId.ShouldNotBe(expected.CommandId);
        retained.SourceEvidenceRefs.ShouldContain(reference => reference.StartsWith("identity-key:", StringComparison.Ordinal));
        string acceptedAtRef = retained.SourceEvidenceRefs.Single(static reference => reference.StartsWith("accepted-at:", StringComparison.Ordinal));
        acceptedAtRef.ShouldEndWith("Z");
        if (legacyOffsetSpelling)
        {
            // Envelopes written before the Z-suffixed token used the "+00:00" round-trip spelling.
            string legacyRef = acceptedAtRef[..^1] + "+00:00";
            retained = retained with
            {
                SourceEvidenceRefs = [.. retained.SourceEvidenceRefs.Select(reference => reference == acceptedAtRef ? legacyRef : reference)],
            };
        }

        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;

        DaprCoarseIdempotencyStore restartedStore = new(state, new FixedClock());
        if (!preparedReceipt)
        {
            state.UpdateStoredPreparation(static _ => null);
            state.IdentityRecords.ShouldHaveSingleItem().DomainReservation!.PreparedOutcome.ShouldBeNull();
        }

        (await restartedStore.ReconcileOutcomeFromAuditAsync(retained, TestContext.Current.CancellationToken)).ShouldBeTrue();
        CommandGateway restartedGateway = Gateway(dispatcher, idempotencyStore: restartedStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotGatewayResult replay = await restartedGateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        replay.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(replay.Accepted.PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.DomainRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingSameIdRetryShouldAutomaticallyReconcileRetainedAuditAfterStoreReplacement(bool historicalUnpreparedReceipt)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FakeCoarseIdempotencyStateClient state = new();
        RecordingAuditWriter audit = new();
        DateTimeOffset acceptedAt = FixedClock.FixedUtcNow;
        DateTimeOffset reservedAt = acceptedAt.AddSeconds(-1);
        DateTimeOffset auditAt = acceptedAt.AddSeconds(1);
        MutableClock firstClock = new(acceptedAt);
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            firstClock.UtcNow = auditAt;
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);
        CommandGateway firstGateway = Gateway(dispatcher, clock: firstClock,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new MutableClock(reservedAt)),
            auditWriter: audit, commandAllowlist: new ChatBotSpineCommandAllowlist());

        (await firstGateway.SubmitAsync(request, token)).Problem.ShouldNotBeNull().Status.ShouldBe(503);
        AuditEnvelope retained = audit.GetPostCommitEnvelopes(BoundTenant, request.Request.CommandId).ShouldHaveSingleItem();
        CoarseIdempotencyRecord reservation = state.IdentityRecords.ShouldHaveSingleItem().DomainReservation.ShouldNotBeNull();
        reservation.CreatedAt.ShouldBe(reservedAt);
        CommandSubmissionResponse expected = reservation.PreparedOutcome.ShouldNotBeNull();
        expected.AcceptedAt.ShouldBe(acceptedAt);
        retained.Timestamp.ShouldBe(auditAt);
        retained.SourceEvidenceRefs.ShouldContain($"accepted-at:{acceptedAt.UtcDateTime:O}");
        RecordingAuditWriter recoveryHistory = audit;
        if (historicalUnpreparedReceipt)
        {
            expected = HistoricalTaskBasedOutcome(expected);
            recoveryHistory = new();
            await recoveryHistory.RecordPostCommitAsync(HistoricalTaskBasedEnvelope(retained, expected.OperationId), token);
            state.UpdateStoredPreparation(static _ => null);
            state.IdentityRecords.ShouldHaveSingleItem().DomainReservation!.PreparedOutcome.ShouldBeNull();
            state.DomainRecords.ShouldHaveSingleItem().PreparedOutcome.ShouldBeNull();
        }

        expected.OperationId.ShouldBe(historicalUnpreparedReceipt ? request.TaskId : request.Request.CommandId);
        MutableClock recoveryClock = new(auditAt.AddSeconds(1));
        InMemoryOperationStatusStore statuses = new();
        DaprCoarseIdempotencyStore restartedStore = new(state, recoveryClock, recoveryHistory,
            eventStore: historicalUnpreparedReceipt ? new DurableRecoveryEventStoreClient() : null);
        CommandGateway restartedGateway = Gateway(dispatcher, clock: recoveryClock, idempotencyStore: restartedStore,
            auditWriter: audit, operationStatusStore: statuses, commandAllowlist: new ChatBotSpineCommandAllowlist());

        if (!historicalUnpreparedReceipt)
        {
            ChatBotGatewayResult unavailable = await restartedGateway.SubmitAsync(request, token);
            unavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        }

        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;
        // The historical row has not used the replacement store yet, so it must recover from audit rather than its cache.
        ChatBotGatewayResult replay = await restartedGateway.SubmitAsync(request, token);

        replay.IsAccepted.ShouldBeTrue();
        CommandSubmissionResponse accepted = replay.Accepted.ShouldNotBeNull();
        AssertPreparedOutcome(accepted, expected);
        AssertPreparedOutcome(accepted.PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        AssertPreparedOutcome(state.DomainRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), expected);
        OperationStatusRecord status = (await statuses.TryGetAsync(BoundTenant, expected.OperationId, token)).ShouldNotBeNull();
        status.OperationId.ShouldBe(expected.OperationId);
        status.CommandId.ShouldBe(expected.CommandId);
        status.AcceptedAt.ShouldBe(acceptedAt);
        status.OriginalOperationId.ShouldBe(expected.OperationId);
        AssertPreparedOutcome(status.PriorOutcome.ShouldNotBeNull(), expected);
        string unusedKey = historicalUnpreparedReceipt ? expected.CommandId : request.TaskId.ShouldNotBeNull();
        unusedKey.ShouldNotBe(expected.OperationId);
        (await statuses.TryGetAsync(BoundTenant, unusedKey, token)).ShouldBeNull();

        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(false, "missing")]
    [InlineData(false, "duplicate")]
    public async Task PendingSameIdRetryWithoutUsableRetainedAuditShouldRemainRetryableAfterStoreReplacement(
        bool preparedReceipt, string? acceptanceEvidenceDefect)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FakeCoarseIdempotencyStateClient state = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);
        CommandGateway firstGateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            auditWriter: audit, commandAllowlist: new ChatBotSpineCommandAllowlist());
        (await firstGateway.SubmitAsync(request, token)).Problem.ShouldNotBeNull().Status.ShouldBe(503);

        string taskId = request.TaskId.ShouldNotBeNull();
        taskId.ShouldNotBe(request.Request.CommandId);
        CoarseIdempotencyRecord reservation = state.IdentityRecords.ShouldHaveSingleItem().DomainReservation.ShouldNotBeNull();
        reservation.DispatchState.ShouldBe(CoarseDispatchState.Dispatching);
        reservation.PreparedOutcome.ShouldNotBeNull();
        if (!preparedReceipt)
        {
            state.UpdateStoredPreparation(static _ => null);
            state.IdentityRecords.ShouldHaveSingleItem().DomainReservation!.PreparedOutcome.ShouldBeNull();
            state.DomainRecords.ShouldHaveSingleItem().PreparedOutcome.ShouldBeNull();
        }

        RecordingAuditWriter recoveryHistory = new();
        if (acceptanceEvidenceDefect is not null)
        {
            AuditEnvelope retained = HistoricalTaskBasedEnvelope(
                audit.GetPostCommitEnvelopes(BoundTenant, request.Request.CommandId).ShouldHaveSingleItem(), taskId);
            string acceptanceReference = retained.SourceEvidenceRefs
                .Single(static reference => reference.StartsWith("accepted-at:", StringComparison.Ordinal));
            string[] references = acceptanceEvidenceDefect switch
            {
                "missing" => [.. retained.SourceEvidenceRefs.Where(reference => reference != acceptanceReference)],
                "duplicate" => [.. retained.SourceEvidenceRefs, $"accepted-at:{retained.Timestamp.AddSeconds(1).UtcDateTime:O}"],
                _ => throw new ArgumentOutOfRangeException(nameof(acceptanceEvidenceDefect), acceptanceEvidenceDefect, null),
            };
            await recoveryHistory.RecordPostCommitAsync(retained with { SourceEvidenceRefs = references }, token);
        }

        string beforeRetry = state.SnapshotStoredRecords();
        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;
        InMemoryOperationStatusStore statuses = new();
        CommandGateway restartedGateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock(), recoveryHistory,
                eventStore: preparedReceipt ? null : new DurableRecoveryEventStoreClient()),
            operationStatusStore: statuses, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotGatewayResult retry = await restartedGateway.SubmitAsync(request, token);

        retry.IsAccepted.ShouldBeFalse();
        ProblemDetails problem = retry.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Type.ShouldBe(ChatBotProblemTypes.DependencyUnavailable);
        problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.Retryable.ShouldBeTrue();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
        state.SnapshotStoredRecords().ShouldBe(beforeRetry);
        (await statuses.TryGetAsync(BoundTenant, request.Request.CommandId, token)).ShouldBeNull();
        (await statuses.TryGetAsync(BoundTenant, taskId, token)).ShouldBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task ThrownPostDispatchStateReadsShouldReturnSafeProblemAndRecover()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.ThrowReads = 100);
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        ChatBotGatewayResult first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        ChatBotGatewayResult unavailable = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        first.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        unavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        state.ThrowReads = 0;
        (await gateway.SubmitAsync(request, TestContext.Current.CancellationToken)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task ThrownPostDispatchStateWritesShouldKeepRetryableReceipt()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue queue = new();
        RecordingDispatcher dispatcher = new(onDispatch: () => state.ThrowOutcomeWrites = 100);
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            replayQueue: queue, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        ChatBotGatewayResult first = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        ChatBotGatewayResult stillUnavailable = await gateway.SubmitAsync(request, TestContext.Current.CancellationToken);
        first.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        stillUnavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        queue.Intents.ShouldHaveSingleItem().AcceptedOutcome.ShouldNotBeNull().CommandId.ShouldBe(request.Request.CommandId);
        state.ThrowOutcomeWrites = 0;
        (await gateway.SubmitAsync(request, TestContext.Current.CancellationToken)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task ConcurrentSpecializedCommandsWithOneCallerIdShouldDispatchOnce()
    {
        using Barrier barrier = new(2);
        FakeCoarseIdempotencyStateClient state = new() { IdentityClaimBarrier = barrier };
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
        ChatBotCommandSubmission first = Submission(principal, RetryCommand() with { FailedEventId = "01ARZ3NDEKTSV4RRFFQ69G5FC3" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: commandId);
        ChatBotCommandSubmission second = Submission(principal, RetryCommand() with { FailedEventId = "01ARZ3NDEKTSV4RRFFQ69G5FC4" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: commandId);

        ChatBotGatewayResult[] results = await Task.WhenAll(
            Task.Run(() => gateway.SubmitAsync(first, TestContext.Current.CancellationToken).AsTask()),
            Task.Run(() => gateway.SubmitAsync(second, TestContext.Current.CancellationToken).AsTask()));

        results.Count(static result => result.IsAccepted).ShouldBe(1);
        results.Count(static result => result.Problem?.Status == 409).ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(1);
        state.IdentityRecords.ShouldHaveSingleItem();
    }

    [Fact]
    public void ProductionDaprConditionalWritesShouldUseStrongFirstWriteOptions()
    {
        System.Reflection.FieldInfo field = typeof(DaprCoarseIdempotencyStateClient).GetField(
            "StateOptions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).ShouldNotBeNull();
        Dapr.Client.StateOptions options = field.GetValue(null).ShouldBeOfType<Dapr.Client.StateOptions>();
        options.Consistency.ShouldBe(Dapr.Client.ConsistencyMode.Strong);
        options.Concurrency.ShouldBe(Dapr.Client.ConcurrencyMode.FirstWrite);
    }

    [Fact]
    public async Task ProductionDaprIdentitySaveShouldAdmitOneStrongFirstWriteWinner()
    {
        using Barrier barrier = new(2);
        ConditionalDaprStateClient dapr = new() { IdentityCreateBarrier = barrier };
        DaprCoarseIdempotencyStore store = new(dapr, new FixedClock(), new RecordingAuditWriter());
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: store, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ClaimsPrincipal principal = Principal(BoundTenant);
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
        ChatBotCommandSubmission first = Submission(principal, RetryCommand() with { FailedEventId = "01ARZ3NDEKTSV4RRFFQ69G5FC3" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: commandId);
        ChatBotCommandSubmission second = Submission(principal, RetryCommand() with { FailedEventId = "01ARZ3NDEKTSV4RRFFQ69G5FC4" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: commandId);

        ChatBotGatewayResult[] results = await Task.WhenAll(
            Task.Run(() => gateway.SubmitAsync(first, TestContext.Current.CancellationToken).AsTask()),
            Task.Run(() => gateway.SubmitAsync(second, TestContext.Current.CancellationToken).AsTask()));

        results.Count(static result => result.IsAccepted).ShouldBe(1);
        results.Count(static result => result.Problem?.Status == 409).ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(1);
        dapr.IdentitySaves.ShouldNotBeEmpty();
        foreach (ConditionalDaprStateClient.IdentitySave save in dapr.IdentitySaves)
        {
            save.StoreName.ShouldBe("chatbot-statestore");
            save.Options.ShouldNotBeNull();
            save.Options.Consistency.ShouldBe(Dapr.Client.ConsistencyMode.Strong);
            save.Options.Concurrency.ShouldBe(Dapr.Client.ConcurrencyMode.FirstWrite);
        }

        dapr.IdentitySaves.Count(static save => string.IsNullOrEmpty(save.Etag) && save.Saved).ShouldBe(1);
    }

    [Fact]
    public async Task FailedAbortCleanupShouldAdmitTheCorrectedCommandAfterTheStoreRecovers()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        CoarseIdempotencyDecision admission = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        admission.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        string originalReservation = state.DomainRecords.ShouldHaveSingleItem().ReservationId.ShouldNotBeNull();

        state.RejectDeletes = 3;
        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await store.AbortAdmissionAsync(admission.Metadata, TestContext.Current.CancellationToken).ConfigureAwait(true));
        state.DomainRecords.ShouldNotBeEmpty();
        state.IdentityRecords.ShouldNotBeEmpty();

        state.RejectDeletes = 0;
        CoarseIdempotencyDecision corrected = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "corrected"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);

        corrected.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        state.DomainRecords.ShouldHaveSingleItem().ReservationId.ShouldNotBe(originalReservation);
        state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldBeNull();
    }

    [Fact]
    public async Task FailedAbortCleanupShouldNotDeleteAReplacementReservation()
    {
        FakeCoarseIdempotencyStateClient state = new();
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        CoarseIdempotencyDecision admission = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);
        admission.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        state.RejectDeletes = 3;
        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await store.AbortAdmissionAsync(admission.Metadata, TestContext.Current.CancellationToken).ConfigureAwait(true));

        const string replacementReservation = "replacement-reservation";
        state.ReplaceStoredReservation(replacementReservation);
        state.RejectDeletes = 0;
        CoarseIdempotencyDecision retry = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "corrected"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);

        retry.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Conflict);
        state.DomainRecords.ShouldHaveSingleItem().ReservationId.ShouldBe(replacementReservation);
        state.IdentityRecords.ShouldHaveSingleItem().DomainReservation.ShouldNotBeNull().ReservationId.ShouldBe(replacementReservation);
    }

    [Fact]
    public async Task AcknowledgementLossCleanupFailureShouldReleaseOnTheNextAdmission()
    {
        FakeCoarseIdempotencyStateClient state = new()
        {
            ThrowAfterIdentityClaimSave = true,
            RejectDeletes = 3,
        };
        DaprCoarseIdempotencyStore store = new(state, new FixedClock());
        await Should.ThrowAsync<IOException>(async () =>
            await store.RecordAdmissionAsync(
                DirectContext(new TenantScopedCommand(BoundTenant, "before"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
                TestContext.Current.CancellationToken).ConfigureAwait(true));
        state.IdentityRecords.ShouldNotBeEmpty();

        state.RejectDeletes = 0;
        CoarseIdempotencyDecision corrected = await store.RecordAdmissionAsync(
            DirectContext(new TenantScopedCommand(BoundTenant, "corrected"), "01ARZ3NDEKTSV4RRFFQ69G5FAY"),
            TestContext.Current.CancellationToken);

        corrected.Kind.ShouldBe(CoarseIdempotencyDecisionKind.Proceed);
        state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldBeNull();
        state.DomainRecords.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task FailedFallbackAuditShouldRestoreTheQueuedOutcomeOnTheNextStore()
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue queue = new();
        RecordingAuditWriter audit = new()
        {
            PostCommitResult = AuditWriteResult.Unavailable(AuditFailureReasonCodes.PostCommitAuditFailed),
        };
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        CommandGateway firstGateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock(), audit),
            replayQueue: queue,
            auditWriter: audit,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: ChatBotSurfaceOrigin.Ui);

        (await firstGateway.SubmitAsync(request, TestContext.Current.CancellationToken)).Problem.ShouldNotBeNull().Status.ShouldBe(503);
        queue.Intents.ShouldHaveSingleItem().AcceptedOutcome.ShouldNotBeNull();
        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;

        CommandGateway restartedGateway = Gateway(dispatcher,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock(), new RecordingAuditWriter()),
            replayQueue: queue,
            auditWriter: new RecordingAuditWriter(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotGatewayResult replay = await restartedGateway.SubmitAsync(request, TestContext.Current.CancellationToken);

        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted.ShouldNotBeNull().PriorOutcome.ShouldNotBeNull().CommandId.ShouldBe(request.Request.CommandId);
        dispatcher.DispatchCount.ShouldBe(1);
        state.ReceiptRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
    }

    private static ChatBotGatewayContext DirectContext(object command, string commandId)
    {
        ClaimsPrincipal principal = command is Contracts.Commands.AssociateEmailToProject or Contracts.Commands.CorrectEmailProjectAssociation
            ? UiReviewer()
            : Principal(BoundTenant);
        return new ChatBotGatewayContext(
            Submission(principal, command, commandId: commandId),
            new ChatBotAuthenticatedActor(ActorId, principal),
            new ChatBotTenantBinding(BoundTenant));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetentionConfigurationChangeAuditIncludesSnapshotAndWindowEvidence(bool postCommit)
    {
        AuditCommitPhase phase = postCommit ? AuditCommitPhase.PostCommit : AuditCommitPhase.PreCommit;
        ContractSubmitRetentionConfigurationChange command = RetentionConfigurationChangeCommand();
        AuditEnvelope envelope = ConfigurationChangeEnvelope(command, phase, "compliance-admin");

        envelope.Phase.ShouldBe(phase);
        AssertOnlyApprovedConfigurationEvidence(envelope,
        [
            "admin-operation:submit-retention-change", "admin-scope:compliance", "retention-change:retention-change-001",
            "retention-snapshot:retention-snapshot-current", "retention-snapshot:retention-snapshot-proposed",
            "retention-old-fingerprint:sha256:oldretentionfingerprint001", "retention-new-fingerprint:sha256:newretentionfingerprint001",
            $"retention-class:{ComplianceRetentionClassIds.SourceEmailMetadata}", $"retention-class:{ComplianceRetentionClassIds.AuditRecords}",
            "retention-window:source-email-metadata-window", "retention-window:audit-records-window",
            "admin-role:compliance-admin", "policy-snapshot:policy-snapshot-admin-v1", "reason:compliance-retention-update",
        ]);

        AssertMetadataOnlyAudit(envelope,
        [
            nameof(ContractRetentionWindow.WindowDays), "audit envelope", "project name", "mailbox body", "message subject",
            "provider payload", "prompt", "raw claim", "secret",
            .. command.ChangeSet.Windows.Select(window => JsonSerializer.Serialize(window.WindowDays)),
        ]);
    }

    [Fact]
    public void RetentionConfigurationAuditOutagePreservesThePreCommitReplayIdentity()
    {
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string coarseKey = "retention-replay-key";
        DateTimeOffset now = new FixedClock().UtcNow;
        ChatBotGatewayContext context = DirectContext(RetentionConfigurationChangeCommand(), commandId);
        context.SetIdempotency(CoarseIdempotencyMetadata.UnsafeCreateForTesting(
            "command-execution", coarseKey, "retention-equivalence-key", now.AddMinutes(1)));
        AuditEnvelope envelope = AuditEnvelopeFactory.PreCommit(
            context,
            new LifecycleTransitionDefinition(LifecycleStates.Received, LifecycleStates.Proposed),
            now);

        AuditReplayIntent intent = AuditReplayIntent.ForPreCommitReplay(envelope, AuditFailureReasonCodes.AuditUnavailable, now);

        intent.Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        intent.CommandName.ShouldBe(typeof(ContractSubmitRetentionConfigurationChange).Name);
        intent.ReasonCode.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        intent.TenantId.ShouldBe(BoundTenant);
        intent.ActorId.ShouldBe(ActorId);
        intent.ResourceId.ShouldBe(commandId);
        intent.CorrelationId.ShouldBe(CorrelationId);
        intent.IdempotencyKey.ShouldBe(coarseKey);
        intent.AcceptedOutcome.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InventoryChangeAuditIncludesSnapshotAndClassificationEvidence(bool postCommit)
    {
        AuditCommitPhase phase = postCommit ? AuditCommitPhase.PostCommit : AuditCommitPhase.PreCommit;
        SubmitDataClassInventoryChange command = DataClassInventoryChangeCommand();
        AuditEnvelope envelope = ConfigurationChangeEnvelope(command, phase, "compliance-admin");

        envelope.Phase.ShouldBe(phase);
        foreach (string reference in new[]
        {
            "admin-operation:submit-data-class-inventory-change", "admin-scope:compliance", "inventory-change:inventory-change-001",
            "inventory-snapshot:inventory-snapshot-current", "inventory-snapshot:inventory-snapshot-proposed",
            "inventory-old-fingerprint:sha256:oldinventoryfingerprint001", "inventory-new-fingerprint:sha256:newinventoryfingerprint001",
            "admin-role:compliance-admin", "policy-snapshot:policy-snapshot-admin-v1", "reason:data-class-inventory-update",
        })
        {
            envelope.SourceEvidenceRefs.ShouldContain(reference);
        }

        foreach (var classification in command.ChangeSet.Classifications)
        {
            envelope.SourceEvidenceRefs.ShouldContain($"data-class:{classification.DataClassId}");
            envelope.SourceEvidenceRefs.ShouldContain($"retention-class:{classification.RetentionClassId}");
            envelope.SourceEvidenceRefs.ShouldContain($"owner-role:{classification.OwnerRole}");
            envelope.SourceEvidenceRefs.ShouldContain($"deletion-behavior:{classification.DeletionBehavior}");
            envelope.SourceEvidenceRefs.ShouldContain($"export-eligibility:{classification.ExportEligibility}");
            envelope.SourceEvidenceRefs.ShouldContain($"redaction-sensitivity:{classification.RedactionSensitivity}");
        }

        AssertMetadataOnlyAudit(envelope, "mailbox body", "project name", "secret");
    }

    /// <summary>Both audit factories preserve approved policy evidence while omitting raw command content.</summary>
    [Theory]
    [InlineData(nameof(SubmitNotificationRoutingChange), false)]
    [InlineData(nameof(SubmitNotificationRoutingChange), true)]
    [InlineData(nameof(SubmitEscalationPolicyChange), false)]
    [InlineData(nameof(SubmitEscalationPolicyChange), true)]
    [InlineData(nameof(Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange), false)]
    [InlineData(nameof(Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange), true)]
    [InlineData(nameof(ContractSubmitMailboxConfigurationChange), false)]
    [InlineData(nameof(ContractSubmitMailboxConfigurationChange), true)]
    public void ConfigurationChangeAuditIncludesSafeEvidenceWithoutRawContent(string commandType, bool postCommit)
    {
        (object Command, string AdminRole, string[] References, string[] RuleReferences, string[] Excluded) fixture = commandType switch
        {
            nameof(SubmitNotificationRoutingChange) => (NotificationRoutingChangeCommand(), "policy-admin",
            [
                "admin-role:policy-admin", "admin-operation:notification-routing-edit", "admin-scope:policy",
                "notification-routing-change:routing-change-001", "notification-routing-source-version:4",
                "routing-snapshot:routing-snapshot-current", "routing-snapshot:routing-snapshot-proposed",
                "policy-snapshot:routing-snapshot-current", "policy-snapshot:routing-snapshot-proposed",
                "routing-old-fingerprint:sha256:routingold", "routing-new-fingerprint:sha256:routingnew", "reason:routing-update",
            ],
            [
                "notification-state-class:review-needed", "notification-scope:see-only", "recipient-role:operations-admin", "notification-channel:in-app",
                "notification-state-class:approval-pending", "notification-scope:policy", "recipient-role:policy-admin", "notification-channel:email",
                "notification-state-class:failure", "notification-scope:operate", "recipient-role:operations-admin", "notification-channel:operator-alert",
            ], ["stateClass", "recipientRole", "secret", "address"]),
            nameof(SubmitEscalationPolicyChange) => (EscalationPolicyChangeCommand(), "policy-admin",
            [
                "admin-role:policy-admin", "admin-operation:escalation-policy-edit", "admin-scope:policy",
                "escalation-policy-change:escalation-change-001", "escalation-policy-source-version:4",
                "escalation-snapshot:escalation-snapshot-current", "escalation-snapshot:escalation-snapshot-proposed",
                "escalation-old-fingerprint:sha256:escalationold", "escalation-new-fingerprint:sha256:escalationnew", "reason:escalation-update",
            ],
            [
                "escalation-state-class:review-needed", "escalation-scope:see-only", "escalation-severity:high",
                "escalation-target-role:operations-admin", "escalation-channel:in-app", "escalation-age-threshold-seconds:86400",
                "escalation-state-class:approval-pending", "escalation-scope:policy", "escalation-severity:medium",
                "escalation-target-role:policy-admin", "escalation-channel:email", "escalation-age-threshold-seconds:43200",
                "escalation-state-class:failure", "escalation-scope:operate", "escalation-severity:high",
                "escalation-target-role:operations-admin", "escalation-channel:operator-alert", "escalation-age-threshold-seconds:3600",
            ], ["stateClass", "ageThresholdSeconds", "secret", "address"]),
            nameof(Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange) => (TenantPolicyChangeCommand(), "policy-admin",
            [
                "admin-role:policy-admin", "admin-operation:submit-policy-change", "admin-scope:policy",
                "policy-change:policy-change-001", "policy-source-version:8",
                "policy-snapshot:policy-snapshot-current", "policy-snapshot:policy-snapshot-proposed",
                "policy-old-fingerprint:old-fingerprint-001", "policy-new-fingerprint:new-fingerprint-001",
                "policy-knob:association.t-high", "reason:security-owner-request",
            ], [], [JsonSerializer.Serialize(ProposedTenantPolicyThreshold), "project-alpha", "mailbox body", "provider payload", "raw claim", "bearer"]),
            nameof(ContractSubmitMailboxConfigurationChange) => (MailboxConfigurationChangeCommand(), "mailbox-admin",
            [
                "admin-role:mailbox-admin", "admin-operation:mailbox-config-change", "admin-scope:mailbox",
                "mailbox-change:mailbox-change-001", "mailbox-config:mailbox-config-current", "mailbox-config:mailbox-config-proposed",
                "mailbox-config-source-version:8", "mailbox-config:mailbox-pattern-001",
                "mailbox-source:controlled-mailbox-001", "mailbox-routing-rule:routing-rule-001",
                "provider-connection:provider-connection-001", "permission-status:permission-status-001", "permission-evidence:graph-permission-evidence-001",
                "mailbox-old-fingerprint:sha256:oldfingerprint001", "mailbox-new-fingerprint:sha256:newfingerprint001",
                "reason:mailbox-admin-update",
            ], [], ["Mail.Read", "sha256:credentialfingerprint001", "route-project-intake", "mailbox body", "message subject", "provider payload", "raw claim", "bearer", "refresh token"]),
            _ => throw new ArgumentOutOfRangeException(nameof(commandType), commandType, null),
        };
        AuditCommitPhase phase = postCommit ? AuditCommitPhase.PostCommit : AuditCommitPhase.PreCommit;
        AuditEnvelope envelope = ConfigurationChangeEnvelope(fixture.Command, phase, fixture.AdminRole);

        envelope.Phase.ShouldBe(phase);
        envelope.CommandName.ShouldBe(fixture.Command.GetType().Name);
        AssertOnlyApprovedConfigurationEvidence(envelope, [.. fixture.References, .. fixture.RuleReferences]);

        if (fixture.RuleReferences.Length > 0)
        {
            HashSet<string> ruleKinds = fixture.RuleReferences.Select(EvidenceKind).ToHashSet(StringComparer.Ordinal);
            envelope.SourceEvidenceRefs.Where(reference => ruleKinds.Contains(EvidenceKind(reference)))
                .ShouldBe(fixture.RuleReferences, ignoreOrder: false);
        }

        string[] excluded = fixture.Command is ContractSubmitMailboxConfigurationChange mailbox
            ? [.. fixture.Excluded, .. mailbox.ChangeSet.MonitoredPatterns.Select(pattern => pattern.SourceContext)]
            : fixture.Excluded;
        AssertMetadataOnlyAudit(envelope, excluded);

        static string EvidenceKind(string reference)
        {
            int separator = reference.IndexOf(':', StringComparison.Ordinal);
            return separator < 0 ? reference : reference[..separator];
        }
    }

    private static void AssertOnlyApprovedConfigurationEvidence(AuditEnvelope envelope, IReadOnlyList<string> configurationReferences)
    {
        bool postCommit = envelope.Phase == AuditCommitPhase.PostCommit;
        string phase = postCommit ? "post-commit" : "pre-commit";
        List<string> expected = [$"command:{ConfigurationAuditCommandId}", $"correlation:{CorrelationId}", $"phase:{phase}", .. configurationReferences];
        if (postCommit)
        {
            expected.Add($"operation:{ConfigurationAuditCommandId}");
            expected.Add($"accepted-at:{FixedClock.FixedUtcNow.UtcDateTime:O}");
        }

        envelope.SourceEvidenceRefs.Order(StringComparer.Ordinal).ShouldBe(expected.Order(StringComparer.Ordinal), ignoreOrder: false);
    }

    private static void AssertMetadataOnlyAudit(AuditEnvelope envelope, params string[] excluded)
    {
        envelope.RedactionDecision.ShouldBe("metadata_only");
        string serialized = JsonSerializer.Serialize(envelope, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("changeSet", Case.Insensitive);
        foreach (string sentinel in excluded)
        {
            serialized.ShouldNotContain(sentinel, Case.Insensitive);
        }
    }

    private static AuditEnvelope ConfigurationChangeEnvelope(object command, AuditCommitPhase phase, string adminRole)
    {
        ClaimsPrincipal principal = AdminPrincipal(adminRole);
        ChatBotGatewayContext context = new(Submission(principal, command, commandId: ConfigurationAuditCommandId),
            new ChatBotAuthenticatedActor(ActorId, principal), new ChatBotTenantBinding(BoundTenant));
        DateTimeOffset now = new FixedClock().UtcNow;
        LifecycleTransitionDefinition transition = new(LifecycleStates.Received, LifecycleStates.Proposed);
        return phase == AuditCommitPhase.PreCommit
            ? AuditEnvelopeFactory.PreCommit(context, transition, now)
            : AuditEnvelopeFactory.PostCommit(context, new ChatBotDispatchResult(now), transition, now);
    }

    [Fact]
    public async Task PreCommitAuditUnavailableShouldQueueReplayAlertAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Internal_error);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        result.Problem.Retryable.ShouldBeTrue();
        result.Problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Count.ShouldBe(1);
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents[0].ReasonCode.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        alertSink.Alerts.Count.ShouldBe(1);
        alertSink.Alerts[0].Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
        auditWriter.Envelopes.Count.ShouldBe(1);
        auditWriter.Envelopes[0].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task AdminQueueOperationPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("operations-admin"), AdminQueueOperationCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents.Single().CommandName.ShouldBe(nameof(ExecuteAdminQueueOperation));
        alertSink.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-operation:retry");
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:operate");
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-queue:queue:failure");
    }

    [Fact]
    public async Task AdminQueueOperationAuditRefsShouldRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), AdminQueueOperationCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:operations-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:retry");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:operate");
            envelope.SourceEvidenceRefs.ShouldContain("admin-queue:queue:failure");
            envelope.SourceEvidenceRefs.ShouldContain("admin-item-count:2");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:item:001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("file-secret.txt", Case.Insensitive);
        serialized.ShouldNotContain("project-alpha", Case.Insensitive);
        serialized.ShouldNotContain("evidence content", Case.Insensitive);
    }

    [Fact]
    public async Task NotificationRoutingChangeMustDenyBeforePreCommitAuditEvenWhenThatWriterIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), NotificationRoutingChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public async Task NotificationRoutingChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), NotificationRoutingChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("routing-snapshot-current");
        serialized.ShouldNotContain("routing-snapshot-proposed");
        serialized.ShouldNotContain("sha256:routingnew");
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("address", Case.Insensitive);
    }

    private static SubmitNotificationRoutingChange NotificationRoutingChangeCommand()
        => new(
            "routing-change-001",
            "routing-snapshot-current",
            "routing-snapshot-proposed",
            4,
            new NotificationRoutingChangeSet(
            [
                new NotificationRoutingEntry(NotificationStateClass.ReviewNeeded, AdminScope.SeeOnly, AdminRole.OperationsAdmin, NotificationChannel.InApp),
                new NotificationRoutingEntry(NotificationStateClass.ApprovalPending, AdminScope.Policy, AdminRole.PolicyAdmin, NotificationChannel.Email),
                new NotificationRoutingEntry(NotificationStateClass.Failure, AdminScope.Operate, AdminRole.OperationsAdmin, NotificationChannel.OperatorAlert),
            ]),
            "routing-update",
            "admin-requester",
            NotificationRoutingSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "sha256:routingold",
            "sha256:routingnew");

    [Fact]
    public async Task EscalationPolicyChangeMustDenyBeforePreCommitAuditEvenWhenThatWriterIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(dispatcher, authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter, replayQueue: replayQueue, alertSink: alertSink, commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), EscalationPolicyChangeCommand()), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public async Task EscalationPolicyChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(new RecordingDispatcher(), authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter, commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), EscalationPolicyChangeCommand()), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("escalation-snapshot-current");
        serialized.ShouldNotContain("escalation-snapshot-proposed");
        serialized.ShouldNotContain("sha256:escalationnew");
    }

    private static SubmitEscalationPolicyChange EscalationPolicyChangeCommand()
        => new(
            "escalation-change-001",
            "escalation-snapshot-current",
            "escalation-snapshot-proposed",
            4,
            new EscalationPolicyChangeSet(
            [
                new EscalationPolicyEntry(NotificationStateClass.ReviewNeeded, AdminScope.SeeOnly, 86400, EscalationSeverity.High, AdminRole.OperationsAdmin, NotificationChannel.InApp),
                new EscalationPolicyEntry(NotificationStateClass.ApprovalPending, AdminScope.Policy, 43200, EscalationSeverity.Medium, AdminRole.PolicyAdmin, NotificationChannel.Email),
                new EscalationPolicyEntry(NotificationStateClass.Failure, AdminScope.Operate, 3600, EscalationSeverity.High, AdminRole.OperationsAdmin, NotificationChannel.OperatorAlert),
            ]),
            "escalation-update",
            "admin-requester",
            EscalationPolicySchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "sha256:escalationold",
            "sha256:escalationnew");

    [Fact]
    public async Task OperationalQueueAssignmentAuditRefsShouldRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("operations-admin"), OperationalQueueAssignmentCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:operations-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:assign");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:operate");
            envelope.SourceEvidenceRefs.ShouldContain("admin-queue:queue:ambiguous");
            envelope.SourceEvidenceRefs.ShouldContain("queue-family:ambiguous-association");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:item:ambiguous-001");
            envelope.SourceEvidenceRefs.ShouldContain("queue-assignee:admin:reviewer-a");
            envelope.SourceEvidenceRefs.ShouldContain("queue-reviewer:admin:operator-a");
            envelope.SourceEvidenceRefs.ShouldContain("queue-previous-assignee:admin:reviewer-b");
            envelope.SourceEvidenceRefs.ShouldContain("admin-item-count:1");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:operator-assign");
            envelope.SourceEvidenceRefs.ShouldContain("redaction:metadata_only");
            envelope.SourceEvidenceRefs.ShouldContain("queue-source-version:12");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("Project Alpha", Case.Insensitive);
        serialized.ShouldNotContain("evidence content", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
    }

    [Theory]
    [InlineData(AdminQueueOperation.Claim, "claim", "operator-claim")]
    [InlineData(AdminQueueOperation.Assign, "assign", "operator-assign")]
    [InlineData(AdminQueueOperation.Prioritize, "prioritize", "operator-prioritize")]
    public async Task OperationalQueueMetadataOperationsShouldAuditOnlySafeRefs(AdminQueueOperation operation, string operationToken, string reasonCode)
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("operations-admin"), OperationalQueueCommand(operation)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:operations-admin");
            envelope.SourceEvidenceRefs.ShouldContain($"admin-operation:{operationToken}");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:operate");
            envelope.SourceEvidenceRefs.ShouldContain("admin-queue:queue:ambiguous");
            envelope.SourceEvidenceRefs.ShouldContain("queue-family:ambiguous-association");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:item:ambiguous-001");
            envelope.SourceEvidenceRefs.ShouldContain("admin-item-count:1");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain($"reason:{reasonCode}");
            envelope.SourceEvidenceRefs.ShouldContain("redaction:metadata_only");
            envelope.SourceEvidenceRefs.ShouldContain("queue-source-version:12");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("Project Alpha", Case.Insensitive);
        serialized.ShouldNotContain("restricted@example.com", Case.Insensitive);
        serialized.ShouldNotContain("raw provider payload", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
    }

    [Theory]
    [InlineData(AdminQueueOperation.Claim)]
    [InlineData(AdminQueueOperation.Assign)]
    [InlineData(AdminQueueOperation.Prioritize)]
    public async Task OperationalQueueMetadataOperationsShouldFailClosedWhenPreCommitAuditUnavailable(AdminQueueOperation operation)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("operations-admin"), OperationalQueueCommand(operation)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents.Single().CommandName.ShouldBe(nameof(ExecuteAdminQueueOperation));
        alertSink.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain($"admin-operation:{AdminQueueOperations.ToWireValue(operation)}");
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:operate");
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("queue-family:ambiguous-association");
    }

    [Fact]
    public async Task TenantPolicyChangeMustDenyBeforePreCommitAuditEvenWhenThatWriterIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(dispatcher, authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter, replayQueue: replayQueue, commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), TenantPolicyChangeCommand()), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public async Task TenantPolicyChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(new RecordingDispatcher(), authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter, commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), TenantPolicyChangeCommand()), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("policy-snapshot-current");
        serialized.ShouldNotContain("policy-snapshot-proposed");
        serialized.ShouldNotContain("fingerprint");
        serialized.ShouldNotContain("association.t-high");
    }

    [Fact]
    public async Task MailboxConfigurationChangeMustDenyBeforePreCommitAuditEvenWhenThatWriterIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxConfigurationChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public async Task MailboxConfigurationChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), MailboxConfigurationChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("mailbox-config-current");
        serialized.ShouldNotContain("mailbox-config-proposed");
        serialized.ShouldNotContain("sha256:newfingerprint001");
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("message subject", Case.Insensitive);
        serialized.ShouldNotContain("provider payload", Case.Insensitive);
        serialized.ShouldNotContain("raw claim", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("refresh token", Case.Insensitive);
    }

    [Fact]
    public async Task MailboxSourceQuarantineApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable quarantine is written and the command is never dispatched, so no intake-routing
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-quarantine-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
        envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
    }

    [Fact]
    public async Task MailboxSourceQuarantineAuditEnvelopeShouldCarryActiveToQuarantinedTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Quarantined");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:mailbox-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-quarantine-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-quarantine-change:mailbox-quarantine-001");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-mailbox-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:mailbox-source-unsafe-activity");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-new-state:quarantined");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("message subject", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task MailboxSourceDisableApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable disable is written and the command is never dispatched, so no intake-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-disable-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
        envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
    }

    [Fact]
    public async Task MailboxSourceDisableAuditEnvelopeShouldCarryActiveToDisabledTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:mailbox-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-disable-change:mailbox-disable-001");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-mailbox-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:mailbox-source-unsafe-activity");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-new-state:disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("message subject", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task ServiceClientDisableApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable disable is written and the command is never dispatched, so no admission-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-disable-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
        envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
    }

    [Fact]
    public async Task ServiceClientDisableAuditEnvelopeShouldCarryActiveToDisabledTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-disable-change:service-client-disable-001");
            envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-tenant-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:service-client-unsafe-activity");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-new-state:disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task AiActorDisableApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable disable is written and the command is never dispatched, so no admission-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-disable-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
    }

    [Fact]
    public async Task AiActorDisableAuditEnvelopeShouldCarryActiveToDisabledTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-disable-change:ai-actor-disable-001");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:ai-actor-unsafe-proposals");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-new-state:disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task CommandCapabilityDisableApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable disable is written and the command is never dispatched, so no admission-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-disable-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
    }

    [Fact]
    public async Task CommandCapabilityDisableAuditEnvelopeShouldCarryActiveToDisabledTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-disable-change:command-capability-disable-001");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:command-capability-unsafe-execution");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-new-state:disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task OutboundChannelDisableApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable disable is written and the command is never dispatched, so no send-blocking side
        // effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-disable-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
    }

    [Fact]
    public async Task OutboundChannelDisableAuditEnvelopeShouldCarryActiveToDisabledTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelDisableApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-disable-change:outbound-channel-disable-001");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:outbound-channel-policy-violation");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-new-state:disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("recipient@", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task OutboundChannelQuarantineApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable quarantine is written and the command is never dispatched, so no send-blocking side
        // effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-quarantine-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
    }

    [Fact]
    public async Task OutboundChannelQuarantineAuditEnvelopeShouldCarryActiveToQuarantinedTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Quarantined");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-quarantine-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-quarantine-change:outbound-channel-quarantine-001");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:outbound-channel-policy-violation");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-new-state:quarantined");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("recipient@", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task CommandCapabilityQuarantineApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable quarantine is written and the command is never dispatched, so no admission-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-quarantine-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
    }

    [Fact]
    public async Task CommandCapabilityQuarantineAuditEnvelopeShouldCarryActiveToQuarantinedTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Quarantined");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-quarantine-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-quarantine-change:command-capability-quarantine-001");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:command-capability-unsafe-execution");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-new-state:quarantined");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task AiActorQuarantineApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable quarantine is written and the command is never dispatched, so no admission-blocking
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-quarantine-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
    }

    [Fact]
    public async Task AiActorQuarantineAuditEnvelopeShouldCarryActiveToQuarantinedTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Quarantined");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-quarantine-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-quarantine-change:ai-actor-quarantine-001");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:ai-actor-unsafe-proposals");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-new-state:quarantined");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task ServiceClientQuarantineApprovalPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable quarantine is written and the command is never dispatched, so no admission-routing
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-quarantine-approve");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
        envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
    }

    [Fact]
    public async Task ServiceClientQuarantineAuditEnvelopeShouldCarryActiveToQuarantinedTransitionAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientQuarantineApprovalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Quarantined");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-quarantine-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-quarantine-change:service-client-quarantine-001");
            envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-tenant-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:service-client-unsafe-activity");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-old-state:active");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-new-state:quarantined");
            envelope.SourceEvidenceRefs.ShouldContain("admin-subject:admin-approver");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task MailboxSourceRateLimitPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceRateLimitCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable rate-limit is written and the command is never dispatched, so no enforcement
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-rate-limit");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
        envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
    }

    [Fact]
    public async Task MailboxSourceRateLimitAuditEnvelopeShouldCarryBudgetWindowAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("mailbox-admin"), MailboxSourceRateLimitCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            // Rate-limit is a bounded parameter, not a control-state lifecycle transition: the envelope carries the
            // generic submission transition (as the single-actor config change does), never "Active->RateLimited".
            envelope.StateTransition.ShouldBe("Received->Proposed");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:mailbox-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-rate-limit");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-rate-limit-change:mailbox-rate-limit-001");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-mailbox-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:mailbox-source-noisy-intake");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-rate-limit-old:0");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-rate-limit-new:200");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-rate-limit-window:rolling-hour");
            // AC4: the audit also records the source-version ref alongside the old/new budget (the "old state"/"new
            // state" of a bounded parameter), so the mutation is fully reconstructable from metadata alone.
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source-rate-limit-source-version:4");
            // No StateTransition control-state ref: rate-limit never emits an Active->X mailbox-source transition.
            envelope.SourceEvidenceRefs.ShouldNotContain("mailbox-source-new-state:rate-limited");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("message subject", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task ServiceClientRateLimitPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientRateLimitCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable rate-limit is written and the command is never dispatched, so no enforcement
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-rate-limit");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
        envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
    }

    [Fact]
    public async Task ServiceClientRateLimitAuditEnvelopeShouldCarryBudgetWindowAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("tenant-admin"), ServiceClientRateLimitCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            // Rate-limit is a bounded parameter, not a control-state lifecycle transition: the envelope carries the
            // generic submission transition (as the single-actor config change does), never "Active->RateLimited".
            envelope.StateTransition.ShouldBe("Received->Proposed");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:service-client-rate-limit");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:tenant-admin");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-rate-limit-change:service-client-rate-limit-001");
            envelope.SourceEvidenceRefs.ShouldContain("service-client:cli-automation-client");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-tenant-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:service-client-noisy-automation");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-rate-limit-old:0");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-rate-limit-new:2000");
            envelope.SourceEvidenceRefs.ShouldContain("service-client-rate-limit-window:rolling-hour");
            // AC4: the audit also records the source-version ref alongside the old/new budget (the "old state"/"new
            // state" of a bounded parameter), so the mutation is fully reconstructable from metadata alone.
            envelope.SourceEvidenceRefs.ShouldContain("service-client-rate-limit-source-version:4");
            // No StateTransition control-state ref: rate-limit never emits an Active->X service-client transition.
            envelope.SourceEvidenceRefs.ShouldNotContain("service-client-new-state:rate-limited");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth-proof", Case.Insensitive);
        serialized.ShouldNotContain("fingerprint", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task AiActorRateLimitPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorRateLimitCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable rate-limit is written and the command is never dispatched, so no enforcement
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-rate-limit");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
    }

    [Fact]
    public async Task AiActorRateLimitAuditEnvelopeShouldCarryBudgetWindowAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), AiActorRateLimitCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            // Rate-limit is a bounded parameter, not a control-state lifecycle transition: the envelope carries the
            // generic submission transition (as the single-actor config change does), never "Active->RateLimited".
            envelope.StateTransition.ShouldBe("Received->Proposed");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:ai-actor-rate-limit");
            // admin-scope:policy (AI-action governance is the policy-admin's domain), not tenant-admin.
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-rate-limit-change:ai-actor-rate-limit-001");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor:gpt-mediation-actor");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:ai-actor-noisy-proposals");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-rate-limit-old:0");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-rate-limit-new:200");
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-rate-limit-window:rolling-hour");
            // AC4: the audit also records the source-version ref alongside the old/new budget (the "old state"/"new
            // state" of a bounded parameter), so the mutation is fully reconstructable from metadata alone.
            envelope.SourceEvidenceRefs.ShouldContain("ai-actor-rate-limit-source-version:4");
            // No StateTransition control-state ref: rate-limit never emits an Active->X AI-actor transition.
            envelope.SourceEvidenceRefs.ShouldNotContain("ai-actor-new-state:rate-limited");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("fingerprint", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task CommandCapabilityRateLimitPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityRateLimitCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable rate-limit is written and the command is never dispatched, so no enforcement
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-rate-limit");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
    }

    [Fact]
    public async Task CommandCapabilityRateLimitAuditEnvelopeShouldCarryBudgetWindowAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), CommandCapabilityRateLimitCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            // Rate-limit is a bounded parameter, not a control-state lifecycle transition: the envelope carries the
            // generic submission transition (as the single-actor config change does), never "Active->RateLimited".
            envelope.StateTransition.ShouldBe("Received->Proposed");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:command-capability-rate-limit");
            // admin-scope:policy (command-capability governance is a security-sensitive policy concern), not tenant-admin.
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-rate-limit-change:command-capability-rate-limit-001");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability:MarkEmailAssociationNeedsReview");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:command-capability-noisy-submissions");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-rate-limit-old:0");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-rate-limit-new:200");
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-rate-limit-window:rolling-hour");
            // AC4: the audit also records the source-version ref alongside the old/new budget so the mutation is fully
            // reconstructable from metadata alone.
            envelope.SourceEvidenceRefs.ShouldContain("command-capability-rate-limit-source-version:4");
            // No StateTransition control-state ref: rate-limit never emits an Active->X command-capability transition.
            envelope.SourceEvidenceRefs.ShouldNotContain("command-capability-new-state:rate-limited");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("fingerprint", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task OutboundChannelRateLimitPreCommitAuditUnavailableShouldFailClosedAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelRateLimitCommand()),
            TestContext.Current.CancellationToken);

        // Fail closed: no durable rate-limit is written and the command is never dispatched, so no enforcement
        // side effect occurs when the pre-commit audit is unavailable.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        AuditEnvelope envelope = auditWriter.Envelopes.Single();
        envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-rate-limit");
        envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
        envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
    }

    [Fact]
    public async Task OutboundChannelRateLimitAuditEnvelopeShouldCarryBudgetWindowAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("policy-admin"), OutboundChannelRateLimitCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            // Rate-limit is a bounded parameter, not a control-state lifecycle transition: the envelope carries the
            // generic single-actor submission transition, never "Active->RateLimited".
            envelope.StateTransition.ShouldBe("Received->Proposed");
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:policy-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:outbound-channel-rate-limit");
            // admin-scope:policy (outbound-channel governance is a security-sensitive policy concern), not tenant-admin.
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:policy");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-rate-limit-change:outbound-channel-rate-limit-001");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel:adapter:mailbox-outbound");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-policy-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:outbound-channel-noisy-sends");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-rate-limit-old:0");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-rate-limit-new:200");
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-rate-limit-window:rolling-hour");
            // AC4: the audit also records the source-version ref alongside the old/new budget so the mutation is fully
            // reconstructable from metadata alone.
            envelope.SourceEvidenceRefs.ShouldContain("outbound-channel-rate-limit-source-version:4");
            // No StateTransition control-state ref: rate-limit never emits an Active->X outbound-channel transition.
            envelope.SourceEvidenceRefs.ShouldNotContain("outbound-channel-new-state:rate-limited");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
        serialized.ShouldNotContain("oauth", Case.Insensitive);
        serialized.ShouldNotContain("bearer", Case.Insensitive);
        serialized.ShouldNotContain("fingerprint", Case.Insensitive);
        serialized.ShouldNotContain("project-", Case.Insensitive);
    }

    [Fact]
    public async Task ComplianceInvestigationWriteShouldFailClosedWhenPreCommitAuditUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), ComplianceInvestigationCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
    }

    [Theory]
    [InlineData("retention-configuration")]
    [InlineData("data-class-inventory")]
    public async Task ComplianceSnapshotChangesMustDenyBeforePreCommitAuditEvenWhenThatWriterIsUnavailable(string commandKind)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), SyntheticPolicyCommand(commandKind)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    [Fact]
    public async Task DataClassInventoryChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), DataClassInventoryChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("inventory-snapshot-current");
        serialized.ShouldNotContain("inventory-snapshot-proposed");
        serialized.ShouldNotContain("sha256:oldinventoryfingerprint001");
        serialized.ShouldNotContain("sha256:newinventoryfingerprint001");
        serialized.ShouldNotContain("data-class:audit-records");
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("project name", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task TenantExportWriteShouldFailClosedWhenPreCommitAuditUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), TenantExportRequestCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
    }

    [Fact]
    public async Task TenantExportAuditRefsShouldCarryRunScopeAndClassEvidenceMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), TenantExportRequestCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            // NFR45/NFR50: actor (admin-role), operation, scope, run id, inventory snapshot, manifest, policy, reason.
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:compliance-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:submit-tenant-export-request");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
            envelope.SourceEvidenceRefs.ShouldContain("export-run:export-run-001");
            envelope.SourceEvidenceRefs.ShouldContain("inventory-snapshot:inventory-snapshot-current");
            envelope.SourceEvidenceRefs.ShouldContain("export-manifest-fingerprint:sha256:exportmanifestfingerprint001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:tenant-export-request");

            // Per-requested-class + scope evidence.
            envelope.SourceEvidenceRefs.ShouldContain("data-class:source-email-metadata");
            envelope.SourceEvidenceRefs.ShouldContain("data-class:audit-records");
            envelope.SourceEvidenceRefs.ShouldContain("export-scope-tenant:tenant-alpha");
            envelope.SourceEvidenceRefs.ShouldContain("export-scope-project:project-authorized-001");

            // NFR2 no-leak: only the AUTHORIZED project ref reaches the committed command — no hidden ref appears.
            envelope.SourceEvidenceRefs.ShouldNotContain("export-scope-project:project-hidden-007");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("project-hidden-007", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task ConsentLawfulBasisWriteShouldFailClosedWhenPreCommitAuditUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), ConsentLawfulBasisRecordCommand()),
            TestContext.Current.CancellationToken);

        // State-writing compliance command + audit-writer-down ⇒ 503, no dispatch (no durable write), audited rejection.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
    }

    [Fact]
    public async Task ConsentLawfulBasisAuditRefsShouldCarrySubjectBasisStatusScopeEvidenceMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), ConsentLawfulBasisRecordCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            // NFR45/NFR50: actor (admin-role), operation, scope, record id, subject kind, basis, status, source, fingerprint.
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:compliance-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:submit-consent-lawful-basis-record");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
            envelope.SourceEvidenceRefs.ShouldContain("consent-record:consent-record-001");
            envelope.SourceEvidenceRefs.ShouldContain("consent-subject-kind:external-participant");
            envelope.SourceEvidenceRefs.ShouldContain("consent-lawful-basis:consent");
            envelope.SourceEvidenceRefs.ShouldContain("consent-record-status:active");
            envelope.SourceEvidenceRefs.ShouldContain("consent-basis-source:basis-source-dpia-001");
            envelope.SourceEvidenceRefs.ShouldContain("consent-scope-project:project-authorized-001");
            envelope.SourceEvidenceRefs.ShouldContain("consent-fingerprint:sha256:consentrecordfingerprint001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:consent-lawful-basis-request");

            // AC3 no-leak: the opaque subject locator is NEVER emitted as a ref.
            envelope.SourceEvidenceRefs.ShouldNotContain("consent-subject-locator:subject-locator-001");
            envelope.SourceEvidenceRefs.ShouldNotContain("subject-locator-001");
        }

        // Defence-in-depth: the raw subject locator never appears anywhere in the serialized envelopes.
        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("subject-locator-001", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task DeletionErasureWriteShouldFailClosedWhenPreCommitAuditUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingReplayIntentQueue replayQueue = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), DeletionErasureRequestCommand()),
            TestContext.Current.CancellationToken);

        // Destructive command + audit-writer-down ⇒ 503, no dispatch (no destruction), audited rejection.
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        auditWriter.Envelopes.Single().SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
    }

    [Fact]
    public async Task DeletionErasureAuditRefsShouldCarryRunModeScopeAndClassEvidenceMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), DeletionErasureRequestCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            // NFR45/NFR50: actor (admin-role), operation, scope, run id, inventory snapshot, proof, policy, reason.
            envelope.SourceEvidenceRefs.ShouldContain("admin-role:compliance-admin");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:submit-deletion-erasure-request");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:compliance");
            envelope.SourceEvidenceRefs.ShouldContain("deletion-run:deletion-run-001");
            envelope.SourceEvidenceRefs.ShouldContain("inventory-snapshot:inventory-snapshot-current");
            envelope.SourceEvidenceRefs.ShouldContain("deletion-mode:erasure");
            envelope.SourceEvidenceRefs.ShouldContain("deletion-proof:sha256:deletionprooffingerprint001");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-admin-v1");
            envelope.SourceEvidenceRefs.ShouldContain("reason:deletion-erasure-request");

            // Per-requested-class + scope evidence.
            envelope.SourceEvidenceRefs.ShouldContain("data-class:source-email-metadata");
            envelope.SourceEvidenceRefs.ShouldContain("data-class:audit-records");
            envelope.SourceEvidenceRefs.ShouldContain("deletion-scope-tenant:tenant-alpha");
            envelope.SourceEvidenceRefs.ShouldContain("deletion-scope-project:project-authorized-001");

            // NFR2 no-leak: only the AUTHORIZED project ref reaches the committed command — no hidden ref appears.
            envelope.SourceEvidenceRefs.ShouldNotContain("deletion-scope-project:project-hidden-007");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("project-hidden-007", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task RetentionConfigurationChangeDeniedAuditMustRemainMetadataOnly()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(AdminPrincipal("compliance-admin"), RetentionConfigurationChangeCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        string serialized = JsonSerializer.Serialize(auditWriter.AuthorizationFailures, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("retention-snapshot-current");
        serialized.ShouldNotContain("retention-snapshot-proposed");
        serialized.ShouldNotContain("sha256:oldretentionfingerprint001");
        serialized.ShouldNotContain("sha256:newretentionfingerprint001");
        serialized.ShouldNotContain("retention-window:audit-records-window");
        serialized.ShouldNotContain("audit envelope", Case.Insensitive);
        serialized.ShouldNotContain("project name", Case.Insensitive);
        serialized.ShouldNotContain("mailbox body", Case.Insensitive);
        serialized.ShouldNotContain("message subject", Case.Insensitive);
        serialized.ShouldNotContain("provider payload", Case.Insensitive);
        serialized.ShouldNotContain("prompt", Case.Insensitive);
        serialized.ShouldNotContain("raw claim", Case.Insensitive);
        serialized.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task DispatchFailureShouldFailClosedAbortAdmissionQueueReplayAndAlert()
    {
        // Regression guard: the real dispatcher throws (EventStore gateway unreachable / non-2xx, or an
        // unreadable payload) AFTER pre-commit audit succeeded but BEFORE any durable state exists. The gateway
        // must fail closed — release the coarse-idempotency admission (so a retry is not poisoned), queue a
        // replay intent, alert the operator, and return a redacted 503 — never an unhandled 500 leaking the
        // exception text and never a dangling admission.
        ThrowingDispatcher dispatcher = new();
        AbortTrackingIdempotencyStore idempotencyStore = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            idempotencyStore: idempotencyStore);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Internal_error);
        result.Problem.Retryable.ShouldBeTrue();
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        idempotencyStore.AbortCount.ShouldBe(1);
        replayQueue.Intents.Count.ShouldBe(1);
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        alertSink.Alerts.Count.ShouldBe(1);
        alertSink.Alerts[0].Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);

        // Pre-commit audit ran (durable intent recorded); post-commit never ran (no durable state was written).
        auditWriter.Envelopes.Count.ShouldBe(1);
        auditWriter.Envelopes[0].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("exception")]
    [InlineData("dependency-canceled")]
    public async Task PostCommitAuditFailureShouldQueueReconciliationAndKeepDispatchAccepted(string failure)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new()
        {
            OnPostCommit = failure switch
            {
                "exception" => () => throw new IOException("sensitive-dependency-detail"),
                "dependency-canceled" => () => throw new TaskCanceledException("sensitive-dependency-detail", innerException: null, new CancellationToken(canceled: true)),
                _ => null,
            },
            PostCommitResult = AuditWriteResult.Unavailable(AuditFailureReasonCodes.PostCommitAuditFailed),
        };
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alertSink = new();
        InMemoryOperationStatusStore status = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alertSink,
            operationStatusStore: status);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        TestContext.Current.CancellationToken.IsCancellationRequested.ShouldBeFalse();
        result.IsAccepted.ShouldBeTrue();
        result.AuditReconciliationRequired.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        replayQueue.Intents.Count.ShouldBe(1);
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PostCommitAuditReconciliation);
        replayQueue.Intents[0].ReasonCode.ShouldBe(AuditFailureReasonCodes.PostCommitAuditFailed);
        alertSink.Alerts.Count.ShouldBe(1);
        alertSink.Alerts[0].Kind.ShouldBe(OperatorAlertKind.PostCommitAuditReconciliationRequired);
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        OperationStatusRecord recorded = (await status.TryGetAsync(BoundTenant, result.Accepted.ShouldNotBeNull().OperationId,
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
        JsonSerializer.Serialize(new { result, alertSink.Alerts, replayQueue.Intents, recorded })
            .ShouldNotContain("sensitive-dependency-detail", Case.Insensitive);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PostCommitStatusWriteFailureShouldKeepReceiptAndAllowReplayToRestoreStatus(bool auditThrows, bool statusCanceled)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingDispatcher dispatcher = new();
        RecordingOperatorAlertSink alerts = new();
        RecordingReplayIntentQueue queue = new();
        FaultingGatewayOperationStatusStore status = new(() => throw (statusCanceled
            ? new TaskCanceledException("sensitive-status-detail", innerException: null, new CancellationToken(canceled: true))
            : new IOException("sensitive-status-detail")));
        RecordingAuditWriter audit = new()
        {
            OnPostCommit = auditThrows ? () => throw new IOException("sensitive-audit-detail") : null,
        };
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, alertSink: alerts, replayQueue: queue, operationStatusStore: status);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(submission, token);
        token.IsCancellationRequested.ShouldBeFalse();
        first.IsAccepted.ShouldBeTrue();
        first.AuditReconciliationRequired.ShouldBe(auditThrows);
        (await status.TryGetAsync(BoundTenant, first.Accepted!.OperationId!, token)).ShouldBeNull();
        OperatorAlert statusAlert = alerts.Alerts.Where(alert => alert.Kind == OperatorAlertKind.DependencyDegraded).ShouldHaveSingleItem();
        statusAlert.ReasonCode.ShouldBe("operation_status_unavailable");
        queue.Intents.Count.ShouldBe(auditThrows ? 1 : 0);

        ChatBotGatewayResult replay = await gateway.SubmitAsync(submission, token);
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted!.OperationId.ShouldBe(first.Accepted.OperationId);
        dispatcher.DispatchCount.ShouldBe(1);
        OperationStatusRecord restored = (await status.TryGetAsync(BoundTenant, first.Accepted.OperationId!, token)).ShouldNotBeNull();
        restored.CommandId.ShouldBe(first.Accepted.CommandId);
        restored.AuditStatus.ShouldBe(OperationStatusRecord.AuditReconciling);
        string serialized = JsonSerializer.Serialize(new { first, replay, alerts.Alerts, queue.Intents, restored });
        serialized.ShouldNotContain("sensitive-status-detail", Case.Insensitive);
        serialized.ShouldNotContain("sensitive-audit-detail", Case.Insensitive);
    }

    /// <summary>Caller cancellation wins over a downstream failure even after recording the accepted receipt.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PostCommitDependencyShouldPreserveCallerCancellation(bool cancelDuringAudit, bool throwIoAfterCancel)
    {
        CancellationToken testToken = TestContext.Current.CancellationToken;
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        void Cancel()
        {
            caller.Cancel();
            if (throwIoAfterCancel)
            {
                throw new IOException("Synthetic post-commit dependency failure after cancellation.");
            }

            caller.Token.ThrowIfCancellationRequested();
        }

        RecordingDispatcher dispatcher = new();
        RecordingOperatorAlertSink alerts = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingAuditWriter audit = new() { OnPostCommit = cancelDuringAudit ? Cancel : null };
        IOperationStatusStore status = cancelDuringAudit ? new InMemoryOperationStatusStore() : new FaultingGatewayOperationStatusStore(Cancel);
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, alertSink: alerts, replayQueue: replayQueue, operationStatusStore: status);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(
            () => gateway.SubmitAsync(submission, caller.Token).AsTask());

        exception.CancellationToken.ShouldBe(caller.Token);
        dispatcher.DispatchCount.ShouldBe(1);
        alerts.Alerts.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
        (await status.TryGetAsync(BoundTenant, submission.Request.CommandId, testToken)).ShouldBeNull();

        ChatBotGatewayResult replay = await gateway.SubmitAsync(submission, testToken);

        replay.IsAccepted.ShouldBeTrue();
        CommandSubmissionResponse receipt = replay.Accepted.ShouldNotBeNull();
        OperationStatusRecord restored = (await status.TryGetAsync(BoundTenant, receipt.OperationId, testToken)).ShouldNotBeNull();
        restored.OperationId.ShouldBe(submission.Request.CommandId);
        AssertPreparedOutcome(restored.PriorOutcome.ShouldNotBeNull(), receipt);
        dispatcher.DispatchCount.ShouldBe(1);
        alerts.Alerts.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReplayShouldPreserveReconcilingAuditStatusAndNeverDowngradeToCommitted()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new()
        {
            PostCommitResult = AuditWriteResult.Unavailable(AuditFailureReasonCodes.PostCommitAuditFailed),
        };
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        InMemoryOperationStatusStore statusStore = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            operationStatusStore: statusStore);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        OperationStatusRecord? afterFirst = await statusStore.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        OperationStatusRecord? afterReplay = await statusStore.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        first.AuditReconciliationRequired.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);

        afterFirst.ShouldNotBeNull();
        afterFirst.AuditStatus.ShouldBe(OperationStatusRecord.AuditReconciling);

        // The idempotent replay must resolve to the SAME operation-status record and must never report audit as
        // 'committed' while the post-commit reconciliation is still pending (never a false Done).
        afterReplay.ShouldNotBeNull();
        afterReplay.OperationId.ShouldBe(afterFirst.OperationId);
        afterReplay.AuditStatus.ShouldBe(OperationStatusRecord.AuditReconciling);
        afterReplay.AuditStatus.ShouldNotBe(OperationStatusRecord.AuditCommitted);
        afterReplay.CompletionStatus.ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
    }

    [Fact]
    public async Task AuditEnvelopesShouldContainRequiredFieldsAndRemainMetadataOnly()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(new RecordingDispatcher(), auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant),
                new TenantScopedCommand(
                    BoundTenant,
                    "payload-sentinel wrong-tenant project-alpha file-secret.txt raw exception /home/administrator/local-path")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.TenantId.ShouldBe(BoundTenant);
            envelope.ActorId.ShouldBe(ActorId);
            envelope.ActorType.ShouldBe("human");
            envelope.CommandName.ShouldBe(nameof(TenantScopedCommand));
            envelope.ResourceId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
            envelope.Decision.ShouldNotBeNullOrWhiteSpace();
            envelope.ReasonCode.ShouldNotBeNullOrWhiteSpace();
            envelope.CorrelationId.ShouldBe(CorrelationId);
            envelope.Timestamp.ShouldBe(FixedClock.FixedUtcNow);
            envelope.PolicySnapshotId.ShouldNotBeNullOrWhiteSpace();
            envelope.SourceEvidenceRefs.ShouldNotBeEmpty();
            envelope.StateTransition.ShouldNotBeNullOrWhiteSpace();
            envelope.RedactionDecision.ShouldBe("metadata_only");
            envelope.Outcome.ShouldNotBeNullOrWhiteSpace();
            envelope.EnvelopeSchemaVersion.ShouldNotBeNullOrWhiteSpace();
            envelope.SurfaceOrigin.ShouldBe("api");
        }

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("payload-sentinel", Case.Insensitive);
        serialized.ShouldNotContain("wrong-tenant", Case.Insensitive);
        serialized.ShouldNotContain("project-alpha", Case.Insensitive);
        serialized.ShouldNotContain("file-secret.txt", Case.Insensitive);
        serialized.ShouldNotContain("raw exception", Case.Insensitive);
        serialized.ShouldNotContain("/home/administrator/local-path", Case.Insensitive);
    }

    [Fact]
    public async Task SurfaceOriginDeclaredAtBoundaryShouldAppearImmutablyInEveryAuditEnvelope()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(new RecordingDispatcher(), auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SurfaceOrigin == "ui");

        // The pre-commit and post-commit envelopes carry the identical origin: it is captured once at
        // the boundary on the immutable submission and no downstream stage can rewrite it.
        auditWriter.Envelopes.Select(static envelope => envelope.SurfaceOrigin).Distinct(StringComparer.Ordinal).Count().ShouldBe(1);
    }

    [Fact]
    public async Task UnknownSurfaceOriginShouldCollapseToSafeDefaultAndStillBeAudited()
    {
        ChatBotSurfaceOrigin resolved = ChatBotSurfaceOrigins.FromWireValueOrDefault("totally-unknown-surface");
        resolved.ShouldBe(ChatBotSurfaceOrigin.Api);

        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(new RecordingDispatcher(), auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"), origin: resolved),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.ShouldNotBeEmpty();
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SurfaceOrigin == "api");
    }

    [Fact]
    public async Task NonAllowlistedCommandShouldBeRejectedFailClosedWithNoDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel project-alpha"), commandType: nameof(TenantScopedCommand)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Authorization_denied);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        result.Problem.Retryable.ShouldBeFalse();
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);

        // Fail-closed BEFORE any durable-state work: no dispatch, no pre/post-commit audit envelope, and —
        // critically — no coarse-idempotency admission was ever recorded (the allowlist gate runs before
        // RecordAdmission), so a rejected non-allowlisted submission leaves no admission to leak or replay.
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("project-alpha", Case.Insensitive);
    }

    [Fact]
    public async Task DownstreamStageAttemptingToRewriteSurfaceOriginShouldNotChangeTheAuditedOrigin()
    {
        // A buggy/malicious downstream stage tries to overwrite the boundary-declared origin. Because
        // ChatBotCommandSubmission is an immutable record, the attempt can only produce a separate discarded
        // copy — it cannot replace the submission the gateway holds — so every audit envelope still carries the
        // origin captured at the boundary (FR85 / S7).
        OriginTamperingRiskClassifier tamperer = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = new(
            new ClaimsAuthenticationStage(),
            new ClaimsTenantBindingStage(),
            new PassThroughAuthorizationStage(),
            tamperer,
            new PassThroughApprovalGate(),
            new InMemoryCoarseIdempotencyStore(new FixedClock()),
            auditWriter,
            new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(),
            new InMemoryOperationStatusStore(),
            new FixedClock(),
            new CommandSubmissionLifecycleTransitionGuard(),
            new RecordingDispatcher(),
            DefaultProblemDetailsFactory(),
            new PermissiveSpineCommandAllowlist(),
            requestAuthorizer: Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(new FixedClock()), admissionEvidence: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyAdmissionEvidenceValidator());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), AiProposalCommand(), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        tamperer.OriginObservedAfterTamperAttempt.ShouldBe(ChatBotSurfaceOrigin.Ui);
        auditWriter.Envelopes.Count.ShouldBe(2);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SurfaceOrigin == "ui");
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            // Explicit synthetic admission proves audit formatting only, never qualification or owner execution.
            envelope.SourceEvidenceRefs.ShouldContain("classifier:" + AiActionRiskClassifier.CurrentVersion);
            envelope.SourceEvidenceRefs.ShouldContain("risk-class:approval-required");
            envelope.SourceEvidenceRefs.ShouldContain("risk-action:modifies-state");
        }
    }

    [Fact]
    public async Task FailClosedDenialAuditFactShouldRecordTheDeclaredSurfaceOrigin()
    {
        // The fail-closed denial fact (here: command-not-allowlisted) must carry the boundary surface origin so
        // a denied attempt is attributable to its surface, not just the admitted ones.
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: auditWriter,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel"), origin: ChatBotSurfaceOrigin.Ui, commandType: nameof(TenantScopedCommand)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted);
        auditWriter.AuthorizationFailures[0].SurfaceOrigin.ShouldBe("ui");
    }

    [Fact]
    public async Task AllowlistedTrivialCommandShouldBeAdmittedAndDispatched()
    {
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task AiActionProposalIndeterminateRiskShouldStopBeforeDurableWork()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                AiProposalCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task AiActionProposalUnsupportedMetadataShouldFailClosedBeforeDurableWork()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                AiProposalCommand("Project.UnknownCommand") with { CommandMetadataSupported = false }),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();
    }

    [Fact]
    public async Task AiActionProposalShouldNotTrustCallerSuppliedLowRiskMetadataForUnknownCommand()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        var spoofedLowRisk = AiProposalCommand("Project.UnknownReadCommand") with
        {
            ProposedActionClasses = [],
            EffectSurface = "read-only",
            TenantPolicyClassification = "low-risk",
            CommandAllowlistVersion = "ai-action-command-allowlist.spoofed",
            CommandDefaultRisk = Hexalith.ChatBot.Contracts.Enums.AiActionRiskClass.LowRisk,
            CommandMetadataSupported = true,
        };

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                spoofedLowRisk),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task ApprovedAiActionExecutionShouldFailClosedBeforeIdempotencyForUnsupportedCommand()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                ApprovedExecutionCommand("Project.SendEmail")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();
    }

    /// <summary>Verifies dispatcher mechanics under synthetic admission; production refuses until owner evidence and commit participation exist (Story 1.8).</summary>
    [Fact]
    public async Task ApprovedAiActionExecutionShouldUseDedicatedIdempotencyOperationClassWhenAdmitted()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                ApprovedExecutionCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass
            .ShouldBe(CoarseIdempotencyOperationClass.ApprovedAiActionExecution.Code);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.Envelopes.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task OutboundDraftCreationCannotTrustTokenScopeOrPolicyLabels()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        InMemoryOperationStatusStore statusStore = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            operationStatusStore: statusStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-draft"),
                    new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "draft-only")),
                OutboundDraftCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        Serialized(result.Problem).ShouldNotContain("Governed draft content.", Case.Insensitive);
    }

    [Theory]
    [InlineData("missing-project-authority", false, true, true, false)]
    [InlineData("missing-outbound-draft-scope", true, false, true, false)]
    [InlineData("m365-send-posture-present", true, true, true, true)]
    [InlineData("tenant-policy-disables-draft-only", true, true, false, false)]
    public async Task OutboundDraftCreationDeniedByAuthorityShouldSkipIdempotencyAuditAndDispatch(
        string caseName,
        bool includeProjectAuthority,
        bool includeOutboundDraftScope,
        bool includeTenantPolicy,
        bool hasM365SendPosture)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        List<Claim> claims =
        [
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
        ];
        if (includeProjectAuthority)
        {
            claims.Add(new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
        }

        if (includeOutboundDraftScope)
        {
            claims.Add(new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-draft"));
        }

        if (includeTenantPolicy)
        {
            claims.Add(new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "draft-only"));
        }

        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, claims.ToArray()),
                OutboundDraftCommand() with { HasM365SendPosture = hasM365SendPosture }),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        result.Problem.Status.ShouldBe(403, caseName);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain("Governed draft content.", Case.Insensitive);
        serialized.ShouldNotContain("project-001", Case.Insensitive);
        serialized.ShouldNotContain("recipient:party-001", Case.Insensitive);
        serialized.ShouldNotContain("policy-snap-001", Case.Insensitive);
        serialized.ShouldNotContain("m365", Case.Insensitive);
    }

    [Fact]
    public async Task OutboundDraftCreationShouldDenyMismatchedSourceActorBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-draft"),
                    new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "draft-only")),
                OutboundDraftCommand() with { SourceActorId = "actor-other" }),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        Serialized(result.Problem).ShouldNotContain("actor-other", Case.Insensitive);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task OutboundDraftCreationByServiceActorShouldRequireDelegatedRequesterEvidence(
        bool includeDelegatedRequester,
        bool expectedAccepted)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                serviceClientGrantValidator: new ServiceClientGrantValidator(
                    new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticServiceClientGrantResolver(),
                    new FixedClock(),
                    new ChatBotSpineCommandAllowlist())),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        List<Claim> overrides =
        [
            new(ClaimsServiceClientGrantResolver.GrantCommandClaim, nameof(Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft)),
            new(ClaimsServiceClientGrantResolver.GrantScopeClaim, OutboundDraftAuthorityEvaluator.ProjectOutboundDraftScope),
            new(ClaimsServiceClientGrantResolver.GrantSurfaceClaim, "api"),
            new(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-draft"),
            new(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "draft-only"),
        ];
        if (includeDelegatedRequester)
        {
            overrides.Add(new Claim(ClaimsServiceClientGrantResolver.DelegatedUserIdClaim, "requester-001"));
        }

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                ServiceClientPrincipal(overrides.ToArray()),
                OutboundDraftCommand() with { SourceActorId = "service-account-cli-automation-client" }),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBe(expectedAccepted);
        dispatcher.DispatchCount.ShouldBe(expectedAccepted ? 1 : 0);
        if (!expectedAccepted)
        {
            result.Problem.ShouldNotBeNull();
            result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
            auditWriter.Envelopes.ShouldBeEmpty();
            idempotencyStore.RecordCount.ShouldBe(0);
            Serialized(result.Problem).ShouldNotContain("requester-001", Case.Insensitive);
        }
    }

    [Fact]
    public async Task OutboundSendCannotTrustTokenMailboxAuthorityOrCreateReplayRecords()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ClaimsPrincipal principal = Principal(
            BoundTenant,
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-send"),
            new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "authenticated-user-send"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxIdClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxOwnerClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.OwnMailboxMailSendClaim, "true"));

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-001")),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-002"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult reusedReplayId = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-003"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        foreach (ChatBotGatewayResult denied in new[] { first, replay, reusedReplayId })
        {
            denied.IsAccepted.ShouldBeFalse();
            denied.Problem!.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
            Serialized(denied.Problem).ShouldNotContain("Approved governed content.", Case.Insensitive);
        }
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("expired")]
    public async Task OutboundSendShouldDenyNonFreshCurrentEvidenceBeforeDurableMutation(string freshness)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ClaimsPrincipal principal = Principal(
            BoundTenant,
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-send"),
            new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "authenticated-user-send"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxIdClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxOwnerClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.OwnMailboxMailSendClaim, "true"),
            new Claim(OutboundSendAuthorityEvaluator.EvidenceFreshnessClaim, freshness));

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(principal, OutboundSendCommand("send-001")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        auditWriter.AuthorizationFailures.Single().ReasonCode.ShouldBe(ChatBotDisabledActionReasons.InsufficientAuthority);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task LowRiskAiExecutionIndeterminateRequestShouldStopBeforePolicyOrProvider()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            approvalGate: new AiActionApprovalGate(
                new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(false))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                LowRiskExecutionCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task LowRiskAiExecutionCannotTrustRequesterLabelsEvenWhenTenantPolicyAllows()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            approvalGate: new AiActionApprovalGate(
                new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(true))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                LowRiskExecutionCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task LowRiskAiExecutionShouldRequireExplicitProjectAuthorization()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            idempotencyStore: idempotencyStore,
            riskClassifier: new DeterministicAiActionRiskClassifier(),
            approvalGate: new AiActionApprovalGate(
                new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(true))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "unrelated-project"), new Claim("requester_authority_class", "project-contributor")),
                LowRiskExecutionCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task ProposalAndApprovalDecisionShouldRequireExplicitProjectAuthorizationBeforeDurableMutation()
    {
        object[] commands = [AiProposalCommand(), ApprovalDecisionCommand()];
        foreach (object command in commands)
        {
            RecordingDispatcher dispatcher = new();
            RecordingAuditWriter auditWriter = new();
            InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
            CommandGateway gateway = Gateway(
                dispatcher,
                authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
                auditWriter: auditWriter,
                idempotencyStore: idempotencyStore,
                commandAllowlist: new ChatBotSpineCommandAllowlist());

            ChatBotGatewayResult result = await gateway.SubmitAsync(
                Submission(
                    Principal(BoundTenant, new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "unrelated-project"), new Claim("requester_authority_class", "project-approver")),
                    command),
                TestContext.Current.CancellationToken);

            result.IsAccepted.ShouldBeFalse(command.GetType().Name);
            result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
            dispatcher.DispatchCount.ShouldBe(0);
            auditWriter.Envelopes.ShouldBeEmpty();
            idempotencyStore.RecordCount.ShouldBe(0);
            Serialized(result.Problem).ShouldNotContain("project-001", Case.Insensitive);
        }
    }

    [Fact]
    public async Task LowRiskAiExecutionReplayShouldIgnoreClientChangedExecutionIdForSameLogicalRequest()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            riskClassifier: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(),
            approvalGate: new AiActionApprovalGate(
                new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(true))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                LowRiskExecutionCommand("ai-execution-001")),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                LowRiskExecutionCommand("ai-execution-retry-002"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);
        replay.Accepted.CorrelationId.ShouldBe(first.Accepted.CorrelationId);
        replay.Accepted.TaskId.ShouldBe(first.Accepted.TaskId);
        replay.Accepted.AcceptedAt.ShouldBe(first.Accepted.AcceptedAt);
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass
            .ShouldBe(CoarseIdempotencyOperationClass.LowRiskAiAssistance.Code);
        auditWriter.Envelopes.Count.ShouldBe(2);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            // These synthetic success fixtures cannot enable production admission.
            envelope.SourceEvidenceRefs.ShouldContain("classifier:" + AiActionRiskClassifier.CurrentVersion);
            envelope.SourceEvidenceRefs.ShouldContain("risk-class:low-risk");
            envelope.SourceEvidenceRefs.ShouldContain("context-package:context-package-001");
            envelope.SourceEvidenceRefs.ShouldContain("execution:ai-execution-001");
            envelope.SourceEvidenceRefs.ShouldContain("low-risk-policy-decision:AllowedLowRiskExecution");
            envelope.SourceEvidenceRefs.ShouldContain("low-risk-policy-reason:low-risk-execute-allowed");
            envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snap-001");
        }
    }

    [Fact]
    public async Task ApprovalDecisionCannotTrustTokenRequesterAuthority()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            approvalGate: new AiActionApprovalGate(new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(true))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-approver")),
                ApprovalDecisionCommand()),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-approver")),
                ApprovalDecisionCommand(decisionId: "approval-decision-002"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeFalse();
        replay.IsAccepted.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task ApprovalApproveShouldRequireApprovalAuthorityBeforeDispatch()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            approvalGate: new AiActionApprovalGate(new DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(true))),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant, new Claim("requester_authority_class", "project-contributor")),
                ApprovalDecisionCommand()),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task AllowlistedMailboxIntakeShouldUseMessageIntakeIdempotencyAndDispatch()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand(), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        CoarseIdempotencyRecord record = idempotencyStore.Records.Single();
        record.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.MessageIntake.Code);
        record.CommandType.ShouldBe(typeof(Hexalith.ChatBot.Contracts.Commands.CaptureMailboxMessageIntake).Name);
        record.CoarseKeyHash.Length.ShouldBe(64);
        record.CanonicalEquivalenceHash.Length.ShouldBe(64);
        record.CanonicalEquivalenceHash.ShouldNotBe(record.CoarseKeyHash);
    }

    [Fact]
    public async Task MailboxIntakeAuditShouldIncludeOnlyMetadataAuthenticityEvidenceRefs()
    {
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: auditWriter,
            idempotencyStore: new InMemoryCoarseIdempotencyStore(new FixedClock()),
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand(authenticity: MailboxAuthenticity()), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        AuditEnvelope preCommit = auditWriter.Envelopes.First(static envelope => envelope.Phase == AuditCommitPhase.PreCommit);
        preCommit.SourceEvidenceRefs.ShouldContain("auth-spf:pass");
        preCommit.SourceEvidenceRefs.ShouldContain("auth-dkim:fail");
        preCommit.SourceEvidenceRefs.ShouldContain("auth-compauth:bestguesspass");
        preCommit.SourceEvidenceRefs.ShouldContain("header-discrepancy:from-sender-mismatch");
        preCommit.SourceEvidenceRefs.ShouldContain("selected-header:Authentication-Results");

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("smtp.mailfrom", Case.Insensitive);
        serialized.ShouldNotContain("raw provider payload", Case.Insensitive);
        serialized.ShouldNotContain("message body", Case.Insensitive);
    }

    [Fact]
    public async Task DuplicateMailboxProviderDeliveryShouldReplayPriorOutcomeAuditSuppressionAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult second = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FBA"), origin: ChatBotSurfaceOrigin.Mailbox, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        second.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);
        second.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);
        auditWriter.Envelopes.ShouldContain(static envelope =>
            envelope.ReasonCode == "duplicate_provider_message" &&
            envelope.Outcome == "duplicate_suppressed" &&
            envelope.SurfaceOrigin == "mailbox");
    }

    [Fact]
    public async Task DuplicateMailboxProviderDeliveryShouldRecordDuplicateSuppressionMetricForTheBoundTenant()
    {
        RecordingDispatcher dispatcher = new();
        RecordingChatBotMetrics metrics = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            metrics: metrics);

        _ = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);
        _ = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FBA"), origin: ChatBotSurfaceOrigin.Mailbox, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        // Only the second (duplicate) provider delivery is suppressed → exactly one counter increment, bound tenant.
        metrics.DuplicateSuppressedTenants.ShouldHaveSingleItem().ShouldBe(BoundTenant);
    }

    [Fact]
    public async Task DuplicateMailboxProviderDeliveryShouldRefreshOnlySafeDuplicateStatusMetadata()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        InMemoryOperationStatusStore statusStore = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            operationStatusStore: statusStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FAZ"), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);
        _ = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand("01ARZ3NDEKTSV4RRFFQ69G5FBA"), origin: ChatBotSurfaceOrigin.Mailbox, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        OperationStatusRecord status = (await statusStore
            .TryGetAsync(BoundTenant, OperationStatusRecord.OperationIdFor(first.Accepted!), TestContext.Current.CancellationToken))
            .ShouldNotBeNull();

        status.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.MessageIntake.Code);
        status.OriginalOperationId.ShouldBe(OperationStatusRecord.OperationIdFor(first.Accepted!));
        status.DuplicateAttemptCount.ShouldBe(1);
        status.DuplicateSafetyNote.ShouldBe("duplicate-provider-message-suppressed");
        status.SafeNextActions.ShouldContain(ChatBotMessageNextActions.None);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task RetryCommandShouldUseFailedEventAndActorScopedIdempotency()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), RetryCommand(note: "first safe note"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult replay = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), RetryCommand(note: "second safe note"), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        replay.IsAccepted.ShouldBeTrue();
        replay.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);
        dispatcher.DispatchCount.ShouldBe(1);

        CoarseIdempotencyRecord record = idempotencyStore.Records.Single();
        record.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.Retry.Code);
        record.ExpiresAt.ShouldBe(DateTimeOffset.MaxValue);
    }

    [Fact]
    public async Task ConflictingRetryAttemptShouldReturnRetryConflictAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), RetryCommand(reasonCode: "graph_throttled"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), RetryCommand(reasonCode: "graph_token_expired"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem.ShouldNotBeNull();
        conflict.Problem.Code.ShouldBe("idempotency_conflict_retry");
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task MailboxIntakePreCommitAuditUnavailableShouldAbortMessageIntakeAdmissionQueueReplayAndAlert()
    {
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() },
            replayQueue: replayQueue,
            alertSink: alerts,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), MailboxCommand(), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Status.ShouldBe(503);
        idempotencyStore.RecordCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        alerts.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
    }

    [Fact]
    public async Task MailboxIntakeIdempotencyShouldNormalizeMailboxAndProviderIdsBeforeHashing()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant),
                MailboxCommand(
                    intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    mailboxId: "controlled-mailbox-caf\u00e9",
                    providerMessageId: "graph-message-cafe\u0301"),
                origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult second = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant),
                MailboxCommand(
                    intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                    mailboxId: "controlled-mailbox-cafe\u0301",
                    providerMessageId: "graph-message-caf\u00e9"),
                origin: ChatBotSurfaceOrigin.Mailbox,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        second.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);
        second.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);
        auditWriter.Envelopes.ShouldContain(static envelope =>
            envelope.ReasonCode == "duplicate_provider_message" &&
            envelope.Outcome == "duplicate_suppressed");
    }

    [Fact]
    public async Task MailboxIntakeIdempotencyShouldConflictOnDifferingAuthenticityVerdicts()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant),
                MailboxCommand(
                    intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    authenticity: MailboxAuthenticity()),
                origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult conflicting = await gateway.SubmitAsync(
            Submission(
                Principal(BoundTenant),
                MailboxCommand(
                    intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                    authenticity: MailboxAuthenticityFailureVariant()),
                origin: ChatBotSurfaceOrigin.Mailbox,
                commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        conflicting.IsAccepted.ShouldBeFalse();
        conflicting.Problem.ShouldNotBeNull();
        conflicting.Problem.Status.ShouldBe(409);
        conflicting.Problem.Code.ShouldBe("idempotency_conflict_message_intake");
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);
        idempotencyStore.Records.Single().OperationClass.ShouldBe(CoarseIdempotencyOperationClass.MessageIntake.Code);
    }

    [Fact]
    public void AssociationScoringIdempotencyShouldUseDefaultKernelForEmptySubmissionKernel()
    {
        ChatBotAuthenticatedActor actor = new(ActorId, Principal(BoundTenant));
        ChatBotTenantBinding binding = new(BoundTenant);
        CoarseIdempotencyRecord implicitKernel = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(
            new ChatBotGatewayContext(
                Submission(Principal(BoundTenant), AssociationScoringCommand(string.Empty), origin: ChatBotSurfaceOrigin.Mailbox),
                actor,
                binding),
            new FixedClock().UtcNow);
        CoarseIdempotencyRecord explicitKernel = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(
            new ChatBotGatewayContext(
                Submission(Principal(BoundTenant), AssociationScoringCommand(DeterministicAssociationScorer.LegacyKernelVersion), origin: ChatBotSurfaceOrigin.Mailbox),
                actor,
                binding),
            new FixedClock().UtcNow);

        implicitKernel.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.AssociationScoring.Code);
        explicitKernel.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.AssociationScoring.Code);
        implicitKernel.CoarseKeyHash.ShouldBe(explicitKernel.CoarseKeyHash);
        implicitKernel.CanonicalEquivalenceHash.ShouldBe(explicitKernel.CanonicalEquivalenceHash);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssociationSdkSubmissionCannotSkipGatewayProofBinding(bool forged)
    {
        var clock = new FixedClock();
        var identities = new InMemoryCoarseIdempotencyStore(clock);
        var evidence = new SyntheticAssociationAdmissionValidator(() => 1);
        var pipeline = new ChatBotCommandAdmissionPipeline(
            new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, new RecordingAuditWriter(),
            new RecordingReplayIntentQueue(), new RecordingOperatorAlertSink(), new InMemoryOperationStatusStore(), clock,
            new CommandSubmissionLifecycleTransitionGuard(), new ChatBotSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = UiReviewer() };
        http.Request.Headers["X-Hexalith-Surface-Origin"] = "ui";
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http };
        var marker = new DataProtectionChatBotAdmissionMarker(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var stage = new ChatBotDomainServiceAdmissionStage(pipeline, identities, marker, new(accessor));
        var command = AssociationDecisionCommand();
        var payload = JsonSerializer.SerializeToNode(command)!;
        if (forged) { payload["DecisionAudit"] = "forged"; }
        var envelope = new Hexalith.EventStore.Contracts.Commands.CommandEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FAY",
            BoundTenant, "chatbot", command.AssociationId, command.GetType().Name, JsonSerializer.SerializeToUtf8Bytes(payload),
            CorrelationId, null, ActorId, new() { ["surfaceOrigin"] = "ui" });
        var result = await stage.EvaluateAsync(new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)),
            TestContext.Current.CancellationToken);
        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.Single().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        evidence.Admitted.ShouldBeNull();
        identities.RecordCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("conflicting")]
    [InlineData("unauthenticated")]
    [InlineData("api")]
    [InlineData("machine")]
    [InlineData("decisionAudit")]
    [InlineData("RECEIVEDSOURCE")]
    [InlineData("restoredPolicy")]
    public async Task AssociationDecisionsRequireConfidentialActorAndRejectSuppliedServerFacts(string scenario)
    {
        var command = AssociationDecisionCommand();
        var principal = scenario is "missing" or "unauthenticated" ? Principal(BoundTenant) :
            UiReviewer();
        if (scenario == "unauthenticated") { principal.AddIdentity(new ClaimsIdentity([new Claim("eventstore:surface", "ui")])); }
        if (scenario == "conflicting") { ((ClaimsIdentity)principal.Identity!).AddClaim(new("eventstore:surface", "service")); }
        var origin = scenario == "api" ? ChatBotSurfaceOrigin.Api : ChatBotSurfaceOrigin.Ui;
        var actor = new Hexalith.ChatBot.Server.Authentication.ChatBotRequestContext(ActorId, BoundTenant,
            scenario == "machine" ? "service" : "human", null, origin, principal);
        var payload = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(command))!;
        if (scenario is "decisionAudit" or "RECEIVEDSOURCE" or "restoredPolicy") { payload[scenario] = "forged"; }
        var authorizer = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(new FixedClock());
        var result = await authorizer.AuthorizeAsync(actor, command.GetType().Name, false, payload, TestContext.Current.CancellationToken);
        result.IsAllowed.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, "same-command")]
    [InlineData(true, "same-command")]
    [InlineData(false, "foreign-id")]
    [InlineData(true, "foreign-id")]
    [InlineData(false, "foreign-intake")]
    [InlineData(true, "foreign-intake")]
    [InlineData(false, "unknown-scope")]
    [InlineData(true, "unknown-scope")]
    [InlineData(false, "foreign-slot")]
    [InlineData(true, "foreign-slot")]
    [InlineData(false, "denied-project")]
    [InlineData(true, "denied-project")]
    [InlineData(false, "sink-outage")]
    [InlineData(true, "sink-outage")]
    public async Task AssociationConflictRequiresSameScopeAndAttemptAudit(bool durable, string scenario)
    {
        var clock = new FixedClock();
        var dispatcher = new RecordingDispatcher();
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink(scenario != "sink-outage");
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink),
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(new FakeCoarseIdempotencyStateClient(), clock)
                : new InMemoryCoarseIdempotencyStore(clock), commandAllowlist: new ChatBotSpineCommandAllowlist());
        var reviewer = UiReviewer();
        var first = scenario == "unknown-scope" ? CompetingRejection() : Submission(reviewer, AssociationDecisionCommand());
        var token = TestContext.Current.CancellationToken;
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();
        var second = scenario is "same-command" or "foreign-slot"
            ? Submission(reviewer, AssociationDecisionCommand(projectId: "project-002"))
            : CompetingRejection(scenario != "denied-project");
        if (scenario == "unknown-scope") { second = Submission(reviewer, AssociationDecisionCommand()); }
        if (scenario == "foreign-intake") { second = CompetingRejection(intakeId: "01ARZ3NDEKTSV4RRFFQ69G5FAW"); }
        if (scenario == "foreign-id") { second.Request.CommandId = first.Request.CommandId; }
        if (scenario == "foreign-slot")
        {
            const string other = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
            second.Request.Command = AssociationDecisionCommand() with
            {
                AssociationId = other, DecisionSlotId = Contracts.Identities.AssociationDecisionSlot.ForRound(other, 1),
            };
        }
        var conflict = (await gateway.SubmitAsync(second, token)).Problem.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(1);
        if (scenario == "same-command")
        {
            conflict.Status.ShouldBe(409);
            var attempt = sink.Records.Single();
            attempt.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
            attempt.EvidenceReferences.ShouldContain(reference => reference.StartsWith("original-digest:") && reference.Length == 80);
            return;
        }

        conflict.Code.ShouldBe(scenario == "sink-outage" ? ChatBotMessageCodes.AuditUnavailable : ChatBotMessageCodes.CanonicalExecutionUnavailable);
        sink.Records.ShouldBeEmpty();
    }

    [Fact]
    public async Task AssociationDecisionShouldUseTwentyFourHourActorScopedIdempotencyAndUiAuditOrigin()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult duplicate = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        duplicate.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        duplicate.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);

        CoarseIdempotencyRecord record = idempotencyStore.Records.Single();
        record.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.Code);
        record.CommandType.ShouldBe(nameof(Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject));
        record.CoarseKeyHash.Length.ShouldBe(64);
        record.CanonicalEquivalenceHash.Length.ShouldBe(64);
        record.CanonicalEquivalenceHash.ShouldNotBe(record.CoarseKeyHash);
        record.ExpiresAt.ShouldBe(FixedClock.FixedUtcNow.AddHours(24));

        auditWriter.Envelopes.Select(static envelope => envelope.SurfaceOrigin).ShouldBe(["ui", "ui"]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.SourceEvidenceRefs.Any(static reference => reference.Contains("hash-project", StringComparison.Ordinal)));

        string serializedAudit = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serializedAudit.ShouldNotContain(AssociationDecisionCommand().DecisionNote!, Case.Insensitive);
        serializedAudit.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task ConflictingAssociationDecisionShouldReturnMetadataOnlyConflictAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(projectId: "project-002"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem.ShouldNotBeNull();
        conflict.Problem.Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe("idempotency_conflict_association_decision");
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);

        string serialized = Serialized(conflict.Problem);
        serialized.ShouldNotContain("project-001", Case.Insensitive);
        serialized.ShouldNotContain("project-002", Case.Insensitive);
        serialized.ShouldNotContain("Reviewed safe metadata.", Case.Insensitive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationDecisionCompetitionAcrossReviewersRetainsWinnerAndAuditsRejection(bool durable)
    {
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink),
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var first = Submission(UiReviewer(), AssociationDecisionCommand(), origin: ChatBotSurfaceOrigin.Ui);
        var second = CompetingRejection();
        var token = TestContext.Current.CancellationToken;

        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();
        var conflict = await gateway.SubmitAsync(second, token);
        conflict.Problem.ShouldNotBeNull().Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        dispatcher.DispatchCount.ShouldBe(1);

        var winner = durable ? state.DomainRecords.Single() : memory.Records.Single();
        winner.RequesterId.ShouldBe(ActorId);
        winner.CommandId.ShouldBe(first.Request.CommandId);
        winner.PriorOutcome.ShouldNotBeNull().CommandId.ShouldBe(first.Request.CommandId);
        var attempt = sink.Records.ShouldHaveSingleItem();
        attempt.ActorId.ShouldBe("actor-beta");
        attempt.OperationId.ShouldBe(second.Request.CommandId);
        attempt.Operation.ShouldBe(second.Request.CommandType);
        attempt.ReasonCode.ShouldBe(conflict.Problem.Code);
        attempt.EvidenceReferences.ShouldContain($"attempt:{Hexalith.ChatBot.Server.Association.AssociationRoutingAudit.Digest(second.Request.Command)}");
        attempt.EvidenceReferences.ShouldContain($"original:{winner.CommandId}");
        attempt.EvidenceReferences.ShouldContain($"original-digest:{winner.CanonicalEquivalenceHash}");
        attempt.EvidenceReferences.ShouldContain("original-digest-kind:canonical-equivalence");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AssociationPendingCompetitionAllowsRetryOnlyAfterRelease(bool durable, bool abort)
    {
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Submission(UiReviewer(), AssociationDecisionCommand());
        var second = CompetingRejection();
        var token = TestContext.Current.CancellationToken;
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            if (context.Submission.Request.CommandId != first.Request.CommandId) { return; }
            entered.SetResult();
            await release.Task.WaitAsync(cancellation).ConfigureAwait(false);
            if (abort) { throw new AssociationCommitRefusedException(ChatBotMessageCodes.AuditUnavailable); }
        });
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink),
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var outstanding = gateway.SubmitAsync(first, token).AsTask();
        ChatBotGatewayResult result;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            var pending = await gateway.SubmitAsync(second, token);
            pending.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            pending.Accepted.ShouldBeNull();
            dispatcher.DispatchCount.ShouldBe(1);
            var attempt = sink.Records.Single();
            attempt.ActorId.ShouldBe("actor-beta");
            attempt.OperationId.ShouldBe(second.Request.CommandId);
            attempt.ReasonCode.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
            attempt.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
        }
        finally
        {
            release.SetResult();
            result = await outstanding.ConfigureAwait(true);
        }

        result.IsAccepted.ShouldBe(!abort);
        var retry = await gateway.SubmitAsync(second, token);
        retry.IsAccepted.ShouldBe(abort);
        if (!abort) { retry.Problem!.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode); }
        dispatcher.DispatchCount.ShouldBe(abort ? 2 : 1);
        var winner = durable ? state.DomainRecords.Single() : memory.Records.Single();
        winner.PriorOutcome.ShouldNotBeNull().CommandId.ShouldBe((abort ? second : first).Request.CommandId);
    }

    private static object ReviewScopeCommand(string operation, DateTimeOffset now)
    {
        var confirm = AssociationDecisionCommand();
        return operation switch
        {
            "reject" => CompetingRejection().Request.Command,
            "defer" => new Contracts.Commands.DeferEmailProjectAssociation(confirm.AssociationId, confirm.IntakeId,
                Contracts.Enums.AssociationDecisionKind.Defer, null, confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion)
                { ExpectedRevision = 1, DecisionSlotId = confirm.DecisionSlotId, Reason = "waiting", OwnerId = ActorId, RevisitAt = now.AddDays(1) },
            "resume" => new Contracts.Commands.ResumeEmailAssociationReview(confirm.AssociationId, confirm.IntakeId,
                confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion, confirm.DecisionSlotId!, 1),
            "annotation" => new Contracts.Commands.AddWorkflowResolutionAnnotation(confirm.AssociationId,
                confirm.IntakeId, CorrelationId, "note-123", confirm.DecisionSlotId!, 1, confirm.SchemaVersion),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    [Theory]
    [InlineData(false, "reject")]
    [InlineData(true, "reject")]
    [InlineData(false, "defer")]
    [InlineData(true, "defer")]
    public async Task AssociationReplayChecksOriginalCommandBeforeClaimingDelivery(bool durable, string operation)
    {
        var clock = new FixedClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        var token = TestContext.Current.CancellationToken;
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var confirm = AssociationDecisionCommand();
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink), requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var command = ReviewScopeCommand(operation, clock.UtcNow);
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var alias = Submission(first.Principal, command, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC");
        var alternative = Submission(first.Principal, confirm, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBD");
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();

        owner.Allows = request => request is not { Owner: "Projects", ResourceId: "project-002" } ||
            request.Operation != first.Request.CommandType;
        var actor = new Hexalith.ChatBot.Server.Authentication.ChatBotRequestContext(ActorId, BoundTenant, "human", null, first.Origin, first.Principal);
        (await authorizer.HasProjectAuthoritiesAsync(actor, ["project-002"],
            Hexalith.ChatBot.Server.Queries.ChatBotReadQueryTypes.AssociationRoutingStatus, token)).ShouldBeTrue();
        foreach (var request in new[] { first, alias, alternative })
        {
            var refused = await gateway.SubmitAsync(request, token);
            refused.Accepted.ShouldBeNull();
            refused.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            Serialized(refused.Problem).ShouldNotContain("project-002");
            (durable ? state.IdentityRecords.Count : memory.IdentityCount).ShouldBe(1);
        }
        if (durable) { state.IdentityRecords.Single().CommandId.ShouldBe(first.Request.CommandId); }
        sink.Records.ShouldBeEmpty();
        var winner = durable ? state.DomainRecords.Single() : memory.Records.Single();
        AssertPreparedOutcome(winner.PriorOutcome.ShouldNotBeNull(), accepted);
        owner.Allows = static _ => true;
        if (durable)
        {
            state.ThrowOutcomeWrites = 1;
            var unavailable = await gateway.SubmitAsync(alias, token);
            unavailable.Accepted.ShouldBeNull();
            unavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
            state.IdentityRecords.Single().CommandId.ShouldBe(first.Request.CommandId);
            AssertPreparedOutcome(state.DomainRecords.Single().PriorOutcome.ShouldNotBeNull(), accepted);
        }
        AssertPreparedOutcome((await gateway.SubmitAsync(alias, token)).Accepted.ShouldNotBeNull(), accepted);
        (durable ? state.IdentityRecords.Count : memory.IdentityCount).ShouldBe(2);
        if (durable)
        {
            var stored = state.IdentityRecords.Single(record => record.CommandId == alias.Request.CommandId);
            AssertPreparedOutcome(stored.PriorOutcome.ShouldNotBeNull(), accepted);
        }
        AssertPreparedOutcome((await gateway.SubmitAsync(alias, token)).Accepted.ShouldNotBeNull(), accepted);
        (await gateway.SubmitAsync(alternative, token)).Problem!.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        sink.Records.Single().EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, "human")]
    [InlineData(true, "human")]
    [InlineData(false, "collision")]
    [InlineData(true, "collision")]
    [InlineData(false, "worker")]
    [InlineData(true, "worker")]
    public async Task AssociationSkipCompetitionRequiresDistinctHumanDeliveries(bool durable, string scenario)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink),
            requestAuthorizer: TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock)),
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var confirm = AssociationDecisionCommand();
        var skip = new Contracts.Commands.SkipEmailAssociation(confirm.AssociationId, confirm.IntakeId,
            confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion,
            Contracts.Identities.AssociationDecisionSlot.ForRound(confirm.AssociationId, 0), 0, "duplicate", "proof-001");
        var first = scenario == "worker"
            ? Submission(TrustedAuthorityFixture.Principal(BoundTenant, "service", "worker-alpha"), skip, origin: ChatBotSurfaceOrigin.Worker)
            : Submission(UiReviewer(), skip, origin: ChatBotSurfaceOrigin.Ui);
        var second = Submission(CompetingRejection().Principal, skip with { Reason = "declared-exclusion" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: scenario == "collision" ? first.Request.CommandId : "01ARZ3NDEKTSV4RRFFQ69G5FBC");
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var result = await gateway.SubmitAsync(second, token);
        result.Accepted.ShouldBeNull();
        var problem = result.Problem.ShouldNotBeNull();
        if (scenario == "human")
        {
            problem.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
            var attempt = sink.Records.Single();
            attempt.ActorId.ShouldBe("actor-beta");
            attempt.OperationId.ShouldBe(second.Request.CommandId);
            attempt.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
            attempt.EvidenceReferences.ShouldContain($"attempt:{Hexalith.ChatBot.Server.Association.AssociationRoutingAudit.Digest(second.Request.Command)}");
        }
        else
        {
            problem.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            sink.Records.ShouldBeEmpty();
        }
        (durable ? state.IdentityRecords.Count : memory.IdentityCount).ShouldBe(1);
        var winner = durable ? state.DomainRecords.Single() : memory.Records.Single();
        AssertPreparedOutcome(winner.PriorOutcome.ShouldNotBeNull(), accepted);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, "reject")]
    [InlineData(true, "reject")]
    [InlineData(false, "defer")]
    [InlineData(true, "defer")]
    [InlineData(false, "resume")]
    [InlineData(true, "resume")]
    [InlineData(false, "annotation")]
    [InlineData(true, "annotation")]
    public async Task AssociationCompetitionReauthorizesTheWinningReviewSet(bool durable, string operation)
    {
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var authorizer = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink), requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var command = ReviewScopeCommand(operation, clock.UtcNow);
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var token = TestContext.Current.CancellationToken;
        (await gateway.SubmitAsync(first, token)).IsAccepted.ShouldBeTrue();
        var winner = durable ? state.DomainRecords.Single() : memory.Records.Single();
        winner.VerifiedDecisionProjects.ShouldBe(["project-001", "project-002"], ignoreOrder: true);
        var reduced = Principal(BoundTenant, new Claim("eventstore:surface", "ui"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
        var alias = Submission(reduced, command, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC");
        var alternative = Submission(reduced, confirm, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBD");
        foreach (var request in new[] { first, alias, alternative })
        {
            var denied = await gateway.SubmitAsync(request, token);
            denied.Accepted.ShouldBeNull();
            denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            Serialized(denied.Problem).ShouldNotContain("project-002");
        }
        dispatcher.DispatchCount.ShouldBe(1);
        sink.Records.ShouldBeEmpty();
        _ = UiReviewer();
        foreach (var request in new[] { first, alias })
        {
            var replay = await gateway.SubmitAsync(request, token);
            AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), winner.PriorOutcome.ShouldNotBeNull());
        }

        var competitor = CompetingRejection();
        var next = Submission(competitor.Principal, confirm, commandId: competitor.Request.CommandId);
        (await gateway.SubmitAsync(next, token)).Problem!.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        sink.Records.ShouldBeEmpty();
        ((ClaimsIdentity)competitor.Principal.Identity!).AddClaim(new(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002"));
        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.SetEvidence(competitor.Principal);
        var conflict = await gateway.SubmitAsync(next, token);
        conflict.Problem.ShouldNotBeNull().Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        sink.Records.Single().EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
        var ownConflict = await gateway.SubmitAsync(alternative, token);
        ownConflict.Problem.ShouldNotBeNull().Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        sink.Records.Count.ShouldBe(2);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false, "defer")]
    [InlineData(true, false, "defer")]
    [InlineData(false, false, "resume")]
    [InlineData(true, false, "resume")]
    [InlineData(false, false, "annotation")]
    [InlineData(true, false, "annotation")]
    public async Task AssociationReplayRequiresVerifiedScopeEvenForAnEmptyReview(bool durable, bool verified, string operation = "reject")
    {
        var clock = new FixedClock();
        var authorizer = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var first = Submission(UiReviewer(), ReviewScopeCommand(operation, clock.UtcNow), origin: ChatBotSurfaceOrigin.Ui);
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            if (!verified) { return; }
            var principal = context.Actor.Principal.ShouldBeOfType<Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId, [],
                cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
        });
        var gateway = Gateway(dispatcher, clock: clock, attempts: new(clock, sink), requestAuthorizer: authorizer,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(new FakeCoarseIdempotencyStateClient(), clock)
                : new InMemoryCoarseIdempotencyStore(clock), commandAllowlist: new ChatBotSpineCommandAllowlist());
        var token = TestContext.Current.CancellationToken;
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var replay = await gateway.SubmitAsync(first, token);
        var competition = await gateway.SubmitAsync(CompetingRejection(), token);
        if (verified)
        {
            AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), accepted);
            competition.Problem!.Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
            sink.Records.ShouldHaveSingleItem();
        }
        else
        {
            replay.Accepted.ShouldBeNull();
            replay.Problem!.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            competition.Problem!.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            sink.Records.ShouldBeEmpty();
        }
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationRecoveredReceiptAndStoredIdentityRetainTheReviewScope(bool queued)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var authorizer = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        var first = Submission(UiReviewer(), CompetingRejection().Request.Command, origin: ChatBotSurfaceOrigin.Ui);
        var state = new FakeCoarseIdempotencyStateClient();
        var queue = new RecordingReplayIntentQueue();
        var dispatcher = new RecordingDispatcher(beforeAcceptance: async (context, cancellation) =>
        {
            var principal = context.Actor.Principal.ShouldBeOfType<Hexalith.ChatBot.Server.Authorization.ChatBotAuthorityPrincipal>();
            (await authorizer.RefreshAssociationAsync(principal, confirm.AssociationId, confirm.IntakeId,
                ["project-001", "project-002"], cancellation, context.Submission.Request.CommandType).ConfigureAwait(false)).ShouldBeTrue();
            if (queued)
            {
                (await context.BindDispatchTargetAsync(confirm.AssociationId, cancellation).ConfigureAwait(false)).ShouldBeTrue();
                context.MarkSdkSubmissionAccepted();
                state.ThrowOutcomeWrites = 100;
            }
            else
            {
                state.RejectIdentityOutcomeSaves = 100;
            }
        });
        var result = await Gateway(dispatcher, clock: clock, replayQueue: queue, requestAuthorizer: authorizer,
            idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist()).SubmitAsync(first, token);
        result.IsAccepted.ShouldBe(!queued);
        state.IdentityRecords.Single().PriorOutcome.ShouldBeNull();
        var expected = queued ? queue.Snapshot().Single().AcceptedOutcome! : result.Accepted!;
        state.RejectIdentityOutcomeSaves = state.ThrowOutcomeWrites = 0;
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var replacement = new RecordingDispatcher();
        var gateway = Gateway(replacement, clock: clock, replayQueue: queue, attempts: new(clock, sink),
            requestAuthorizer: authorizer, idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        _ = Principal(BoundTenant, new Claim("eventstore:surface", "ui"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"));
        var denied = await gateway.SubmitAsync(first, token);
        denied.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        denied.Accepted.ShouldBeNull();
        sink.Records.ShouldBeEmpty();
        queue.Snapshot().ShouldBeEmpty();
        state.IdentityRecords.Single().DomainReservation!.VerifiedDecisionProjects.ShouldBe(["project-001", "project-002"], ignoreOrder: true);
        _ = UiReviewer();
        AssertPreparedOutcome((await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull(), expected);
        replacement.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationRationaleChangeConflictsWithoutReplacingOriginalOutcome(bool durable)
    {
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var token = TestContext.Current.CancellationToken;
        var accepted = (await gateway.SubmitAsync(Submission(UiReviewer(), AssociationDecisionCommand()), token)).Accepted.ShouldNotBeNull();
        var changed = Submission(UiReviewer(), AssociationDecisionCommand("Another rationale"), commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        var conflict = await gateway.SubmitAsync(changed, token);
        conflict.Problem.ShouldNotBeNull().Code.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        dispatcher.DispatchCount.ShouldBe(1);
        var record = durable ? state.DomainRecords.Single() : memory.Records.Single();
        AssertPreparedOutcome(record.PriorOutcome.ShouldNotBeNull(), accepted);
    }

    [Theory]
    [InlineData("replay")]
    [InlineData("wrong-receipt-slot")]
    [InlineData("missing-receipt-slot")]
    [InlineData("skip-zero")]
    [InlineData("skip-omitted")]
    [InlineData("wrong-disposition")]
    [InlineData("missing-note-event")]
    [InlineData("extra-event")]
    [InlineData("foreign-actor")]
    [InlineData("denied-project")]
    [InlineData("missing-project")]
    [InlineData("competitor")]
    [InlineData("command-id-collision")]
    [InlineData("forged-slot")]
    [InlineData("missing-revision")]
    [InlineData("negative-revision")]
    [InlineData("different-concurrency")]
    [InlineData("different-outer-slot")]
    [InlineData("same-intake")]
    [InlineData("malformed")]
    [InlineData("noncanonical-id")]
    [InlineData("deferred")]
    [InlineData("deferred-competition")]
    [InlineData("resumed")]
    [InlineData("resumed-competition")]
    [InlineData("resumed-extra")]
    [InlineData("correcting")]
    [InlineData("delayed")]
    [InlineData("corrected")]
    public async Task AssociationReceiptValidatesCommittedDispositionAndAuthorizesCompetition(string scenario)
    {
        var clock = new FixedClock();
        var token = TestContext.Current.CancellationToken;
        var authorizer = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock);
        var confirm = AssociationDecisionCommand();
        object command = scenario switch
        {
            "skip-zero" or "skip-omitted" => new Contracts.Commands.SkipEmailAssociation(
                confirm.AssociationId, confirm.IntakeId, confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion,
                Contracts.Identities.AssociationDecisionSlot.ForRound(confirm.AssociationId, 0), 0, "duplicate", "proof-001"),
            "deferred" or "deferred-competition" => new Contracts.Commands.DeferEmailProjectAssociation(
                confirm.AssociationId, confirm.IntakeId, Contracts.Enums.AssociationDecisionKind.Defer, null,
                confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion)
                { ExpectedRevision = 1, DecisionSlotId = confirm.DecisionSlotId, Reason = "waiting", OwnerId = ActorId, RevisitAt = clock.UtcNow.AddDays(1) },
            "resumed" or "resumed-competition" or "resumed-extra" => new Contracts.Commands.ResumeEmailAssociationReview(
                confirm.AssociationId, confirm.IntakeId, confirm.CandidateEvidenceFingerprint, 1, confirm.SchemaVersion, confirm.DecisionSlotId!, 1),
            "correcting" or "delayed" or "corrected" => new Contracts.Commands.AddWorkflowResolutionAnnotation(
                confirm.AssociationId, confirm.IntakeId, CorrelationId, "note-123", confirm.DecisionSlotId!, 1, confirm.SchemaVersion),
            _ => confirm,
        };
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var original = new Hexalith.ChatBot.Server.Authentication.ChatBotRequestContext(
            ActorId, BoundTenant, "human", null, first.Origin, first.Principal);
        var authority = await authorizer.AuthorizeAsync(original, first.Request.CommandType, false, command, token);
        var principal = authority.Principal.ShouldNotBeNull();
        var context = new ChatBotGatewayContext(first, new(ActorId, principal, "human", null, original), new(BoundTenant));
        var scope = principal.ReceiptScope.Where(item => scenario != "missing-project" || item.Owner != "Projects").ToArray();
        var receipt = new ChatBotCommittedReceipt(BoundTenant, scenario == "foreign-actor" ? "actor-foreign" : ActorId,
            first.Request.CommandType, scope, ChatBotReceiptFingerprint.Create(context),
            scenario switch { "skip-zero" or "skip-omitted" => 1, "missing-note-event" => 2, "extra-event" => 4, "resumed-extra" => 3, _ => ReferenceEquals(command, confirm) ? 3 : 2 },
            new()
            {
                CommandId = first.Request.CommandId, OperationId = first.Request.CommandId,
                CorrelationId = CorrelationId, AcceptedAt = clock.UtcNow,
                LifecycleState = scenario switch
                {
                    "skip-zero" or "skip-omitted" => Client.Generated.LifecycleState.Skipped,
                    "wrong-disposition" => Client.Generated.LifecycleState.Rejected,
                    "deferred" or "deferred-competition" => Client.Generated.LifecycleState.Deferred,
                    "resumed" or "resumed-competition" or "resumed-extra" => Client.Generated.LifecycleState.NeedsReview,
                    "correcting" => Client.Generated.LifecycleState.Correcting,
                    "delayed" => Client.Generated.LifecycleState.CorrectionDelayed,
                    "corrected" => Client.Generated.LifecycleState.Corrected,
                    _ => Client.Generated.LifecycleState.Associated,
                },
                ReasonCode = ChatBotMessageCode.Command_accepted,
            }, Hexalith.ChatBot.Server.Association.AssociationRoutingAudit.Digest(scope), scenario switch
            {
                "wrong-receipt-slot" => first.Request.CommandId,
                "missing-receipt-slot" => null,
                _ => Server.Association.AssociationDecisionInput.From((IChatBotCommand)command).Slot,
            });
        if (scenario == "noncanonical-id")
        {
            receipt.Outcome.CommandId = receipt.Outcome.OperationId = first.Request.CommandId.ToLowerInvariant();
        }
        var reader = new SyntheticCommittedReceiptReader(receipt);
        var sink = new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink();
        var store = new InMemoryCoarseIdempotencyStore(clock);
        var pipeline = new ChatBotCommandAdmissionPipeline(
            new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(), new PassThroughApprovalGate(),
            store, new RecordingAuditWriter(), new RecordingReplayIntentQueue(), new RecordingOperatorAlertSink(),
            new InMemoryOperationStatusStore(), clock, new CommandSubmissionLifecycleTransitionGuard(),
            new ChatBotSpineCommandAllowlist(), authorizer, committedReceipts: reader, attempts: new(clock, sink));

        bool competition = scenario is "competitor" or "deferred-competition" or "resumed-competition";
        var incoming = competition || scenario is "denied-project" or "missing-project" or "command-id-collision"
            ? CompetingRejection(scenario != "denied-project") : first;
        if (scenario == "command-id-collision") { incoming.Request.CommandId = first.Request.CommandId; }
        if (scenario is "forged-slot" or "missing-revision" or "negative-revision" or "different-concurrency" or "different-outer-slot" or "same-intake" or "malformed")
        {
            incoming.Request.Command = scenario switch
            {
                "forged-slot" => confirm with { DecisionSlotId = first.Request.CommandId },
                "missing-revision" => confirm with { ExpectedRevision = null },
                "negative-revision" => confirm with { ExpectedRevision = -1 },
                "same-intake" => confirm with { IntakeId = confirm.AssociationId },
                "malformed" => JsonSerializer.SerializeToElement(new { confirm.AssociationId, confirm.IntakeId, confirm.ProjectId, decisionKind = "unknown" }),
                _ => confirm,
            };
            if (scenario == "different-outer-slot") { incoming.Request.Concurrency = new() { ExpectedRevision = 1, DecisionSlotId = first.Request.CommandId }; }
            if (scenario == "different-concurrency") { incoming.Request.Concurrency = new() { ExpectedRevision = 2 }; }
            var invalid = await pipeline.AdmitAsync(incoming, token);
            invalid.ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
            reader.Reads.ShouldBeEmpty();
            store.RecordCount.ShouldBe(0);
            return;
        }

        if (scenario == "skip-omitted")
        {
            var json = JsonSerializer.SerializeToNode(command)!.AsObject();
            json.Remove("ExpectedRevision").ShouldBeTrue();
            incoming.Request.Command = JsonSerializer.SerializeToElement(json);
            (await pipeline.AdmitAsync(incoming, token)).ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
            reader.Reads.ShouldBeEmpty();
            store.RecordCount.ShouldBe(0);
            return;
        }
        var result = await pipeline.AdmitAsync(incoming, token);
        reader.Reads.Single().Operation.ShouldBe(scenario == "skip-zero"
            ? Contracts.Identities.AssociationDecisionSlot.ForRound(confirm.AssociationId, 0) : confirm.DecisionSlotId);
        store.RecordCount.ShouldBe(0);
        if (competition)
        {
            result.ReasonCode.ShouldBe(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
            result.PriorOutcome.ShouldBeNull();
            var attempt = sink.Records.ShouldHaveSingleItem();
            attempt.ActorId.ShouldBe("actor-beta");
            attempt.EvidenceReferences.ShouldContain($"original:{first.Request.CommandId}");
            attempt.DecisionSlotReference.ShouldStartWith("decision-slot:");
            attempt.EvidenceReferences.ShouldContain("original-digest-kind:receipt-fingerprint");
        }
        else if (scenario is "skip-zero" or "replay" or "deferred" or "resumed" or "correcting" or "delayed" or "corrected")
        {
            result.PriorOutcome.ShouldBeSameAs(receipt.Outcome);
        }
        else
        {
            result.ReasonCode.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            result.PriorOutcome.ShouldBeNull();
            sink.Records.ShouldBeEmpty();
        }
    }

    private static ChatBotCommandSubmission CompetingRejection(bool authorizedProject = true, string? intakeId = null)
    {
        var actor = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(
            new ClaimsIdentity([new("sub", "actor-beta"), new("eventstore:surface", "ui"), new("eventstore:tenant", BoundTenant),
                new(ParticipantAuthorizationStage.ProjectOwnerClaim, authorizedProject ? "project-001" : "project-002")], "test")));
        var confirm = AssociationDecisionCommand();
        var reject = new Hexalith.ChatBot.Contracts.Commands.RejectEmailProjectAssociation(
            confirm.AssociationId, intakeId ?? confirm.IntakeId, Hexalith.ChatBot.Contracts.Enums.AssociationDecisionKind.Reject,
            null, confirm.CandidateEvidenceFingerprint, confirm.SourceVersion, confirm.SchemaVersion)
        {
            ExpectedRevision = confirm.ExpectedRevision, DecisionSlotId = confirm.DecisionSlotId, Reason = "no-match",
        };
        return Submission(actor, reject, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");
    }

    [Fact]
    public async Task AssociationDecisionPreCommitAuditUnavailableShouldAbortAdmissionQueueReplayAndSkipDispatch()
    {
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() },
            replayQueue: replayQueue,
            alertSink: alerts,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationDecisionCommand(commandNote: "metadata-only rationale"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        idempotencyStore.RecordCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents.Single().CommandName.ShouldBe(nameof(Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject));
        alerts.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);

        Serialized(result.Problem).ShouldNotContain("metadata-only rationale", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("project-001", Case.Insensitive);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AssociationRationaleReplaysCanonicalUnicodeAcrossDeliveryIds(bool durable, bool composedFirst)
    {
        const string composed = "Reviewed caf\u00e9";
        const string decomposed = "Reviewed cafe\u0301";
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var first = Submission(UiReviewer(), AssociationDecisionCommand(composedFirst ? composed : decomposed));
        var accepted = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var equivalent = AssociationDecisionCommand(composedFirst ? decomposed : composed);
        foreach (string id in new[] { first.Request.CommandId, "01ARZ3NDEKTSV4RRFFQ69G5FBB" })
        {
            var replay = await gateway.SubmitAsync(Submission(UiReviewer(), equivalent, commandId: id), token);
            AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), accepted);
        }
        var original = durable ? state.DomainRecords.Single() : memory.Records.Single();
        string legacyDigest = Server.Association.AssociationRoutingAudit.Digest(AssociationDecisionCommand(composed));
        original.CanonicalEquivalenceHash.ShouldBe(CoarseIdempotencyCanonicalizer.HashUtf8(string.Join('\u001f',
            original.CoarseKeyHash, original.CommandType, original.RequesterId, first.Origin.ToString(), legacyDigest)));
        (durable ? state.IdentityRecords.Count : memory.IdentityCount).ShouldBe(2);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationCorrectionReservesEachRevisionAndReplaysEarlierWinner(bool durable)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var state = new FakeCoarseIdempotencyStateClient();
        var memory = new InMemoryCoarseIdempotencyStore(clock);
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(dispatcher, clock: clock,
            idempotencyStore: durable ? new DaprCoarseIdempotencyStore(state, clock) : memory,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var command = AssociationCorrectionCommand();
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var next = command with
        {
            PriorProjectId = command.TargetProjectId,
            TargetProjectId = command.PriorProjectId,
            SourceVersion = 3,
            ExpectedRevision = 3,
            DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(command.AssociationId, 3),
        };
        var second = Submission(UiReviewer(), next, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        var original = (await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var advanced = (await gateway.SubmitAsync(second, token)).Accepted.ShouldNotBeNull();
        advanced.CommandId.ShouldBe(second.Request.CommandId);
        var conflict = await gateway.SubmitAsync(Submission(UiReviewer(), command with { TargetProjectId = "project-003" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC"), token);
        conflict.Problem.ShouldNotBeNull().Code.ShouldBe("idempotency_conflict_correction");
        AssertPreparedOutcome((await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull(), original);
        AssertPreparedOutcome((await gateway.SubmitAsync(Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui,
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBD"), token)).Accepted.ShouldNotBeNull(), original);
        AssertPreparedOutcome((await gateway.SubmitAsync(second, token)).Accepted.ShouldNotBeNull(), advanced);
        var records = durable ? state.DomainRecords : memory.Records;
        records.Count.ShouldBe(2);
        records.Select(record => record.CoarseKeyHash).Distinct().Count().ShouldBe(2);
        records.ShouldAllBe(record => record.ExpiresAt == DateTimeOffset.MaxValue);
        AssertPreparedOutcome(records.Single(row => row.CommandId == original.CommandId).PriorOutcome.ShouldNotBeNull(), original);
        AssertPreparedOutcome(records.Single(row => row.CommandId == advanced.CommandId).PriorOutcome.ShouldNotBeNull(), advanced);
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AssociationCorrectionReclaimsOnlyExpiredUndispatchedLegacyReservations(bool receipt, bool dispatching)
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var command = AssociationCorrectionCommand();
        var proposed = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(
            DirectContext(command, "01ARZ3NDEKTSV4RRFFQ69G5FAY"), clock.UtcNow.AddMinutes(-5));
        var legacy = proposed with
        {
            CoarseKeyHash = proposed.LegacyKeyHash.ShouldNotBeNull(), LegacyKeyHash = null, ReservationId = "interrupted",
            ReservationLeaseExpiresAt = clock.UtcNow.AddMinutes(-1),
            DispatchState = dispatching ? CoarseDispatchState.Dispatching : CoarseDispatchState.Reserved,
        };
        var state = new FakeCoarseIdempotencyStateClient();
        state.SeedDomain(legacy);
        if (receipt) { (await state.TrySaveDomainAsync("domain-receipt:" + legacy.CoarseKeyHash, legacy, string.Empty, token)).ShouldBeTrue(); }
        var dispatcher = new RecordingDispatcher();
        var gateway = Gateway(dispatcher, clock: clock, idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var result = await gateway.SubmitAsync(Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui,
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), token);
        result.IsAccepted.ShouldBe(!dispatching);
        dispatcher.DispatchCount.ShouldBe(dispatching ? 0 : 1);
        state.IdentityRecords.Count.ShouldBe(dispatching ? 0 : 1);
        string expectedKey = dispatching ? legacy.CoarseKeyHash : proposed.CoarseKeyHash;
        state.DomainRecords.Single().CoarseKeyHash.ShouldBe(expectedKey);
        state.ReceiptRecords.Single().CoarseKeyHash.ShouldBe(expectedKey);
    }

    [Fact]
    public async Task AssociationCorrectionKeepsHistoricalActorReservationAndUsesItsAuditedRevision()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        var prior = new InMemoryCoarseIdempotencyStore(clock);
        var audit = new RecordingAuditWriter();
        var dispatcher = new RecordingDispatcher();
        var command = AssociationCorrectionCommand();
        var first = Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui);
        var initial = Gateway(dispatcher, clock: clock, idempotencyStore: prior, auditWriter: audit,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var accepted = (await initial.SubmitAsync(first, token)).Accepted.ShouldNotBeNull();
        var current = prior.Records.Single();
        var legacy = current with { CoarseKeyHash = current.LegacyKeyHash.ShouldNotBeNull(), LegacyKeyHash = null };
        var state = new FakeCoarseIdempotencyStateClient();
        state.SeedDomain(legacy);
        var history = new RecordingAuditWriter();
        var gateway = Gateway(dispatcher, clock: clock, idempotencyStore: new DaprCoarseIdempotencyStore(state, clock, history),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var replay = await gateway.SubmitAsync(Submission(UiReviewer(), command, origin: ChatBotSurfaceOrigin.Ui,
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"), token);
        AssertPreparedOutcome(replay.Accepted.ShouldNotBeNull(), accepted);
        var next = Submission(UiReviewer(), command with
        {
            PriorProjectId = command.TargetProjectId,
            TargetProjectId = command.PriorProjectId,
            SourceVersion = 3,
            ExpectedRevision = 3,
            DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(command.AssociationId, 3),
        }, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBC");
        (await gateway.SubmitAsync(next, token)).IsAccepted.ShouldBeFalse();
        var evidence = audit.GetPostCommitEnvelopes(legacy.TenantId, legacy.CommandId).Single();
        await history.RecordPostCommitAsync(evidence with { IdempotencyKey = legacy.CoarseKeyHash }, token);
        var conflict = await gateway.SubmitAsync(Submission(UiReviewer(), command with { TargetProjectId = "project-003" },
            origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBD"), token);
        conflict.Problem.ShouldNotBeNull().Code.ShouldBe("idempotency_conflict_correction");
        var advanced = (await gateway.SubmitAsync(next, token)).Accepted.ShouldNotBeNull();
        advanced.CommandId.ShouldBe(next.Request.CommandId);
        AssertPreparedOutcome((await gateway.SubmitAsync(first, token)).Accepted.ShouldNotBeNull(), accepted);
        // A modern per-round receipt remains authoritative even after historical audit retention ends.
        var restarted = Gateway(dispatcher, clock: clock, idempotencyStore: new DaprCoarseIdempotencyStore(state, clock),
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        var fresh = Submission(UiReviewer(), next.Request.Command, origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBE");
        AssertPreparedOutcome((await restarted.SubmitAsync(fresh, token)).Accepted.ShouldNotBeNull(), advanced);
        state.DomainRecords.ShouldContain(legacy);
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Fact]
    public async Task AssociationCorrectionShouldUseIndefiniteActorScopedIdempotencyAndUiAuditOrigin()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationCorrectionCommand(), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult duplicate = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationCorrectionCommand(rationale: "Same safe metadata."), origin: ChatBotSurfaceOrigin.Ui, commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        duplicate.IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        duplicate.Accepted!.CommandId.ShouldBe(first.Accepted!.CommandId);

        CoarseIdempotencyRecord record = idempotencyStore.Records.Single();
        record.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.Correction.Code);
        record.CommandType.ShouldBe(nameof(Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation));
        record.ExpiresAt.ShouldBe(DateTimeOffset.MaxValue);
        auditWriter.Envelopes.Select(static envelope => envelope.SurfaceOrigin).ShouldBe(["ui", "ui"]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.SourceEvidenceRefs.Any(static reference => reference.Contains("hash-project-002", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ConflictingAssociationCorrectionShouldReturnMetadataOnlyConflictAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult first = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationCorrectionCommand(), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult conflict = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationCorrectionCommand(targetProjectId: "project-003"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        first.IsAccepted.ShouldBeTrue();
        conflict.IsAccepted.ShouldBeFalse();
        conflict.Problem.ShouldNotBeNull();
        conflict.Problem.Status.ShouldBe(409);
        conflict.Problem.Code.ShouldBe("idempotency_conflict_correction");
        dispatcher.DispatchCount.ShouldBe(1);

        string serialized = Serialized(conflict.Problem);
        serialized.ShouldNotContain("project-002", Case.Insensitive);
        serialized.ShouldNotContain("project-003", Case.Insensitive);
        serialized.ShouldNotContain("Wrong project", Case.Insensitive);
    }

    [Fact]
    public async Task AssociationCorrectionPreCommitAuditUnavailableShouldAbortAdmissionQueueReplayAndSkipDispatch()
    {
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            new RecordingDispatcher(),
            auditWriter: new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() },
            replayQueue: replayQueue,
            alertSink: alerts,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(UiReviewer(), AssociationCorrectionCommand(rationale: "metadata-only correction rationale"), origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        idempotencyStore.RecordCount.ShouldBe(0);
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents.Single().CommandName.ShouldBe(nameof(Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation));
        alerts.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain("metadata-only correction rationale", Case.Insensitive);
        serialized.ShouldNotContain("project-002", Case.Insensitive);
        serialized.ShouldNotContain("hash-project-002", Case.Insensitive);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("ambiguous")]
    [InlineData("malformed")]
    public async Task MailboxIntakeMissingTenantContextShouldFailClosedBeforeDurableStateWork(string scenario)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        RecordingReplayIntentQueue replayQueue = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            auditWriter: auditWriter,
            replayQueue: replayQueue,
            alertSink: alerts,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ClaimsPrincipal principal = Principal(null);
        if (scenario == "ambiguous")
        {
            ((ClaimsIdentity)principal.Identity!).AddClaims([new("tenant", "tenant-alpha"), new("tenant", "tenant-beta")]);
        }
        else if (scenario == "malformed")
        {
            ((ClaimsIdentity)principal.Identity!).AddClaim(new("tenant", "malformed tenant"));
        }

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(principal, MailboxCommand(), origin: ChatBotSurfaceOrigin.Mailbox),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Single().SurfaceOrigin.ShouldBe("mailbox");
        replayQueue.Intents.Single().Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents.Single().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);
        replayQueue.Intents.Single().TenantId.ShouldBe("unresolved");
        replayQueue.Intents.Single().CommandName.ShouldBe(nameof(Hexalith.ChatBot.Contracts.Commands.CaptureMailboxMessageIntake));
        alerts.Alerts.Single().Kind.ShouldBe(OperatorAlertKind.TenantScopeUnresolved);
        alerts.Alerts.Single().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain(BoundTenant, Case.Insensitive);
        serialized.ShouldNotContain("graph-message-001", Case.Insensitive);
        serialized.ShouldNotContain("controlled-mailbox-001", Case.Insensitive);
    }

    [Fact]
    public async Task AuditEnvelopeShouldNormalizeUntrustedAuditMetadata()
    {
        RecordingAuditWriter auditWriter = new();
        using JsonDocument command = JsonDocument.Parse(
            """
            {
              "tenantId": "tenant-alpha",
              "noteId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "resourceName": "payload-sentinel raw exception /home/administrator/project-secret.txt"
            }
            """);
        ClaimsPrincipal principal = Principal(
            BoundTenant,
            new Claim("untrusted_actor_display", nameof(RecordGovernedNote)),
            new Claim("idempotency_key", "secret-token-/home/administrator/project-secret.txt"));
        CommandGateway gateway = Gateway(new RecordingDispatcher(), auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                principal,
                command.RootElement.Clone(),
                nameof(RecordGovernedNote)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        auditWriter.Envelopes.Count.ShouldBe(2);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.ActorType == "human");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.IdempotencyKey != null && envelope.IdempotencyKey.Length == 64);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == nameof(RecordGovernedNote));

        string serialized = JsonSerializer.Serialize(auditWriter.Envelopes, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("payload-sentinel", Case.Insensitive);
        serialized.ShouldNotContain("raw exception", Case.Insensitive);
        serialized.ShouldNotContain("/home/administrator", Case.Insensitive);
        serialized.ShouldNotContain("project-secret.txt", Case.Insensitive);
        serialized.ShouldNotContain("secret-token", Case.Insensitive);
    }

    [Fact]
    public static void StateWritingPathInventoryShouldDriveFailClosedAuditCoverage()
    {
        string[] expectedCodes =
        [
            "m365-mailbox-intake",
            "deterministic-association",
            "ambiguous-user-association",
            "correction",
            "ai-action-proposal",
            "approval-decision",
            "command-execution",
            "outbound-draft-creation",
            "outbound-send",
            "tenant-policy-mutation",
            "allowlist-mutation",
        ];

        ChatBotStateWritingPathInventory.Paths
            .Select(static path => path.Code)
            .ShouldBe(expectedCodes, ignoreOrder: false);
        ChatBotStateWritingPathInventory.Paths
            .Select(static path => path.Code)
            .Distinct(StringComparer.Ordinal)
            .Count()
            .ShouldBe(ChatBotStateWritingPathInventory.Paths.Count);
        ChatBotStateWritingPathInventory.Paths
            .ShouldAllBe(static path => string.Equals(
                path.AuditCommitSeam,
                ChatBotStateWritingPathInventory.RequiredAuditCommitSeam,
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingAuthenticationShouldReturnSafeProblemDetailsAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity())), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(401);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Authentication_failure);
        result.Problem.Code.ShouldBe("authentication_denied");
        result.Problem.CorrelationId.ShouldBe(CorrelationId);
        result.Problem.TaskId.ShouldBe(TaskId);
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task MissingTenantContextShouldReturnSafeProblemDetailsAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(null), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Category.ShouldBe(ProblemDetailsCategory.Authorization_denied);
        result.Problem.Code.ShouldBe("authorization_denied");
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);
        Serialized(result.Problem).ShouldNotContain(BoundTenant, Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task AmbiguousTenantContextShouldFailClosedAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(PrincipalWithTenantClaims(BoundTenant, OtherTenant), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Code.ShouldBe("authorization_denied");
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain(BoundTenant, Case.Insensitive);
        serialized.ShouldNotContain(OtherTenant, Case.Insensitive);
        serialized.ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task MalformedTenantContextShouldFailClosedAndSkipDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(PrincipalWithTenantClaims("tenant alpha"), new TenantScopedCommand(BoundTenant, "payload-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Code.ShouldBe("authorization_denied");
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        auditWriter.AuthorizationFailures[0].ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);
        Serialized(result.Problem).ShouldNotContain("tenant alpha", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("payload-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task CrossTenantTargetMismatchShouldAuditOnceAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(OtherTenant, "restricted-project-sentinel")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Code.ShouldBe("authorization_denied");
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures[0];
        fact.TenantId.ShouldBe(BoundTenant);
        fact.ActorId.ShouldBe(ActorId);
        fact.CommandType.ShouldBe(nameof(RecordGovernedNote));
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMismatch);
        fact.CorrelationId.ShouldBe(CorrelationId);
        fact.TaskId.ShouldBe(TaskId);
        fact.SurfaceOrigin.ShouldBe("api");

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain(BoundTenant, Case.Insensitive);
        serialized.ShouldNotContain(OtherTenant, Case.Insensitive);
        serialized.ShouldNotContain("restricted-project-sentinel", Case.Insensitive);
    }

    [Fact]
    public async Task CrossTenantScopedIdentifierMismatchShouldAuditOnceAndNeverDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: auditWriter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedIdentifierCommand($"{OtherTenant}:projects:project-1")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Code.ShouldBe("authorization_denied");
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures[0];
        fact.TenantId.ShouldBe(BoundTenant);
        fact.ActorId.ShouldBe(ActorId);
        fact.CommandType.ShouldBe(nameof(RecordGovernedNote));
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMismatch);
        fact.CorrelationId.ShouldBe(CorrelationId);
        fact.TaskId.ShouldBe(TaskId);

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain(BoundTenant, Case.Insensitive);
        serialized.ShouldNotContain(OtherTenant, Case.Insensitive);
        serialized.ShouldNotContain("project-1", Case.Insensitive);
    }

    [Fact]
    public async Task AuthorizationDeniedAndSafeNotFoundShouldBeIndistinguishableToCaller()
    {
        RecordingDispatcher deniedDispatcher = new();
        RecordingDispatcher hiddenDispatcher = new();
        CommandGateway deniedGateway = Gateway(
            deniedDispatcher,
            authorizationStage: new DenyingAuthorizationStage(ChatBotAuthorizationReasonCodes.AuthorizationDenied));
        CommandGateway hiddenGateway = Gateway(
            hiddenDispatcher,
            authorizationStage: new DenyingAuthorizationStage(ChatBotAuthorizationReasonCodes.SafeNotFound));

        ChatBotGatewayResult denied = await deniedGateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "denied-resource")),
            TestContext.Current.CancellationToken);
        ChatBotGatewayResult hidden = await hiddenGateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "missing-resource")),
            TestContext.Current.CancellationToken);

        deniedDispatcher.DispatchCount.ShouldBe(0);
        hiddenDispatcher.DispatchCount.ShouldBe(0);
        denied.Problem.ShouldNotBeNull();
        hidden.Problem.ShouldNotBeNull();
        denied.Problem.Status.ShouldBe(hidden.Problem.Status);
        denied.Problem.Category.ShouldBe(hidden.Problem.Category);
        denied.Problem.Code.ShouldBe(hidden.Problem.Code);
        denied.Problem.Message.ShouldBe(hidden.Problem.Message);
        denied.Problem.ClientAction.ShouldBe(hidden.Problem.ClientAction);
        denied.Problem.Retryable.ShouldBe(hidden.Problem.Retryable);
        denied.Problem.Details.Visibility.ShouldBe(hidden.Problem.Details.Visibility);
    }

    [Fact]
    public async Task AuthorizationDenialFeedsFailureCounterWithBoundTenantOnly()
    {
        // Story 8.4 (AC5): the gateway feeds the in-process authorization-failure counter on a denial, with the bound
        // tenant only (never actor/command/reason — NFR2) — the capture point that drives the spike alert evaluator.
        RecordingDispatcher dispatcher = new();
        RecordingAuthorizationFailureCounter counter = new();
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new DenyingAuthorizationStage(ChatBotAuthorizationReasonCodes.AuthorizationDenied),
            authorizationFailureCounter: counter);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "denied-resource")),
            TestContext.Current.CancellationToken);

        result.Problem.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(0);
        // Exactly one tenant-only failure recorded; the counter's surface carries nothing but the bound tenant ref.
        counter.RecordedTenants.ShouldHaveSingleItem().ShouldBe(BoundTenant);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AdmissionDenialAuditFailurePreservesCallerCancellation(bool abortCaller, bool dependencyCancelled)
    {
        using CancellationTokenSource caller = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter writer = new()
        {
            OnAuthorizationFailure = () =>
            {
                if (abortCaller)
                {
                    caller.Cancel();
                }

                throw dependencyCancelled
                    ? new OperationCanceledException("audit-provider-diagnostic")
                    : new IOException("audit-provider-diagnostic");
            },
        };
        CommandGateway gateway = Gateway(dispatcher, auditWriter: writer,
            authorizationStage: new DenyingAuthorizationStage(ChatBotAuthorizationReasonCodes.AuthorizationDenied));
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "denied-resource"));

        if (abortCaller)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => gateway.SubmitAsync(submission, caller.Token).AsTask());
        }
        else
        {
            ChatBotGatewayResult result = await gateway.SubmitAsync(submission, caller.Token);
            result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
            Serialized(result.Problem).ShouldNotContain("audit-provider-diagnostic");
        }

        writer.AuthorizationFailures.ShouldHaveSingleItem();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    private sealed class RecordingAuthorizationFailureCounter : IAuthorizationFailureCounter
    {
        public List<string> RecordedTenants { get; } = [];

        public void Record(string tenantId, DateTimeOffset timestamp) => RecordedTenants.Add(tenantId);

        public IReadOnlyList<AuthorizationFailureReading> ReadAndReset() => [];
    }

    /// <summary>Policy and administration denials preserve their safe explanation through the admission boundary.</summary>
    /// <param name="reasonCode">The trusted authorization-stage reason.</param>
    /// <param name="catalogCode">The corresponding public catalog code.</param>
    /// <param name="nextAction">The permitted public action.</param>
    [Theory]
    [InlineData(ChatBotDisabledActionReasons.PolicyBlocked, ChatBotMessageCodes.RefusalBlockedAction, ProblemDetailsClientAction.Escalate)]
    [InlineData(ChatBotAuthorizationReasonCodes.NotificationRoutingUnauthorized, ChatBotMessageCodes.NotificationRoutingUnauthorized, ProblemDetailsClientAction.RequestAccess)]
    [InlineData(ChatBotAuthorizationReasonCodes.EscalationPolicyUnauthorized, ChatBotMessageCodes.EscalationPolicyUnauthorized, ProblemDetailsClientAction.RequestAccess)]
    public async Task PolicyAdministrationDenialShouldKeepSpecificCatalogProblem(
        string reasonCode, string catalogCode, ProblemDetailsClientAction nextAction)
    {
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, authorizationStage: new DenyingAuthorizationStage(reasonCode));

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "restricted-policy-target")),
            TestContext.Current.CancellationToken);

        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(catalogCode);
        result.IsAccepted.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        problem.Type.ShouldBe(ChatBotProblemTypes.AuthorizationDenied);
        problem.Status.ShouldBe(403);
        problem.Category.ShouldBe(ProblemDetailsCategory.Authorization_denied);
        problem.Code.ShouldBe(entry.Code);
        problem.Title.ShouldBe(entry.Headline);
        problem.Message.ShouldBe(entry.Reason);
        problem.ClientAction.ShouldBe(nextAction);
        problem.Retryable.ShouldBeFalse();
        problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        problem.SchemaVersion.ShouldBe(entry.Version);
        problem.CorrelationId.ShouldBe(CorrelationId);
        problem.TaskId.ShouldBe(TaskId);
        Serialized(problem).ShouldNotContain("restricted-policy-target");
    }

    [Theory]
    [InlineData(ChatBotAuthorizationReasonCodes.ServiceClientDisabled)]
    [InlineData(ChatBotAuthorizationReasonCodes.ServiceClientQuarantined)]
    [InlineData(ChatBotAuthorizationReasonCodes.AiActorDisabled)]
    [InlineData(ChatBotAuthorizationReasonCodes.AiActorQuarantined)]
    [InlineData(ChatBotAuthorizationReasonCodes.CommandCapabilityDisabled)]
    [InlineData(ChatBotAuthorizationReasonCodes.CommandCapabilityQuarantined)]
    public static void KnownControlDenialShouldKeepExistenceNeutralAccessGuidance(string reasonCode)
    {
        ProblemDetails problem = DefaultProblemDetailsFactory().CreateAuthorizationProblem(reasonCode, CorrelationId, TaskId);

        problem.Code.ShouldBe(reasonCode);
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RequestAccess);
        problem.Retryable.ShouldBeFalse();
        problem.Message.ShouldBe(ChatBotMessageCatalog.Resolve(reasonCode).Reason);
        problem.Message.ShouldNotContain(reasonCode);
    }

    [Theory]
    [InlineData(ChatBotAuthorizationReasonCodes.AssociationCorrectionProjectionUnavailable)]
    [InlineData(ChatBotAuthorizationReasonCodes.AssociationCorrectionWorkflowUnavailable)]
    [InlineData(ChatBotAuthorizationReasonCodes.ParticipantDirectoryDegraded)]
    [InlineData(ChatBotAuthorizationReasonCodes.ServiceClientRateLimited)]
    public static void KnownTransientAuthorizationFailureShouldKeepSafeRetry(string reasonCode)
    {
        ProblemDetails problem = DefaultProblemDetailsFactory().CreateAuthorizationProblem(reasonCode, CorrelationId, TaskId);

        problem.Code.ShouldNotBe(ChatBotMessageCodes.GenericDenial);
        problem.Retryable.ShouldBeTrue();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
        problem.Message.ShouldBe(ChatBotMessageCatalog.Resolve(problem.Code).Reason);
    }

    [Fact]
    public static void ProblemDetailsFactoryShouldReturnCatalogBackedCurrentGatewayProblems()
    {
        IChatBotProblemDetailsFactory factory = DefaultProblemDetailsFactory();

        ProblemDetails[] problems =
        [
            factory.CreateAuthorizationProblem(ChatBotAuthorizationReasonCodes.AuthenticationDenied, CorrelationId, TaskId),
            factory.CreateAuthorizationProblem(ChatBotAuthorizationReasonCodes.AuthorizationDenied, CorrelationId, TaskId),
            factory.CreateAuditUnavailable(CorrelationId, TaskId),
            factory.CreateIdempotencyConflict(CorrelationId, TaskId),
            factory.CreateInvalidLifecycleTransition(CorrelationId, TaskId),
            factory.CreateClassifierIndeterminate(CorrelationId, TaskId),
            factory.CreateApprovalRequired(CorrelationId, TaskId),
            factory.CreateCanonicalExecutionUnavailable(CorrelationId, TaskId),
        ];

        problems.Select(static problem => problem.Type).ShouldBe(
        [
            ChatBotProblemTypes.AuthorizationDenied,
            ChatBotProblemTypes.AuthorizationDenied,
            ChatBotProblemTypes.AuditUnavailable,
            ChatBotProblemTypes.IdempotencyConflict,
            ChatBotProblemTypes.InvalidLifecycleTransition,
            ChatBotProblemTypes.ClassifierIndeterminate,
            ChatBotProblemTypes.ApprovalRequired,
            ChatBotProblemTypes.CanonicalExecutionUnavailable,
        ]);

        foreach (ProblemDetails problem in problems)
        {
            ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(problem.Code);
            problem.Title.ShouldBe(entry.Headline);
            problem.Message.ShouldBe(entry.Reason);
            CatalogClientAction(problem.ClientAction).ShouldBe(entry.NextAction);
            problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
            Serialized(problem).ShouldNotContain("contact_support", Case.Insensitive);
        }

        // The CLI and MCP formatters render category and client action, so pin both terminal admission dispositions.
        ProblemDetails classifierIndeterminate = problems.Single(static problem => problem.Code == ChatBotMessageCodes.ClassifierIndeterminate);
        classifierIndeterminate.Status.ShouldBe(422);
        classifierIndeterminate.Category.ShouldBe(ProblemDetailsCategory.Validation_error);
        classifierIndeterminate.ClientAction.ShouldBe(ProblemDetailsClientAction.CorrectRequest);
        classifierIndeterminate.Retryable.ShouldBe(false);
        ProblemDetails approvalRequired = problems.Single(static problem => problem.Code == ChatBotMessageCodes.ApprovalRequired);
        approvalRequired.Status.ShouldBe(409);
        approvalRequired.Category.ShouldBe(ProblemDetailsCategory.Conflict);
        approvalRequired.ClientAction.ShouldBe(ProblemDetailsClientAction.Escalate);
        approvalRequired.Retryable.ShouldBe(false);

        // Pins the PRODUCER to the shared constant. The constant's value was covered by the Tier-3 contract theory,
        // but nothing called this factory method, so decoupling line 70 from ChatBotProblemTypes.DispatchUnavailable
        // left every non-Tier-3 test green while the gateway shipped a 503 the admission probe no longer
        // recognises -- exactly the drift extracting the constant was meant to end.
        ProblemDetails dispatchUnavailable = factory.CreateDispatchUnavailable(CorrelationId, TaskId);
        dispatchUnavailable.Type.ShouldBe(ChatBotProblemTypes.DispatchUnavailable);
        dispatchUnavailable.Status.ShouldBe(503);

        factory.CreateCommandNotAllowlisted(CorrelationId, TaskId)
            .Type.ShouldBe(ChatBotProblemTypes.CommandNotAllowlisted);

        ProblemDetails canonicalUnavailable = problems.Single(static problem => problem.Code == ChatBotMessageCodes.CanonicalExecutionUnavailable);
        canonicalUnavailable.Type.ShouldBe(ChatBotProblemTypes.CanonicalExecutionUnavailable);
        canonicalUnavailable.Status.ShouldBe(503);
        canonicalUnavailable.Category.ShouldBe(ProblemDetailsCategory.Internal_error);
        canonicalUnavailable.Retryable.ShouldBeFalse();
    }

    [Fact]
    public static void ProblemDetailsFactoryShouldRecordUncategorizedAuthorizationReasonWithoutRawInput()
    {
        InMemoryUserFacingMessageTelemetry telemetry = new();
        ChatBotProblemDetailsFactory factory = new(new CoarseUserFacingRedactionStage(), telemetry);
        string rawReason = "tenant-alpha project-alpha file-secret.txt party-alpha audit detail payload secret C:\\temp\\raw.txt /home/raw InvalidOperationException";
        int testThread = Environment.CurrentManagedThreadId;
        long fallbackCount = 0;
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == ChatBotMessageCatalog.FallbackMeterName &&
                instrument.Name == ChatBotMessageCatalog.FallbackCounterName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (Environment.CurrentManagedThreadId == testThread)
            {
                fallbackCount += value;
                tags.Length.ShouldBe(0);
            }
        });
        listener.Start();

        ProblemDetails problem = factory.CreateAuthorizationProblem(rawReason, CorrelationId, TaskId);

        problem.Code.ShouldBe(ChatBotMessageCodes.GenericDenial);
        problem.Message.ShouldBe(ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.GenericDenial).Reason);
        problem.Retryable.ShouldBeFalse();
        fallbackCount.ShouldBe(1);
        telemetry.Counts.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<(string CatalogVersion, string FallbackCode), int>(
            (ChatBotMessageCatalogVersion.Current, ChatBotMessageCodes.GenericDenial), 1));
        Serialized(problem).ShouldNotContain("project-alpha", Case.Insensitive);
        Serialized(problem).ShouldNotContain("InvalidOperationException", Case.Insensitive);
    }

    [Fact]
    public static void NonAuthorizationCatalogCodeShouldBecomeGenericAuthorizationDenial()
    {
        IChatBotProblemDetailsFactory factory = DefaultProblemDetailsFactory();

        ProblemDetails problem = factory.CreateAuthorizationProblem(
            ChatBotMessageCodes.CommandAccepted, CorrelationId, TaskId);

        problem.Status.ShouldBe(403);
        problem.Code.ShouldBe(ChatBotMessageCodes.GenericDenial);
        problem.Message.ShouldBe(ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.GenericDenial).Reason);
        problem.Retryable.ShouldBeFalse();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.Dismiss);
        Serialized(problem).ShouldNotContain(ChatBotMessageCodes.CommandAccepted);
    }

    [Fact]
    public static void EvidenceExpiredAuthorizationReasonShouldUseSpecificCatalogEntry()
    {
        IChatBotProblemDetailsFactory factory = DefaultProblemDetailsFactory();

        ProblemDetails problem = factory.CreateAuthorizationProblem(
            ChatBotRefusalReasonCodes.EvidenceExpired, CorrelationId, TaskId);

        problem.Status.ShouldBe(403);
        problem.Code.ShouldBe(ChatBotMessageCodes.AssociationEvidenceExpired);
        problem.Message.ShouldBe(ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.AssociationEvidenceExpired).Reason);
        problem.Retryable.ShouldBeFalse();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.Dismiss);
        Serialized(problem).ShouldNotContain(ChatBotRefusalReasonCodes.EvidenceExpired);
    }

    [Fact]
    public static void RedactionStageShouldReplaceUntrustedProblemProseAndActions()
    {
        const string sentinel = "restricted-project-secret C:\\private\\raw.txt InvalidOperationException";
        ProblemDetails safe = new CoarseUserFacingRedactionStage().Apply(new ProblemDetails
        {
            Type = sentinel,
            Title = sentinel,
            Status = 200,
            Category = ProblemDetailsCategory.Internal_error,
            Code = sentinel,
            Message = sentinel,
            Detail = sentinel,
            Instance = sentinel,
            Retryable = true,
            ClientAction = ProblemDetailsClientAction.RetryLater,
        });

        safe.Code.ShouldBe(ChatBotMessageCodes.GenericDenial);
        safe.Title.ShouldBe(ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.GenericDenial).Headline);
        safe.Status.ShouldBe(403);
        safe.Retryable.ShouldBeFalse();
        safe.ClientAction.ShouldBe(ProblemDetailsClientAction.Dismiss);
        Serialized(safe).ShouldNotContain(sentinel);
    }

    [Fact]
    public static void RedactionStageShouldRespectExplicitNonretryableRestriction()
    {
        ProblemDetails safe = new CoarseUserFacingRedactionStage().Apply(new ProblemDetails
        {
            Code = ChatBotMessageCodes.AuditUnavailable,
            Status = 503,
            Retryable = false,
            ClientAction = ProblemDetailsClientAction.RetryLater,
        });

        safe.Code.ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        safe.Retryable.ShouldBeFalse();
        safe.ClientAction.ShouldBe(ProblemDetailsClientAction.None);
    }

    [Fact]
    public static void RedactionStageShouldStripNonCatalogDetailAndInstance()
    {
        CoarseUserFacingRedactionStage stage = new();
        ProblemDetails problem = new()
        {
            Type = "https://hexalith.dev/errors/chatbot/audit-unavailable",
            Title = ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.AuditUnavailable).Headline,
            Status = 503,
            Detail = "raw exception tenant-alpha project-alpha file-secret.txt secret /home/raw C:\\temp\\raw.txt",
            Instance = "/home/administrator/projects/hexalith/chatbot/local-instance",
            Category = ProblemDetailsCategory.Internal_error,
            Code = ChatBotMessageCodes.AuditUnavailable,
            Message = ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.AuditUnavailable).Reason,
            CorrelationId = CorrelationId,
            TaskId = TaskId,
            Retryable = true,
            ClientAction = ProblemDetailsClientAction.RetryLater,
            Details = new ProblemDetailsDetails { Visibility = ProblemDetailsDetailsVisibility.Metadata_only },
        };

        ProblemDetails redacted = stage.Apply(problem);

        redacted.ShouldNotBeSameAs(problem);
        problem.Detail.ShouldNotBeNull();
        problem.Instance.ShouldNotBeNull();
        redacted.Detail.ShouldBeNull();
        redacted.Instance.ShouldBeNull();
        redacted.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        Serialized(redacted).ShouldNotContain("raw exception", Case.Insensitive);
        Serialized(redacted).ShouldNotContain("/home/administrator", Case.Insensitive);
        Serialized(redacted).ShouldNotContain("C:\\temp", Case.Insensitive);
    }

    [Theory]
    [InlineData(
        ParticipantAuthorizationStage.UnresolvedValue,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageCodes.AuthorizationDenied,
        ProblemDetailsClientAction.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.EmailOnlyValue,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageCodes.AuthorizationDenied,
        ProblemDetailsClientAction.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.UnauthorizedValue,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageCodes.AuthorizationDenied,
        ProblemDetailsClientAction.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.DirectoryDegradedValue,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageCodes.AuthorizationDenied,
        ProblemDetailsClientAction.RequestAccess)]
    public async Task ParticipantAuthorizationShouldBlockBeforeDurableMutationAndReturnCatalogBackedProblem(
        string authority,
        string expectedReasonCode,
        string expectedMessageCode,
        ProblemDetailsClientAction expectedClientAction)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim(ParticipantAuthorizationStage.ParticipantAuthorityClaim, authority),
                    new Claim("party", "party-alpha"),
                    new Claim("email", "sender@example.test")),
                new RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ")),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(expectedMessageCode);
        result.Problem.ClientAction.ShouldBe(expectedClientAction);
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Single().ReasonCode.ShouldBe(expectedReasonCode);
        Serialized(result.Problem).ShouldNotContain(BoundTenant, Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("party-alpha", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("sender@example.test", Case.Insensitive);
    }

    [Fact]
    public async Task ExpiredServiceClientGrantShouldFailClosedThroughGatewayBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                serviceClientGrantValidator: new ServiceClientGrantValidator(
                    new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticServiceClientGrantResolver(),
                    new FixedClock(),
                    new ChatBotSpineCommandAllowlist())),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                ServiceClientPrincipal(
                    new Claim(ClaimsServiceClientGrantResolver.GrantExpiryClaim, "2026-05-30T18:00:00Z"),
                    new Claim("client_secret", "raw-secret-token"),
                    new Claim("raw_claims", "tenant-alpha project-alpha file-secret.txt")),
                new RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ"),
                origin: ChatBotSurfaceOrigin.Cli),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Status.ShouldBe(403);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        result.Problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures[0];
        fact.TenantId.ShouldBe(BoundTenant);
        fact.ActorId.ShouldBe("service-account-cli-automation-client");
        fact.CommandType.ShouldBe(nameof(RecordGovernedNote));
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantExpired);
        fact.SurfaceOrigin.ShouldBe("cli");

        string serialized = Serialized(result.Problem);
        serialized.ShouldNotContain(BoundTenant, Case.Insensitive);
        serialized.ShouldNotContain("project-alpha", Case.Insensitive);
        serialized.ShouldNotContain("file-secret.txt", Case.Insensitive);
        serialized.ShouldNotContain("raw-secret-token", Case.Insensitive);
        serialized.ShouldNotContain("01ARZ3NDEKTSV4RRFFQ69G5FAZ", Case.Insensitive);
    }

    [Theory]
    [InlineData("project-002")]
    [InlineData("project-001")]
    public async Task AssociationCorrectionAuthorizationShouldRequireSourceAndTargetProjectOwnership(string ownedProjectId)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(clock: new FixedClock()),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim("eventstore:surface", "ui"),
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, ownedProjectId)),
                AssociationCorrectionCommand(),
                origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AssociationCorrectionTargetUnauthorizedSuppressed);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Single().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AssociationCorrectionTargetUnauthorized);
        Serialized(result.Problem).ShouldNotContain("project-001", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("project-002", Case.Insensitive);
    }

    [Fact]
    public async Task AssociationCorrectionProjectionDependencyUnavailableShouldFailClosedBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                correctionDependencyReadiness: new FixedCorrectionDependencyReadiness(
                    new AssociationCorrectionDependencyReadinessStatus(
                        IsWorkflowRuntimeReady: true,
                        IsProjectionInvalidationReady: false,
                        IsAuditWriterReady: true,
                        IsIdempotencyStoreReady: true))),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim("eventstore:surface", "ui"),
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002")),
                AssociationCorrectionCommand(),
                origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AssociationCorrectionProjectionUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Single().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AssociationCorrectionProjectionUnavailable);
        Serialized(result.Problem).ShouldNotContain("project-001", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("project-002", Case.Insensitive);
    }

    [Fact]
    public async Task AssociationCorrectionWorkflowRuntimeUnavailableShouldFailClosedBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                correctionDependencyReadiness: new FixedCorrectionDependencyReadiness(
                    new AssociationCorrectionDependencyReadinessStatus(
                        IsWorkflowRuntimeReady: false,
                        IsProjectionInvalidationReady: true,
                        IsAuditWriterReady: true,
                        IsIdempotencyStoreReady: true))),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim("eventstore:surface", "ui"),
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002")),
                AssociationCorrectionCommand(),
                origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AssociationCorrectionWorkflowUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.Single().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AssociationCorrectionWorkflowUnavailable);
        Serialized(result.Problem).ShouldNotContain("project-001", Case.Insensitive);
        Serialized(result.Problem).ShouldNotContain("project-002", Case.Insensitive);
    }

    [Fact]
    public async Task AssociationCorrectionAuditWriterUnavailableShouldFailClosedBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                correctionDependencyReadiness: new FixedCorrectionDependencyReadiness(
                    new AssociationCorrectionDependencyReadinessStatus(
                        IsWorkflowRuntimeReady: true,
                        IsProjectionInvalidationReady: true,
                        IsAuditWriterReady: false,
                        IsIdempotencyStoreReady: true))),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim("eventstore:surface", "ui"),
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002")),
                AssociationCorrectionCommand(),
                origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.AssociationCorrectionAuditUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task AssociationCorrectionIdempotencyStoreUnavailableShouldFailClosedBeforeDurableMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new FixedClock());
        CommandGateway gateway = Gateway(
            dispatcher,
            authorizationStage: new ParticipantAuthorizationStage(
                clock: new FixedClock(),
                correctionDependencyReadiness: new FixedCorrectionDependencyReadiness(
                    new AssociationCorrectionDependencyReadinessStatus(
                        IsWorkflowRuntimeReady: true,
                        IsProjectionInvalidationReady: true,
                        IsAuditWriterReady: true,
                        IsIdempotencyStoreReady: false))),
            auditWriter: auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(
                Principal(
                    BoundTenant,
                    new Claim("eventstore:surface", "ui"),
                    new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                    new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-002")),
                AssociationCorrectionCommand(),
                origin: ChatBotSurfaceOrigin.Ui),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotencyStore.RecordCount.ShouldBe(0);
    }

    private sealed class MutableClock(DateTimeOffset now, Func<DateTimeOffset, DateTimeOffset>? read = null) : ISystemClock
    {
        private readonly Lock _sync = new();
        private DateTimeOffset _utcNow = now;

        public DateTimeOffset UtcNow
        {
            get
            {
                DateTimeOffset snapshot;
                lock (_sync)
                {
                    snapshot = _utcNow;
                }

                return read?.Invoke(snapshot) ?? snapshot;
            }

            set
            {
                lock (_sync)
                {
                    _utcNow = value;
                }
            }
        }
    }

    private static void AssertPreparedOutcome(PriorCommandOutcome actual, CommandSubmissionResponse expected)
    {
        actual.CommandId.ShouldBe(expected.CommandId);
        actual.OperationId.ShouldBe(expected.OperationId);
        actual.TaskId.ShouldBe(expected.TaskId);
        actual.CorrelationId.ShouldBe(expected.CorrelationId);
        actual.LifecycleState.ShouldBe(expected.LifecycleState);
        actual.AcceptedAt.ShouldBe(expected.AcceptedAt);
        actual.AcceptedAt.Offset.ShouldBe(TimeSpan.Zero);
        actual.ReasonCode.ShouldBe(expected.ReasonCode);
        actual.RetryEligible.ShouldBe(expected.RetryEligible);
    }

    private static CommandSubmissionResponse HistoricalTaskBasedOutcome(CommandSubmissionResponse outcome)
    {
        CommandSubmissionResponse historical = JsonSerializer.Deserialize<CommandSubmissionResponse>(JsonSerializer.Serialize(outcome))!;
        historical.OperationId = historical.TaskId.ShouldNotBeNull();
        historical.OperationId.ShouldNotBe(historical.CommandId);
        return historical;
    }

    private static AuditEnvelope HistoricalTaskBasedEnvelope(AuditEnvelope envelope, string operationId)
        => envelope with
        {
            SourceEvidenceRefs = [.. envelope.SourceEvidenceRefs.Select(reference =>
                reference.StartsWith("operation:", StringComparison.Ordinal) ? $"operation:{operationId}" : reference)],
        };

    internal sealed class FakeCoarseIdempotencyStateClient : ICoarseIdempotencyStateClient
    {
        private readonly Lock _sync = new();
        private readonly Dictionary<string, (object Record, int Version)> _records = new(StringComparer.Ordinal);
        private int _blockNextReceiptOutcomeWrite;

        public string? BlockNextWriteKind { get; set; }
        public ManualResetEventSlim? OwnershipWriteEntered { get; set; }
        public ManualResetEventSlim? OwnershipWriteRelease { get; set; }
        public int PhysicalDeletes { get; private set; }

        private void GateOwnershipWrite(string kind)
        {
            if (BlockNextWriteKind != kind || OwnershipWriteEntered is null || OwnershipWriteRelease is null) { return; }
            BlockNextWriteKind = null;
            OwnershipWriteEntered.Set();
            if (!OwnershipWriteRelease.Wait(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException("The ownership write gate was not released.");
            }
        }

        public int RejectIdentityOutcomeSaves { get; set; }

        public int RejectDomainSaves { get; set; }

        public int RejectDeletes { get; set; }

        public int RejectIdentityClaims { get; set; }

        public int RejectAbortFenceSaves { get; set; }

        public int RejectTargetBindings { get; set; }

        public bool ThrowAfterTargetBindingSave { get; set; }

        public int RejectSdkConfirmations { get; set; }

        public bool ThrowAfterSdkConfirmationSave { get; set; }

        public int RejectReceiptCreates { get; set; }

        public int RejectReceiptOutcomeSaves { get; set; }

        public int RejectPrimaryOutcomeSaves { get; set; }

        public int ThrowOutcomeWrites { get; set; }

        public int ThrowReads { get; set; }

        public bool ThrowAfterPendingDomainSave { get; set; }

        public bool ThrowAfterReceiptReservationSave { get; set; }

        public bool ThrowAfterIdentityClaimSave { get; set; }

        public CoarseIdempotencyRecord? ReplacePendingDomainOnNextDelete { get; set; }

        public Barrier? IdentityClaimBarrier { get; set; }

        public ManualResetEventSlim? ReceiptOutcomeWriteEntered { get; set; }

        public ManualResetEventSlim? ReceiptOutcomeWriteRelease { get; set; }

        public void BlockNextReceiptOutcomeWrite() => Interlocked.Exchange(ref _blockNextReceiptOutcomeWrite, 1);

        public IReadOnlyList<CoarseIdempotencyRecord> DomainRecords
        {
            get { lock (_sync) { return _records.Where(static entry => !entry.Key.StartsWith("domain-receipt:", StringComparison.Ordinal))
                .Select(static entry => entry.Value.Record).OfType<CoarseIdempotencyRecord>().Where(static record => !record.Released).ToArray(); } }
        }

        public IReadOnlyList<CoarseIdempotencyRecord> ReceiptRecords
        {
            get { lock (_sync) { return _records.Where(static entry => entry.Key.StartsWith("domain-receipt:", StringComparison.Ordinal))
                .Select(static entry => entry.Value.Record).OfType<CoarseIdempotencyRecord>().Where(static record => !record.Released).ToArray(); } }
        }

        public IReadOnlyList<CoarseCommandIdentityRecord> IdentityRecords
        {
            get { lock (_sync) { return _records.Values.Select(static entry => entry.Record)
                .OfType<CoarseCommandIdentityRecord>().Where(static record => !record.Released).ToArray(); } }
        }

        /// <summary>Captures the stored keys, versions and record contents for rejection checks.</summary>
        public string SnapshotStoredRecords()
        {
            lock (_sync)
            {
                return JsonSerializer.Serialize(_records.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Select(entry => new { entry.Key, entry.Value.Version, entry.Value.Record }));
            }
        }

        public void RemoveDomain(string key) { lock (_sync) { _records.Remove(key); } }

        public void ReplaceStoredReservation(string reservationId)
        {
            lock (_sync)
            {
                foreach (string key in _records.Keys.ToArray())
                {
                    (object Record, int Version) current = _records[key];
                    if (current.Record is CoarseIdempotencyRecord domain)
                    {
                        _records[key] = (domain with { ReservationId = reservationId, DispatchState = CoarseDispatchState.Reserved, PreparedOutcome = null }, current.Version + 1);
                    }
                    else if (current.Record is CoarseCommandIdentityRecord identity && identity.DomainReservation is { } reservation)
                    {
                        _records[key] = (identity with { DomainReservation = reservation with { ReservationId = reservationId, DispatchState = CoarseDispatchState.Reserved, PreparedOutcome = null } }, current.Version + 1);
                    }
                }
            }
        }

        /// <summary>Changes prepared receipts in place while preserving reservation ownership and dispatch state.</summary>
        public void UpdateStoredPreparation(Func<CommandSubmissionResponse, CommandSubmissionResponse?> update)
        {
            lock (_sync)
            {
                foreach (string key in _records.Keys.ToArray())
                {
                    (object record, int version) = _records[key];
                    if (record is CoarseIdempotencyRecord domain && domain.PreparedOutcome is { } prepared)
                    {
                        _records[key] = (domain with { PreparedOutcome = update(prepared) }, version + 1);
                    }
                    else if (record is CoarseCommandIdentityRecord identity && identity.DomainReservation is { PreparedOutcome: { } outcome } reservation)
                    {
                        _records[key] = (identity with
                        {
                            DomainReservation = reservation with { PreparedOutcome = update(outcome) },
                        }, version + 1);
                    }
                }
            }
        }

        public void SeedDomain(CoarseIdempotencyRecord record)
        { lock (_sync) { _records.Add(record.CoarseKeyHash, (record, 1)); } }

        public Task<(CoarseIdempotencyRecord? Record, string Etag)> ReadDomainAsync(string key, CancellationToken cancellationToken)
        { lock (_sync) { if (ThrowReads > 0) { ThrowReads--; throw new IOException("Injected state read failure."); }
            return Task.FromResult(_records.TryGetValue(key, out (object Record, int Version) current)
                ? (current.Record as CoarseIdempotencyRecord, current.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : ((CoarseIdempotencyRecord?)null, string.Empty)); } }

        public Task<(CoarseCommandIdentityRecord? Record, string Etag)> ReadIdentityAsync(string key, CancellationToken cancellationToken)
        { lock (_sync) { if (ThrowReads > 0) { ThrowReads--; throw new IOException("Injected state read failure."); }
            return Task.FromResult(_records.TryGetValue(key, out (object Record, int Version) current)
                ? (current.Record as CoarseCommandIdentityRecord, current.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : ((CoarseCommandIdentityRecord?)null, string.Empty)); } }

        public Task<bool> TrySaveDomainAsync(string key, CoarseIdempotencyRecord record, string etag, CancellationToken cancellationToken)
        {
            if (record.Released) { GateOwnershipWrite("domain-release"); }
            if (record.PriorOutcome is not null && key.StartsWith("domain-receipt:", StringComparison.Ordinal) &&
                Interlocked.Exchange(ref _blockNextReceiptOutcomeWrite, 0) == 1 &&
                ReceiptOutcomeWriteEntered is { } entered && ReceiptOutcomeWriteRelease is { } release)
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10), cancellationToken))
                {
                    throw new TimeoutException("The receipt repair gate was not released.");
                }
            }

            lock (_sync)
            {
                if (record.Released && RejectRelease(key))
                {
                    return Task.FromResult(false);
                }
                if (!record.Released && record.PriorOutcome is null && key.StartsWith("domain-receipt:", StringComparison.Ordinal) && RejectReceiptCreates > 0)
                {
                    RejectReceiptCreates--;
                    return Task.FromResult(false);
                }

                if (record.PriorOutcome is not null && ThrowOutcomeWrites > 0)
                {
                    ThrowOutcomeWrites--;
                    throw new IOException("Injected state write failure.");
                }

                if (record.PriorOutcome is not null && key.StartsWith("domain-receipt:", StringComparison.Ordinal) && RejectReceiptOutcomeSaves > 0)
                {
                    RejectReceiptOutcomeSaves--;
                    return Task.FromResult(false);
                }

                if (record.PriorOutcome is not null && !key.StartsWith("domain-receipt:", StringComparison.Ordinal) && RejectPrimaryOutcomeSaves > 0)
                {
                    RejectPrimaryOutcomeSaves--;
                    return Task.FromResult(false);
                }

                if (RejectDomainSaves > 0)
                {
                    RejectDomainSaves--;
                    return Task.FromResult(false);
                }

                bool saved = TrySave(key, record, etag);
                if (saved && record.PriorOutcome is null &&
                    ((key.StartsWith("domain-receipt:", StringComparison.Ordinal) && ThrowAfterReceiptReservationSave) ||
                     (!key.StartsWith("domain-receipt:", StringComparison.Ordinal) && ThrowAfterPendingDomainSave)))
                {
                    ThrowAfterReceiptReservationSave = false;
                    ThrowAfterPendingDomainSave = false;
                    throw new IOException("Injected acknowledgement loss after a domain reservation commit.");
                }

                return Task.FromResult(saved);
            }
        }

        public Task<bool> TrySaveIdentityAsync(string key, CoarseCommandIdentityRecord record, string etag, CancellationToken cancellationToken)
        {
            if (record.Released) { GateOwnershipWrite("identity-release"); }
            else if (record.PriorOutcome is null && record.DomainReservation?.SdkSubmissionAccepted is true) { GateOwnershipWrite("sdk-confirmation"); }
            else if (record.PriorOutcome is null && record.DomainReservation?.PreparedAggregateId is not null) { GateOwnershipWrite("target"); }
            else if (record.DomainReservation?.DispatchState == CoarseDispatchState.Dispatching) { GateOwnershipWrite("prepare"); }
            if (record.PriorOutcome is null && string.IsNullOrEmpty(etag))
            {
                IdentityClaimBarrier?.SignalAndWait(TimeSpan.FromSeconds(10));
            }

            lock (_sync)
            {
                if (record.Released && RejectRelease(key))
                {
                    return Task.FromResult(false);
                }
                if (!record.Released && record.DomainReservation?.DispatchState == CoarseDispatchState.Aborted && RejectAbortFenceSaves > 0)
                {
                    RejectAbortFenceSaves--;
                    return Task.FromResult(false);
                }

                if (!record.Released && record.PriorOutcome is null && record.DomainReservation is { DispatchState: CoarseDispatchState.Dispatching, SdkSubmissionAccepted: true } && RejectSdkConfirmations > 0)
                {
                    RejectSdkConfirmations--;
                    return Task.FromResult(false);
                }

                if (!record.Released && record.PriorOutcome is null && record.DomainReservation is { DispatchState: CoarseDispatchState.Dispatching, SdkSubmissionAccepted: false, PreparedAggregateId: not null } && RejectTargetBindings > 0)
                {
                    RejectTargetBindings--;
                    return Task.FromResult(false);
                }

                if (record.PriorOutcome is not null && ThrowOutcomeWrites > 0)
                {
                    ThrowOutcomeWrites--;
                    throw new IOException("Injected state write failure.");
                }
                if (record.PriorOutcome is null && RejectIdentityClaims > 0)
                {
                    RejectIdentityClaims--;
                    return Task.FromResult(false);
                }

                if (record.PriorOutcome is not null && RejectIdentityOutcomeSaves > 0)
                {
                    RejectIdentityOutcomeSaves--;
                    return Task.FromResult(false);
                }

                bool saved = TrySave(key, record, etag);
                if (saved && !record.Released && record.PriorOutcome is null &&
                    record.DomainReservation is { SdkSubmissionAccepted: true } && ThrowAfterSdkConfirmationSave)
                {
                    ThrowAfterSdkConfirmationSave = false;
                    throw new IOException("Injected acknowledgement loss after the SDK confirmation commit.");
                }
                if (saved && !record.Released && record.PriorOutcome is null &&
                    record.DomainReservation is { DispatchState: CoarseDispatchState.Dispatching, SdkSubmissionAccepted: false, PreparedAggregateId: not null } && ThrowAfterTargetBindingSave)
                {
                    ThrowAfterTargetBindingSave = false;
                    throw new IOException("Injected acknowledgement loss after the target binding commit.");
                }
                if (saved && record.PriorOutcome is null && ThrowAfterIdentityClaimSave)
                {
                    ThrowAfterIdentityClaimSave = false;
                    throw new IOException("Injected acknowledgement loss after an identity claim commit.");
                }

                return Task.FromResult(saved);
            }
        }

        public Task<bool> TryDeleteAsync(string key, string etag, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                PhysicalDeletes++;
                if (ReplacePendingDomainOnNextDelete is { } replacement &&
                    _records.TryGetValue(key, out (object Record, int Version) pending) &&
                    pending.Record is CoarseIdempotencyRecord { PriorOutcome: null })
                {
                    ReplacePendingDomainOnNextDelete = null;
                    _records[key] = (replacement, pending.Version + 1);
                    return Task.FromResult(false);
                }

                if (RejectDeletes > 0)
                {
                    RejectDeletes--;
                    return Task.FromResult(false);
                }

                if (_records.TryGetValue(key, out (object Record, int Version) current) &&
                    etag == current.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    _records.Remove(key);
                    return Task.FromResult(true);
                }

                return Task.FromResult(false);
            }
        }

        private bool RejectRelease(string key)
        {
            if (ReplacePendingDomainOnNextDelete is { } replacement &&
                _records.TryGetValue(key, out (object Record, int Version) pending) &&
                pending.Record is CoarseIdempotencyRecord { PriorOutcome: null })
            {
                ReplacePendingDomainOnNextDelete = null;
                _records[key] = (replacement, pending.Version + 1);
                return true;
            }
            if (RejectDeletes > 0)
            {
                RejectDeletes--;
                return true;
            }
            return false;
        }

        private bool TrySave(string key, object record, string etag)
        {
            if (_records.TryGetValue(key, out (object Record, int Version) current))
            {
                if (etag != current.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    return false;
                }

                _records[key] = (record, current.Version + 1);
                return true;
            }

            if (!string.IsNullOrEmpty(etag))
            {
                return false;
            }

            _records[key] = (record, 1);
            return true;
        }
    }

    private static string CatalogClientAction(ProblemDetailsClientAction action)
        => action switch
        {
            ProblemDetailsClientAction.Authenticate => ChatBotMessageNextActions.Authenticate,
            ProblemDetailsClientAction.RetryLater => ChatBotMessageNextActions.RetryLater,
            ProblemDetailsClientAction.RequestAccess => ChatBotMessageNextActions.RequestAccess,
            ProblemDetailsClientAction.Escalate => ChatBotMessageNextActions.Escalate,
            ProblemDetailsClientAction.Dismiss => ChatBotMessageNextActions.Dismiss,
            ProblemDetailsClientAction.CorrectRequest => ChatBotMessageNextActions.CorrectRequest,
            _ => ChatBotMessageNextActions.None,
        };

    private static CommandGateway Gateway(
        ICommandDispatcher dispatcher,
        IAuthorizationStage? authorizationStage = null,
        IAuditWriter? auditWriter = null,
        IAuditReplayIntentQueue? replayQueue = null,
        IOperatorAlertSink? alertSink = null,
        ISystemClock? clock = null,
        IIdempotencyStore? idempotencyStore = null,
        ILifecycleTransitionGuard? lifecycleTransitionGuard = null,
        IChatBotProblemDetailsFactory? problemDetailsFactory = null,
        IOperationStatusStore? operationStatusStore = null,
        ISpineCommandAllowlist? commandAllowlist = null,
        IRiskClassifier? riskClassifier = null,
        IApprovalGate? approvalGate = null,
        IChatBotMetrics? metrics = null,
        IAuthorizationFailureCounter? authorizationFailureCounter = null,
        Hexalith.ChatBot.Server.Authorization.ChatBotRequestAuthorizer? requestAuthorizer = null,
        Hexalith.ChatBot.Server.Gateway.Admission.IChatBotAdmissionEvidenceValidator? admissionEvidence = null,
        ChatBotAttemptRecorder? attempts = null)
        => new(
            new ClaimsAuthenticationStage(),
            new ClaimsTenantBindingStage(),
            authorizationStage ?? new PassThroughAuthorizationStage(),
            riskClassifier ?? new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(),
            approvalGate ?? new PassThroughApprovalGate(),
            idempotencyStore ?? new InMemoryCoarseIdempotencyStore(clock ?? new FixedClock()),
            auditWriter ?? new RecordingAuditWriter(),
            replayQueue ?? new RecordingReplayIntentQueue(),
            alertSink ?? new RecordingOperatorAlertSink(),
            operationStatusStore ?? new InMemoryOperationStatusStore(),
            clock ?? new FixedClock(),
            lifecycleTransitionGuard ?? new CommandSubmissionLifecycleTransitionGuard(),
            dispatcher,
            problemDetailsFactory ?? DefaultProblemDetailsFactory(),
            commandAllowlist ?? new PermissiveSpineCommandAllowlist(),
            metrics,
            authorizationFailureCounter,
            requestAuthorizer: requestAuthorizer ?? Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock ?? new FixedClock()),
            admissionEvidence: admissionEvidence ?? new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyAdmissionEvidenceValidator(),
            attempts: attempts ?? new(clock ?? new FixedClock(), new Hexalith.ChatBot.Server.Tests.Audit.RecordingAttemptSink()));

    private static IChatBotProblemDetailsFactory DefaultProblemDetailsFactory()
        => new ChatBotProblemDetailsFactory(new CoarseUserFacingRedactionStage(), new InMemoryUserFacingMessageTelemetry());

    private static ChatBotCommandSubmission Submission(
        ClaimsPrincipal principal,
        object command,
        string? commandType = null,
        ChatBotSurfaceOrigin? origin = null,
        string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY")
        => new(
            principal,
            new CommandSubmissionRequest
            {
                CommandId = commandId,
                CommandType = commandType ?? (command is TenantScopedCommand or TenantScopedIdentifierCommand ? nameof(RecordGovernedNote) : command.GetType().Name),
                Command = command,
                RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            CorrelationId,
            TaskId,
            origin ?? (command is Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject ? ChatBotSurfaceOrigin.Ui : ChatBotSurfaceOrigin.Api));

    private static Hexalith.ChatBot.Contracts.Commands.CaptureMailboxMessageIntake MailboxCommand(
        string intakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
        string mailboxId = "controlled-mailbox-001",
        string providerMessageId = "graph-message-001",
        ContractMailboxAuthenticityMetadata? authenticity = null,
        Hexalith.ChatBot.Contracts.Commands.MailboxIntakeConsentBasisSnapshot? consentBasis = null,
        Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract? dataClassContract = null)
        => new(
            intakeId,
            new Hexalith.ChatBot.Contracts.Commands.MailboxMessageSourceIdentity(
                providerMessageId,
                "<message-001@example.test>",
                "graph-conversation-001",
                "graph-thread-001",
                mailboxId,
                new Hexalith.ChatBot.Contracts.Commands.MailboxParticipantIdentity("sender@example.test", "Sender"),
                new DateTimeOffset(2026, 5, 30, 10, 15, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 5, 30, 10, 10, 0, TimeSpan.Zero),
                null,
                "UTC",
                "graph-message-v1",
                1),
            [new Hexalith.ChatBot.Contracts.Commands.MailboxRecipientIdentity("project@example.test", "Project", "to")],
            [new Hexalith.ChatBot.Contracts.Commands.MailboxAttachmentReference("attachment-001", "evidence.pdf", "application/pdf", 1024)],
            authenticity,
            consentBasis ?? DefaultMailboxConsentBasis(),
            dataClassContract ?? DefaultMailboxDataClassContract(hasAuthenticity: authenticity is not null));

    private static Hexalith.ChatBot.Contracts.Commands.MailboxIntakeConsentBasisSnapshot DefaultMailboxConsentBasis()
        => new(
            [
                Hexalith.ChatBot.Contracts.Commands.ConsentSubjectKinds.ExternalParticipant,
                Hexalith.ChatBot.Contracts.Commands.ConsentSubjectKinds.RetainedContent,
                Hexalith.ChatBot.Contracts.Commands.ConsentSubjectKinds.Attachment,
            ],
            Hexalith.ChatBot.Contracts.Commands.ConsentLawfulBases.LegitimateInterests,
            "mailbox-intake-preservation",
            "consent-policy-v1",
            Hexalith.ChatBot.Contracts.Commands.ComplianceRetentionClassIds.SourceEmailMetadata,
            "sha256:consentbasisref001",
            Hexalith.ChatBot.Contracts.Commands.ConsentRecordStatuses.Active,
            "consent-record-001");

    private static Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract DefaultMailboxDataClassContract(bool hasAuthenticity = false)
        => new(
            Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract.CurrentContractVersion,
            Hexalith.ChatBot.Contracts.Commands.DataClassInventoryCatalog.Published.Version,
            Hexalith.ChatBot.Contracts.Commands.MailboxSourceDataClassContract.ApprovedCurrentStatus,
            "a6-approval-ref-001",
            Hexalith.ChatBot.Contracts.Commands.ComplianceRetentionClassIds.SourceEmailMetadata,
            Hexalith.ChatBot.Contracts.Commands.ComplianceRetentionClassIds.Attachments,
            hasAuthenticity ? Hexalith.ChatBot.Contracts.Commands.ComplianceRetentionClassIds.EvidenceSnapshots : null,
            Hexalith.ChatBot.Contracts.Commands.ComplianceRetentionClassIds.SourceEmailMetadata,
            365,
            LegalHoldActive: false,
            LegalHoldRef: null,
            Hexalith.ChatBot.Contracts.Commands.DataClassRedactionSensitivities.Restricted,
            Hexalith.ChatBot.Contracts.Commands.DataClassDeletionBehaviors.KeyShred,
            Hexalith.ChatBot.Contracts.Commands.DataClassExportEligibilities.RedactedExport,
            "surviving-metadata:audit-tombstone-v1",
            "tenant-partition:server-bound-v1");

    private static ContractMailboxAuthenticityMetadata MailboxAuthenticity()
        => new(
            new ContractMailboxAuthenticationResultSnapshot(
                ContractMailboxAuthenticationVerdictKind.Pass,
                ContractMailboxAuthenticationVerdictKind.Fail,
                ContractMailboxAuthenticationVerdictKind.NotSupplied,
                ContractMailboxAuthenticationVerdictKind.BestGuessPass,
                null,
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)]),
            new ContractMailboxHeaderInspectionSnapshot(
                [new ContractMailboxSelectedHeaderSnapshot("Received", 0, ContractMailboxHeaderValueState.Supplied)],
                [new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied)],
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.NotSupplied,
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.NotSupplied,
                [ContractMailboxHeaderDiscrepancyKind.FromSenderMismatch]));

    private static ContractMailboxAuthenticityMetadata MailboxAuthenticityFailureVariant()
        => new(
            new ContractMailboxAuthenticationResultSnapshot(
                ContractMailboxAuthenticationVerdictKind.Fail,
                ContractMailboxAuthenticationVerdictKind.TempError,
                ContractMailboxAuthenticationVerdictKind.PermError,
                ContractMailboxAuthenticationVerdictKind.Unknown,
                "109",
                [
                    new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied),
                    new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 1, ContractMailboxHeaderValueState.Malformed),
                ]),
            new ContractMailboxHeaderInspectionSnapshot(
                [new ContractMailboxSelectedHeaderSnapshot("Received", 0, ContractMailboxHeaderValueState.Supplied)],
                [
                    new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 0, ContractMailboxHeaderValueState.Supplied),
                    new ContractMailboxSelectedHeaderSnapshot("Authentication-Results", 1, ContractMailboxHeaderValueState.Malformed),
                ],
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.Supplied,
                ContractMailboxHeaderValueState.NotSupplied,
                ContractMailboxHeaderValueState.NotSupplied,
                [
                    ContractMailboxHeaderDiscrepancyKind.MultipleAuthenticationResults,
                    ContractMailboxHeaderDiscrepancyKind.FromReplyToMismatch,
                ]));

    private static Hexalith.ChatBot.Contracts.Commands.ScoreMailboxMessageAssociation AssociationScoringCommand(string kernelVersion)
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAB",
            "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            "controlled-mailbox-001",
            "graph-conversation-001",
            "graph-thread-001",
            [new Hexalith.ChatBot.Contracts.Commands.AssociationDeterministicSignal(Hexalith.ChatBot.Contracts.Enums.AssociationSignalClass.ExplicitProjectIdentifier, "project-001", "mailbox:project-id", "hash-project", 0.9, true)],
            null,
            null,
            null,
            null,
            kernelVersion);

    private static Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject AssociationDecisionCommand(
        string commandNote = "Reviewed safe metadata.",
        string projectId = "project-001")
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            projectId,
            Hexalith.ChatBot.Contracts.Enums.AssociationDecisionKind.Associate,
            commandNote,
            "hash-project",
            1,
            "chatbot.association-decision-command.v1")
        {
            ExpectedRevision = 1,
            DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", 1),
        };

    private static Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation AssociationCorrectionCommand(
        string? rationale = "Wrong project selected from safe metadata.",
        string targetProjectId = "project-002",
        long sourceVersion = 2)
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            "project-001",
            targetProjectId,
            Hexalith.ChatBot.Contracts.Enums.AssociationCorrectionKind.ProjectReassignment,
            rationale,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "hash-project-002",
            sourceVersion,
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", sourceVersion),
            ExpectedRevision = sourceVersion,
        };

    private static Hexalith.ChatBot.Contracts.Commands.RequestFailedWorkflowRetry RetryCommand(
        string reasonCode = "graph_throttled",
        string? note = "safe metadata retry")
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FC1",
            "01ARZ3NDEKTSV4RRFFQ69G5FC2",
            CoarseIdempotencyOperationClass.MessageIntake.Code,
            reasonCode,
            7,
            note);

    private static Hexalith.ChatBot.Contracts.Commands.ProposeAIAction AiProposalCommand(
        string intendedCommandName = "Project.AppendConversationMessage")
        => new(
            "project-001",
            "task-intent-001",
            "graph-message-001",
            "party-001",
            intendedCommandName,
            "project-conversation",
            8,
            ["message:offset:001"],
            ["project:project-001"],
            [],
            "tenant-alpha:policy:ai-action-risk",
            CorrelationId,
            "transition-001",
            SourceConversationItemId: "conversation-item-001");

    private static Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft OutboundDraftCommand()
        => new(
            "draft-001",
            "project-001",
            "requester-001",
            ActorId,
            "conv-001",
            "msg-001",
            "item-001",
            ["recipient:party-001"],
            ["conversation:conv-001", "source-message:msg-001", "file:file-001"],
            "policy-snap-001",
            CorrelationId,
            new Hexalith.ChatBot.Contracts.Commands.OutboundDraftContent("Status update", "Governed draft content.", "text/plain"));

    private static Hexalith.ChatBot.Contracts.Commands.ExecuteApprovedOutboundDraft OutboundSendCommand(string sendId)
        => new(
            sendId,
            "approval-001",
            "draft-001",
            "project-001",
            "requester-001",
            ActorId,
            "conv-001",
            "msg-001",
            "item-001",
            ["recipient:party-001"],
            ["conversation:conv-001", "source-message:msg-001", "file:file-001"],
            "policy-snap-001",
            nameof(Hexalith.ChatBot.Contracts.Commands.ExecuteApprovedOutboundDraft),
            "chatbot-spine.v1",
            Hexalith.ChatBot.Contracts.Enums.SenderAuthorityClass.AuthenticatedUserSend,
            Hexalith.ChatBot.Contracts.Enums.ApprovalEvidenceFreshness.Fresh,
            3,
            1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.ExecuteLowRiskAIAssistance LowRiskExecutionCommand(string executionId = "ai-execution-001")
        => new(
            "project-001",
            "ai-proposal-001",
            "task-intent-001",
            "graph-message-001",
            "party-001",
            Hexalith.ChatBot.Contracts.Queries.LowRiskAiAssistanceKind.SummarizeVisibleContext,
            "context-package-001",
            "v1",
            "metadata_only",
            "collaboration_input",
            "disabled",
            ["evidence-001"],
            ["evidence-001"],
            ["redacted"],
            8,
            "policy-snap-001",
            CorrelationId,
            executionId,
            "transition-001",
            SourceConversationItemId: "conversation-item-001");

    private static Hexalith.ChatBot.Contracts.Commands.DecideAiActionApproval ApprovalDecisionCommand(
        string decisionId = "approval-decision-001",
        Hexalith.ChatBot.Contracts.Enums.ApprovalDecisionKind decision = Hexalith.ChatBot.Contracts.Enums.ApprovalDecisionKind.Approve)
        => new(
            "project-001",
            "approval:ai-proposal-001",
            "ai-proposal-001",
            "graph-message-001",
            decision,
            9,
            CorrelationId,
            decisionId);

    private static Hexalith.ChatBot.Contracts.Commands.ExecuteApprovedAIAction ApprovedExecutionCommand(
        string commandName = "Project.AppendConversationMessage")
        => new(
            "project-001",
            "ai-proposal-001",
            "approval:ai-proposal-001",
            "task-intent-001",
            "graph-message-001",
            "party-001",
            commandName,
            "ai-action-command-allowlist.m0",
            10,
            9,
            CorrelationId,
            "ai-approved-execution-001",
            "approved-execution-transition-001",
            ["evidence-001"],
            ["project:project-001"],
            ["party-001"],
            SourceConversationItemId: "conversation-item-001",
            PolicySnapshotId: "policy-snap-001");

    private static ExecuteAdminQueueOperation AdminQueueOperationCommand()
        => new(
            "operation-001",
            AdminQueueOperation.Retry,
            AdminScope.Operate,
            "queue:failure",
            ["item:001", "item:002"],
            2,
            "dependency-degraded",
            "policy-snapshot-admin-v1",
            7,
            "metadata_only");

    private static ExecuteAdminQueueOperation OperationalQueueAssignmentCommand()
        => OperationalQueueCommand(AdminQueueOperation.Assign);

    private static ExecuteAdminQueueOperation OperationalQueueCommand(AdminQueueOperation operation)
        => new(
            $"operation-{AdminQueueOperations.ToWireValue(operation)}-001",
            operation,
            AdminScope.Operate,
            "queue:ambiguous",
            ["item:ambiguous-001"],
            1,
            operation switch
            {
                AdminQueueOperation.Claim => "operator-claim",
                AdminQueueOperation.Assign => "operator-assign",
                AdminQueueOperation.Prioritize => "operator-prioritize",
                _ => "dependency-degraded",
            },
            "policy-snapshot-admin-v1",
            12,
            "metadata_only",
            OperationalQueueFamily.AmbiguousAssociation,
            AssigneeRef: operation is AdminQueueOperation.Assign ? "admin:reviewer-a" : null,
            ReviewerRef: operation is AdminQueueOperation.Claim or AdminQueueOperation.Assign ? "admin:operator-a" : null,
            PreviousAssigneeRef: operation is AdminQueueOperation.Claim or AdminQueueOperation.Assign ? "admin:reviewer-b" : null,
            CommandTimestampUtc: new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero),
            OperationState: "waiting");

    private static Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange TenantPolicyChangeCommand()
        => new(
            "policy-change-001",
            "policy-snapshot-current",
            "policy-snapshot-proposed",
            8,
            [TenantPolicyKnobIds.AssociationTHigh],
            new Hexalith.ChatBot.Contracts.Commands.TenantPolicyChangeSet([new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: ProposedTenantPolicyThreshold)]),
            "security-owner-request",
            "admin-requester",
            TenantPolicySchemaVersions.M0,
            CorrelationId,
            "old-fingerprint-001",
            "new-fingerprint-001");

    private static ContractSubmitMailboxConfigurationChange MailboxConfigurationChangeCommand()
        => new(
            "mailbox-change-001",
            "mailbox-config-current",
            "mailbox-config-proposed",
            8,
            MailboxConfigurationChangeSet(),
            "mailbox-admin-update",
            "admin-requester",
            MailboxConfigurationSchemaVersions.V1,
            CorrelationId,
            "sha256:oldfingerprint001",
            "sha256:newfingerprint001");

    private static ApproveMailboxSourceDisable MailboxSourceDisableApprovalCommand()
        => new(
            "mailbox-disable-001",
            "controlled-mailbox-001",
            "mailbox-source-unsafe-activity",
            "policy-snapshot-mailbox-v1",
            MailboxSourceControlState.Active,
            MailboxSourceControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            MailboxSourceControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveServiceClientDisable ServiceClientDisableApprovalCommand()
        => new(
            "service-client-disable-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-tenant-admin-v1",
            ServiceClientControlState.Active,
            ServiceClientControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            ServiceClientControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveAiActorDisable AiActorDisableApprovalCommand()
        => new(
            "ai-actor-disable-001",
            "gpt-mediation-actor",
            "ai-actor-unsafe-proposals",
            "policy-snapshot-policy-admin-v1",
            AiActorControlState.Active,
            AiActorControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            AiActorControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveCommandCapabilityDisable CommandCapabilityDisableApprovalCommand()
        => new(
            "command-capability-disable-001",
            nameof(Hexalith.ChatBot.Contracts.Commands.MarkEmailAssociationNeedsReview),
            "command-capability-unsafe-execution",
            "policy-snapshot-policy-admin-v1",
            CommandCapabilityControlState.Active,
            CommandCapabilityControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            CommandCapabilityControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveOutboundChannelDisable OutboundChannelDisableApprovalCommand()
        => new(
            "outbound-channel-disable-001",
            "adapter:mailbox-outbound",
            "outbound-channel-policy-violation",
            "policy-snapshot-policy-admin-v1",
            OutboundChannelControlState.Active,
            OutboundChannelControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            OutboundChannelControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveOutboundChannelQuarantine OutboundChannelQuarantineApprovalCommand()
        => new(
            "outbound-channel-quarantine-001",
            "adapter:mailbox-outbound",
            "outbound-channel-policy-violation",
            "policy-snapshot-policy-admin-v1",
            OutboundChannelControlState.Active,
            OutboundChannelControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            OutboundChannelControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveCommandCapabilityQuarantine CommandCapabilityQuarantineApprovalCommand()
        => new(
            "command-capability-quarantine-001",
            nameof(Hexalith.ChatBot.Contracts.Commands.MarkEmailAssociationNeedsReview),
            "command-capability-unsafe-execution",
            "policy-snapshot-policy-admin-v1",
            CommandCapabilityControlState.Active,
            CommandCapabilityControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            CommandCapabilityControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveAiActorQuarantine AiActorQuarantineApprovalCommand()
        => new(
            "ai-actor-quarantine-001",
            "gpt-mediation-actor",
            "ai-actor-unsafe-proposals",
            "policy-snapshot-policy-admin-v1",
            AiActorControlState.Active,
            AiActorControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            AiActorControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveServiceClientQuarantine ServiceClientQuarantineApprovalCommand()
        => new(
            "service-client-quarantine-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-tenant-admin-v1",
            ServiceClientControlState.Active,
            ServiceClientControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            ServiceClientControlSchemaVersions.V1,
            CorrelationId);

    private static ApproveMailboxSourceQuarantine MailboxSourceQuarantineApprovalCommand()
        => new(
            "mailbox-quarantine-001",
            "controlled-mailbox-001",
            "mailbox-source-unsafe-activity",
            "policy-snapshot-mailbox-v1",
            MailboxSourceControlState.Active,
            MailboxSourceControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            MailboxSourceControlSchemaVersions.V1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.SubmitMailboxSourceRateLimit MailboxSourceRateLimitCommand()
        => new(
            "mailbox-rate-limit-001",
            "controlled-mailbox-001",
            "mailbox-source-noisy-intake",
            "policy-snapshot-mailbox-v1",
            OldBudget: 0,
            NewBudget: 200,
            Hexalith.ChatBot.Contracts.Enums.MailboxRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            MailboxSourceRateLimitSchemaVersions.V1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.SubmitServiceClientRateLimit ServiceClientRateLimitCommand()
        => new(
            "service-client-rate-limit-001",
            "cli-automation-client",
            "service-client-noisy-automation",
            "policy-snapshot-tenant-admin-v1",
            OldBudget: 0,
            NewBudget: 2000,
            Hexalith.ChatBot.Contracts.Enums.ServiceClientRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            ServiceClientRateLimitSchemaVersions.V1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.SubmitAiActorRateLimit AiActorRateLimitCommand()
        => new(
            "ai-actor-rate-limit-001",
            "gpt-mediation-actor",
            "ai-actor-noisy-proposals",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 200,
            Hexalith.ChatBot.Contracts.Enums.AiActorRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            AiActorRateLimitSchemaVersions.V1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.SubmitCommandCapabilityRateLimit CommandCapabilityRateLimitCommand()
        => new(
            "command-capability-rate-limit-001",
            "MarkEmailAssociationNeedsReview",
            "command-capability-noisy-submissions",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 200,
            Hexalith.ChatBot.Contracts.Enums.CommandCapabilityRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            CommandCapabilityRateLimitSchemaVersions.V1,
            CorrelationId);

    private static Hexalith.ChatBot.Contracts.Commands.SubmitOutboundChannelRateLimit OutboundChannelRateLimitCommand()
        => new(
            "outbound-channel-rate-limit-001",
            "adapter:mailbox-outbound",
            "outbound-channel-noisy-sends",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 200,
            Hexalith.ChatBot.Contracts.Enums.OutboundChannelRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            OutboundChannelRateLimitSchemaVersions.V1,
            CorrelationId);

    private static ContractRequestComplianceInvestigation ComplianceInvestigationCommand()
        => new(
            "investigation-001",
            "audit-query-001",
            ["audit-filter-001"],
            "compliance-investigation",
            "admin-requester",
            4,
            CorrelationId,
            "policy-snapshot-admin-v1",
            Hexalith.ChatBot.Contracts.Enums.ComplianceAuditRedactionState.MetadataOnly,
            Hexalith.ChatBot.Contracts.Enums.ComplianceEscalationStatus.NotRequested,
            ComplianceAdministrationSchemaVersions.V1);

    private static ContractSubmitRetentionConfigurationChange RetentionConfigurationChangeCommand()
        => new(
            "retention-change-001",
            "retention-snapshot-current",
            "retention-snapshot-proposed",
            8,
            new ContractRetentionConfigurationChangeSet(
            [
                new ContractRetentionWindow(ComplianceRetentionClassIds.SourceEmailMetadata, "source-email-metadata-window", 365),
                new ContractRetentionWindow(ComplianceRetentionClassIds.AuditRecords, "audit-records-window", 2555),
            ]),
            "compliance-retention-update",
            "admin-requester",
            ComplianceAdministrationSchemaVersions.V1,
            CorrelationId,
            "policy-snapshot-admin-v1",
            "sha256:oldretentionfingerprint001",
            "sha256:newretentionfingerprint001",
            new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero));

    private static SubmitDataClassInventoryChange DataClassInventoryChangeCommand()
        => new(
            "inventory-change-001",
            "inventory-snapshot-current",
            "inventory-snapshot-proposed",
            8,
            new DataClassInventoryChangeSet(DataClassInventoryCatalog.Published.Classifications),
            "data-class-inventory-update",
            "admin-requester",
            DataClassInventorySchemaVersions.V1,
            CorrelationId,
            "policy-snapshot-admin-v1",
            "sha256:oldinventoryfingerprint001",
            "sha256:newinventoryfingerprint001",
            new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero));

    private static SubmitTenantExportRequest TenantExportRequestCommand()
        => new(
            "export-run-001",
            "inventory-snapshot-current",
            8,
            new TenantExportRequestSpec(
                [ComplianceRetentionClassIds.SourceEmailMetadata, ComplianceRetentionClassIds.AuditRecords],
                new TenantExportScope("tenant-alpha", ["project-authorized-001"])),
            "tenant-export-request",
            "admin-requester",
            TenantExportSchemaVersions.V1,
            CorrelationId,
            "policy-snapshot-admin-v1",
            "sha256:exportmanifestfingerprint001",
            new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero));

    private static SubmitConsentLawfulBasisRecord ConsentLawfulBasisRecordCommand()
        => new(
            "consent-record-001",
            8,
            ConsentSubjectKinds.ExternalParticipant,
            "subject-locator-001",
            "project-authorized-001",
            ConsentLawfulBases.Consent,
            ConsentRecordStatuses.Active,
            "basis-source-dpia-001",
            DataClassRedactionSensitivities.Restricted,
            "consent-lawful-basis-request",
            "admin-requester",
            ConsentLawfulBasisSchemaVersions.V1,
            CorrelationId,
            "policy-snapshot-admin-v1",
            "sha256:consentrecordfingerprint001",
            new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero));

    private static SubmitDeletionErasureRequest DeletionErasureRequestCommand()
        => new(
            "deletion-run-001",
            "inventory-snapshot-current",
            8,
            new DeletionErasureRequestSpec(
                DeletionErasureModes.Erasure,
                [ComplianceRetentionClassIds.SourceEmailMetadata, ComplianceRetentionClassIds.AuditRecords],
                new DeletionErasureScope("tenant-alpha", ["project-authorized-001"])),
            "deletion-erasure-request",
            "admin-requester",
            DeletionErasureSchemaVersions.V1,
            CorrelationId,
            "policy-snapshot-admin-v1",
            "sha256:deletionprooffingerprint001",
            new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero));

    private static ContractMailboxConfigurationChangeSet MailboxConfigurationChangeSet()
        => new(
            [new ContractMonitoredMailboxPattern("controlled-mailbox-001", "graph-message-v1", "provider-connection-001", true, "mailbox-pattern-001")],
            [new ContractMailboxRoutingRule("routing-rule-001", ContractMailboxRoutingRuleKind.SourceContext, "graph-message-v1", "route-project-intake", 10, "mailbox-routing")],
            [new ContractMailboxProviderConnectionMetadata("provider-connection-001", ContractMailboxProviderKind.MicrosoftGraph, "sha256:credentialfingerprint001", "graph-permission-evidence-001", ContractMailboxPermissionFreshnessState.Fresh, new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero))],
            [new ContractMailboxPermissionStatus("permission-status-001", "provider-connection-001", "Mail.Read", ContractMailboxPermissionFreshnessState.Fresh, "graph-permission-evidence-001", new DateTimeOffset(2026, 6, 2, 4, 0, 0, TimeSpan.Zero), "permission-fresh")]);

    private static ClaimsPrincipal UiReviewer()
        => Principal(BoundTenant, new Claim("eventstore:surface", "ui"));

    private static ClaimsPrincipal Principal(string? tenantId, params Claim[] additionalClaims)
    {
        List<Claim> claims = [new("sub", ActorId)];
        if (tenantId is not null)
        {
            claims.Add(new Claim("eventstore:tenant", tenantId));
        }

        if (!additionalClaims.Any(static claim => claim.Type is ParticipantAuthorizationStage.ProjectOwnerClaim or OutboundDraftAuthorityEvaluator.ProjectScopeClaim))
        {
            claims.AddRange(new[] { "project-001", "project-002", "project-003", "project-authorized-001", "project-alpha" }
                .Select(static project => new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, project)));
        }

        claims.AddRange(additionalClaims);
        return Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    private static ClaimsPrincipal AdminPrincipal(string role)
        => Principal(
            BoundTenant,
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.TenantRoleClaim, role));

    private static ClaimsPrincipal PrincipalWithTenantClaims(params string[] tenantIds)
    {
        List<Claim> claims = [new("sub", ActorId)];
        claims.AddRange(tenantIds.Select(static tenantId => new Claim("eventstore:tenant", tenantId)));
        return Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    private static ClaimsPrincipal ServiceClientPrincipal(params Claim[] overrides)
    {
        List<Claim> claims =
        [
            new("sub", "service-account-cli-automation-client"),
            new("eventstore:tenant", BoundTenant),
            new(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, "cli-automation-client"),
            new(ClaimsServiceClientGrantResolver.ServiceClientClassClaim, "cli-automation"),
            new(ClaimsServiceClientGrantResolver.GrantIdClaim, "01ARZ3NDEKTSV4RRFFQ69G5FAV"),
            new(ClaimsServiceClientGrantResolver.GrantTenantClaim, BoundTenant),
            new(ClaimsServiceClientGrantResolver.GrantExpiryClaim, "2026-05-30T19:00:00Z"),
            new(ClaimsServiceClientGrantResolver.GrantScopeClaim, "notes.write"),
            new(ClaimsServiceClientGrantResolver.GrantCommandClaim, nameof(RecordGovernedNote)),
            new(ClaimsServiceClientGrantResolver.GrantSurfaceClaim, "cli"),
            new(ClaimsServiceClientGrantResolver.CommandSetVersionClaim, "command-set-v1"),
        ];

        foreach (string type in overrides.Select(static claim => claim.Type).Distinct(StringComparer.Ordinal))
        {
            _ = claims.RemoveAll(claim => string.Equals(claim.Type, type, StringComparison.Ordinal));
        }

        claims.AddRange(overrides);
        return Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    private static string Serialized(ProblemDetails problem)
        => JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private sealed record TenantScopedCommand(string TenantId, string ResourceName)
    {
        public string NoteId { get; } = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    }

    // Default allowlist for the stage tests, which exercise admission/audit/idempotency/lifecycle paths
    // with a generic command. Allowlist enforcement itself is covered by the dedicated allowlist tests
    // that inject the real hardcoded ChatBotSpineCommandAllowlist.
    private sealed class PermissiveSpineCommandAllowlist : ISpineCommandAllowlist
    {
        public bool IsAllowed(string? commandType) => true;
    }

    private sealed class FixedCorrectionDependencyReadiness : IAssociationCorrectionDependencyReadiness
    {
        public FixedCorrectionDependencyReadiness(bool ready)
            : this(new AssociationCorrectionDependencyReadinessStatus(ready, ready, ready, ready))
        {
        }

        public FixedCorrectionDependencyReadiness(AssociationCorrectionDependencyReadinessStatus status)
        {
            Status = status;
        }

        public AssociationCorrectionDependencyReadinessStatus Status { get; }

        public bool IsProjectionInvalidationReady => Status.IsReady;
    }

    private sealed class FixedTenantAiPolicySnapshotProvider(bool lowRiskAllowed) : ITenantAiPolicySnapshotProvider
    {
        public ValueTask<TenantAiPolicySnapshot?> TryGetAsync(
            string tenantId,
            string projectId,
            string? requestedPolicySnapshotId,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(requestedPolicySnapshotId);
            return ValueTask.FromResult<TenantAiPolicySnapshot?>(new TenantAiPolicySnapshot(
                tenantId,
                1,
                requestedPolicySnapshotId,
                lowRiskAllowed,
                "read-only",
                ["summarize-visible-context"],
                IsFresh: true,
                IsValid: true));
        }
    }

    private sealed record TenantScopedIdentifierCommand(string ProjectId);

    private sealed class RecordingAuthenticationStage(List<string> stages) : IAuthenticationStage
    {
        public ValueTask<ChatBotAuthenticationResult> AuthenticateAsync(ChatBotCommandSubmission submission, CancellationToken cancellationToken)
        {
            stages.Add("auth");
            return ValueTask.FromResult(ChatBotAuthenticationResult.Authenticated(ActorId, submission.Principal));
        }
    }

    private sealed class RecordingTenantBindingStage(List<string> stages) : ITenantBindingStage
    {
        public ValueTask<ChatBotTenantBindingResult> BindTenantAsync(
            ChatBotCommandSubmission submission,
            ChatBotAuthenticatedActor actor,
            CancellationToken cancellationToken)
        {
            stages.Add("tenant-bind");
            return ValueTask.FromResult(ChatBotTenantBindingResult.Bound(new ChatBotTenantBinding(BoundTenant)));
        }
    }

    private sealed class RecordingAuthorizationStage(List<string> stages, ChatBotAuthorizationResult result) : IAuthorizationStage
    {
        public ValueTask<ChatBotAuthorizationResult> AuthorizeAsync(
            ChatBotCommandSubmission submission,
            ChatBotAuthenticatedActor actor,
            ChatBotTenantBinding tenantBinding,
            CancellationToken cancellationToken)
        {
            stages.Add("authorize");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RecordingRiskClassifier(List<string> stages) : IRiskClassifier
    {
        public ValueTask<ChatBotRiskClassification> ClassifyAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            stages.Add("risk-classify");
            return ValueTask.FromResult(ChatBotRiskClassification.PassThrough);
        }
    }

    private sealed class OriginTamperingRiskClassifier : IRiskClassifier
    {
        public ChatBotSurfaceOrigin OriginObservedAfterTamperAttempt { get; private set; }

        public ValueTask<ChatBotRiskClassification> ClassifyAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            // Attempt to rewrite the immutable surface origin from inside the pipeline. `with` yields a separate
            // copy that is discarded; the gateway's submission is untouched.
            _ = context.Submission with { Origin = ChatBotSurfaceOrigin.Cli };
            OriginObservedAfterTamperAttempt = context.Submission.Origin;
            return new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier().ClassifyAsync(context, cancellationToken);
        }
    }

    private sealed class RecordingApprovalGate(List<string> stages) : IApprovalGate
    {
        public ValueTask<ChatBotApprovalResult> EvaluateAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            stages.Add("approval-gate");
            return ValueTask.FromResult(ChatBotApprovalResult.Approved);
        }
    }

    private sealed class RecordingIdempotencyStore(List<string>? stages = null) : IIdempotencyStore
    {
        public ValueTask<bool> PrepareDispatchAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
            => ValueTask.FromResult(true);

        public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            stages?.Add("coarse-idempotency");
            CoarseIdempotencyMetadata metadata = CoarseIdempotencyMetadata.UnsafeCreateForTesting(
                "command-execution",
                "recording-key",
                "recording-equivalence",
                DateTimeOffset.UtcNow.AddSeconds(60));
            context.SetIdempotency(metadata);
            return ValueTask.FromResult(CoarseIdempotencyDecision.Proceed(metadata));
        }

        public ValueTask RecordOutcomeAsync(
            CoarseIdempotencyMetadata metadata,
            CommandSubmissionResponse outcome,
            CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private sealed class FixedLifecycleTransitionGuard(LifecycleTransitionValidation result) : ILifecycleTransitionGuard
    {
        public LifecycleTransitionValidation ValidateCommandSubmission(ChatBotGatewayContext context)
            => result;

        public LifecycleTransitionValidation ResolveSkipTransition(LifecycleSkipTrigger trigger)
            => LifecycleTransitionValidation.Valid(new LifecycleTransitionDefinition("Received", "Skipped"));
    }

    private sealed class RecordingLifecycleTransitionGuard(List<string> stages, bool throwValidation = false) : ILifecycleTransitionGuard
    {
        public LifecycleTransitionValidation ValidateCommandSubmission(ChatBotGatewayContext context)
        {
            stages.Add("lifecycle-validation");
            if (throwValidation) { throw new InvalidOperationException("Injected lifecycle failure."); }
            return LifecycleTransitionValidation.Valid(new LifecycleTransitionDefinition("Received", "Proposed"));
        }

        public LifecycleTransitionValidation ResolveSkipTransition(LifecycleSkipTrigger trigger)
            => LifecycleTransitionValidation.Valid(new LifecycleTransitionDefinition("Received", "Skipped"));
    }

    private sealed class ConflictingIdempotencyStore : IIdempotencyStore
    {
        public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            CoarseIdempotencyMetadata metadata = CoarseIdempotencyMetadata.UnsafeCreateForTesting(
                "command-execution",
                "conflict-key",
                "conflict-equivalence",
                DateTimeOffset.UtcNow.AddSeconds(60));
            context.SetIdempotency(metadata);
            return ValueTask.FromResult(CoarseIdempotencyDecision.Conflict(metadata));
        }

        public ValueTask RecordOutcomeAsync(
            CoarseIdempotencyMetadata metadata,
            CommandSubmissionResponse outcome,
            CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private sealed class RecordingAuditWriter(List<string>? stages = null) : IAuditWriter, IAuditHistoryReader
    {
        private readonly Lock _sync = new();
        private readonly List<ChatBotAuthorizationFailureAuditFact> _authorizationFailures = [];
        private readonly List<AuditEnvelope> _envelopes = [];

        public IReadOnlyList<ChatBotAuthorizationFailureAuditFact> AuthorizationFailures
        {
            get
            {
                lock (_sync)
                {
                    return [.. _authorizationFailures];
                }
            }
        }

        public IReadOnlyList<AuditEnvelope> Envelopes
        {
            get
            {
                lock (_sync)
                {
                    return [.. _envelopes];
                }
            }
        }

        public bool ThrowPreCommit { get; init; }

        public Action? OnPreCommit { get; init; }
        public Action? OnPostCommit { get; init; }
        public Action? OnAuthorizationFailure { get; set; }

        public AuditWriteResult PreCommitResult { get; init; } = AuditWriteResult.Success;
        public AuditWriteResult PostCommitResult { get; init; } = AuditWriteResult.Success;

        public IReadOnlyList<AuditEnvelope> GetPostCommitEnvelopes(string tenantId, string commandId)
            => Envelopes.Where(envelope => envelope.Phase == AuditCommitPhase.PostCommit &&
                string.Equals(envelope.TenantId, tenantId, StringComparison.Ordinal) &&
                envelope.SourceEvidenceRefs.Contains($"command:{commandId}", StringComparer.Ordinal)).ToArray();

        public ValueTask RecordAuthorizationFailureAsync(ChatBotAuthorizationFailureAuditFact fact, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _authorizationFailures.Add(fact);
            }

            OnAuthorizationFailure?.Invoke();
            return ValueTask.CompletedTask;
        }

        public ValueTask<AuditWriteResult> RecordPreCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _envelopes.Add(envelope);
                stages?.Add("pre-commit-audit");
            }

            OnPreCommit?.Invoke();
            if (ThrowPreCommit) { throw new IOException("Injected pre-commit audit failure."); }
            return ValueTask.FromResult(PreCommitResult);
        }

        public ValueTask<AuditWriteResult> RecordPostCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _envelopes.Add(envelope);
                stages?.Add("post-commit-audit");
            }

            OnPostCommit?.Invoke();
            return ValueTask.FromResult(PostCommitResult);
        }
    }

    private sealed class RecordingReplayIntentQueue : IAuditReplayIntentQueue
    {
        public List<AuditReplayIntent> Intents { get; } = [];

        public bool ThrowNotifications { get; init; }
        public bool ThrowSnapshot { get; init; }
        public Action? OnSnapshot { get; set; }

        public IReadOnlyList<AuditReplayIntent> Snapshot()
        {
            OnSnapshot?.Invoke();
            return ThrowSnapshot ? throw new IOException("Injected queue failure.") : Intents.ToArray();
        }

        public ValueTask AcknowledgeAsync(AuditReplayIntent intent, CancellationToken cancellationToken)
        {
            Intents.Remove(intent);
            return ValueTask.CompletedTask;
        }

        public ValueTask EnqueueAsync(AuditReplayIntent intent, CancellationToken cancellationToken)
        {
            if (ThrowNotifications) { throw new IOException("Injected queue failure."); }
            Intents.Add(intent);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingOperatorAlertSink : IOperatorAlertSink
    {
        public List<OperatorAlert> Alerts { get; } = [];
        public bool ThrowNotifications { get; init; }

        public ValueTask EmitAsync(OperatorAlert alert, CancellationToken cancellationToken)
        {
            if (ThrowNotifications) { throw new IOException("Injected alert failure."); }
            Alerts.Add(alert);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedClock : ISystemClock
    {
        public static DateTimeOffset FixedUtcNow { get; } = new(2026, 5, 30, 18, 30, 0, TimeSpan.Zero);

        public DateTimeOffset UtcNow => FixedUtcNow;
    }

    private sealed class RecordingDispatcher(List<string>? stages = null, Action? onDispatch = null,
        Func<ChatBotGatewayContext, CancellationToken, Task>? beforeAcceptance = null) : ICommandDispatcher
    {
        public int DispatchCount { get; private set; }

        public async ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            DispatchCount++;
            stages?.Add("dispatch");
            onDispatch?.Invoke();
            if (beforeAcceptance is not null) { await beforeAcceptance(context, cancellationToken).ConfigureAwait(false); }
            return new ChatBotDispatchResult(DateTimeOffset.UtcNow);
        }
    }

    private sealed class ThrowingDispatcher : ICommandDispatcher
    {
        public ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => throw new HttpRequestException("EventStore gateway is unreachable.");
    }

    private sealed class AbortTrackingIdempotencyStore : IIdempotencyStore
    {
        public ValueTask<bool> PrepareDispatchAsync(CoarseIdempotencyMetadata metadata, CommandSubmissionResponse outcome, CancellationToken cancellationToken)
            => ValueTask.FromResult(true);

        public int AbortCount { get; private set; }

        public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            CoarseIdempotencyMetadata metadata = CoarseIdempotencyMetadata.UnsafeCreateForTesting(
                "command-execution",
                "abort-tracking-key",
                "abort-tracking-equivalence",
                DateTimeOffset.UtcNow.AddSeconds(60));
            context.SetIdempotency(metadata);
            return ValueTask.FromResult(CoarseIdempotencyDecision.Proceed(metadata));
        }

        public ValueTask RecordOutcomeAsync(
            CoarseIdempotencyMetadata metadata,
            CommandSubmissionResponse outcome,
            CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
        {
            AbortCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class DenyingAuthorizationStage(string reasonCode) : IAuthorizationStage
    {
        public ValueTask<ChatBotAuthorizationResult> AuthorizeAsync(
            ChatBotCommandSubmission submission,
            ChatBotAuthenticatedActor actor,
            ChatBotTenantBinding tenantBinding,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(ChatBotAuthorizationResult.Denied(reasonCode));
    }
}
