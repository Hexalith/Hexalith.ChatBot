using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Contracts.Commands;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Verifies command admission containment across origins and transports.</summary>
public sealed partial class CommandGatewayTests
{
    /// <summary>Admission cannot create bookkeeping without atomic participation regardless of origin.</summary>
    [Theory]
    [InlineData(ChatBotSurfaceOrigin.Api)]
    [InlineData(ChatBotSurfaceOrigin.Ui)]
    [InlineData(ChatBotSurfaceOrigin.Cli)]
    [InlineData(ChatBotSurfaceOrigin.Mcp)]
    [InlineData(ChatBotSurfaceOrigin.Worker)]
    [InlineData(ChatBotSurfaceOrigin.Mailbox)]
    [InlineData(ChatBotSurfaceOrigin.Ai)]
    public async Task ProductionAdmissionShouldRejectBookkeepingWithoutAtomicParticipationForEveryOrigin(ChatBotSurfaceOrigin origin)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        InMemoryOperationStatusStore statuses = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            operationStatusStore: statuses, admissionEvidence: evidence);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"), origin: origin);

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        result.Problem.Retryable.ShouldBeFalse();
        evidence.OperationCalls.ShouldBe(1);
        evidence.OperationFailure.ShouldBeNull();
        evidence.ProfileCalls.ShouldBe(1);
        evidence.AtomicCalls.ShouldBe(1);
        evidence.AtomicContext!.AdmissionEvidence.ShouldNotBeNull();
        evidence.AtomicContext.AdmissionEnvelope.ShouldNotBeNull();
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Missing, stale, wrong-scope, or merely current profile evidence cannot stand in for an accepted owner transaction.</summary>
    [Theory]
    [InlineData("absent", 0)]
    [InlineData("stale", 0)]
    [InlineData("mismatched", 0)]
    [InlineData("current-profile-only", 1)]
    public async Task ProfileEvidenceCannotSupplyMissingOwnerAtomicity(string candidate, int atomicCalls)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock, candidate);
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            operationStatusStore: statuses, admissionEvidence: evidence);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        evidence.OperationCalls.ShouldBe(1);
        evidence.AtomicCalls.ShouldBe(atomicCalls);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Caller-selected admission profiles and execution metadata fail before reservation.</summary>
    [Theory]
    [InlineData("profile")]
    [InlineData("admissionProfile")]
    [InlineData("nextCommand")]
    [InlineData("successorCommand")]
    [InlineData("riskClassification")]
    [InlineData("executionRecord")]
    [InlineData("ExecutionRecord")]
    [InlineData("AdmissionProfile")]
    public async Task CallerAdmissionSelectorsShouldFailBeforeReservation(string selector)
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        RecordingAuditWriter audit = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            admissionEvidence: new ChatBotAdmissionEvidenceValidator());
        Dictionary<string, object> payload = new() { ["noteId"] = "01ARZ3NDEKTSV4RRFFQ69G5FAY", ["tenantId"] = BoundTenant, [selector] = "forged" };
        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), payload,
            commandType: nameof(Contracts.Commands.RecordGovernedNote)), TestContext.Current.CancellationToken);
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    /// <summary>Production AI admission cannot create a proposal without current qualification.</summary>
    [Fact]
    public async Task ProductionAiAdmissionShouldTerminateWithoutCurrentQualificationAndNeverCreateProposal()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        SyntheticAdmissionEvidenceSource source = new() { Qualification = null };
        source.ProfileEvidence = new(BoundTenant, ActorId, nameof(Contracts.Commands.ProposeAIAction), "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            ChatBotAdmissionProfile.AiEffect, 8, null, new Dictionary<string, string>(), source.UtcNow.AddSeconds(-1), source.UtcNow.AddMinutes(1));
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            riskClassifier: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(), admissionEvidence: new ChatBotAdmissionEvidenceValidator(source, source));
        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), AiProposalCommand()), TestContext.Current.CancellationToken);
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.ClassifierIndeterminate).IsTerminal.ShouldBeTrue();
    }

    /// <summary>Missing, recordless, failed and indeterminate classifications fail closed.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task RequiredClassificationShouldContainLiteralNullRecordlessFailedAndIndeterminateOutputs(int mode)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            riskClassifier: new SyntheticMissingRiskClassifier(mode));
        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), AiProposalCommand()), TestContext.Current.CancellationToken);
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    /// <summary>A dependency-cancelled classifier is indeterminate for a live caller, while a caller abort stays a cancellation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClassifierCancellationShouldDistinguishDependencyTimeoutFromCallerAbortBeforeBookkeeping(bool callerAborts)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        CancellingRiskClassifier classifier = new(callerAborts ? caller : null);
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        InMemoryOperationStatusStore statuses = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, idempotencyStore: identities,
            operationStatusStore: statuses, riskClassifier: classifier);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), AiProposalCommand());

        if (callerAborts)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => gateway.SubmitAsync(submission, caller.Token).AsTask());
        }
        else
        {
            ChatBotGatewayResult result = await gateway.SubmitAsync(submission, caller.Token);
            result.IsAccepted.ShouldBeFalse();
            result.Problem!.Status.ShouldBe(422);
            result.Problem.Code.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
            result.Problem.Retryable.ShouldBeFalse();
        }

        classifier.Calls.ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>SDK admission rejects signed and unsigned bookkeeping without commit participation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SdkAdmissionShouldRejectSignedAndUnsignedBookkeepingWithoutCommitParticipation(bool signed)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, audit, replay, alerts,
            statuses, clock, new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = Principal(BoundTenant) },
        };
        Hexalith.ChatBot.Server.Authentication.ChatBotRequestContextResolver resolver = new(accessor);
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(new Contracts.Commands.RecordGovernedNote(operation));
        Dictionary<string, string> extensions = new() { ["actorId"] = ActorId, ["surfaceOrigin"] = "api" };
        if (signed)
        {
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(operation, BoundTenant, operation,
                nameof(Contracts.Commands.RecordGovernedNote), payload, CorrelationId, ActorId, "api", null);
        }
        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", operation,
            nameof(Contracts.Commands.RecordGovernedNote), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, ActorId, extensions);
        marker.IsValid(envelope).ShouldBe(signed);
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, resolver);
        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);
        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        evidence.OperationCalls.ShouldBe(1);
        evidence.OperationFailure.ShouldBeNull();
        // The marked path skips profile checks under D8/D9, deferred to Story 1.8's commit-participation contract.
        evidence.ProfileCalls.ShouldBe(signed ? 0 : 1);
        evidence.AtomicCalls.ShouldBe(1);
        evidence.AtomicContext!.AdmissionEvidence.ShouldNotBeNull();
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Marked-commit revalidation evaluates the issuer's own actor class and machine client, never a default user.</summary>
    [Theory]
    [InlineData("user", null)]
    [InlineData("service", "synthetic-service-client")]
    [InlineData("ai", "synthetic-ai-client")]
    public async Task MarkedCommitRevalidationShouldPreserveTheIssuerActorClassAndServiceClient(string actorClass, string? serviceClientId)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        InMemoryCoarseIdempotencyStore identities = new(clock);
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, new RecordingAuditWriter(), new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(), new InMemoryOperationStatusStore(), clock, new CommandSubmissionLifecycleTransitionGuard(),
            new PermissiveSpineCommandAllowlist(), Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", operation,
            nameof(Contracts.Commands.RecordGovernedNote), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Contracts.Commands.RecordGovernedNote(operation)),
            CorrelationId, null, ActorId, new Dictionary<string, string> { ["actorId"] = ActorId, ["surfaceOrigin"] = "api" });
        Hexalith.ChatBot.Server.Authentication.ChatBotRequestContext issuer = new(ActorId, BoundTenant, actorClass, serviceClientId,
            ChatBotSurfaceOrigin.Api, Principal(BoundTenant));

        _ = await pipeline.RevalidateMarkedCommitAsync(envelope, issuer, TestContext.Current.CancellationToken);

        ChatBotAuthenticatedActor actor = evidence.OperationContext.ShouldNotBeNull().Actor;
        actor.ActorId.ShouldBe(ActorId);
        actor.ActorType.ShouldBe(actorClass);
        actor.ServiceClientId.ShouldBe(serviceClientId);
        actor.RequestContext.ShouldBeSameAs(issuer);
        identities.RecordCount.ShouldBe(0);
    }

    /// <summary>Unknown commands or unreadable non-executor payloads cannot reach commit evidence checks.</summary>
    [Theory]
    [InlineData("SyntheticUnlistedCommand", "{}", ChatBotAuthorizationReasonCodes.CommandNotAllowlisted)]
    [InlineData(nameof(RecordGovernedNote), "", ChatBotMessageCodes.CommandContractInvalid)]
    [InlineData(nameof(RecordGovernedNote), "{", ChatBotMessageCodes.CommandContractInvalid)]
    public async Task MarkedCommitRevalidationRejectsUnlistedCommandsAndUnreadablePayloads(string commandType, string payload, string reason)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        InMemoryCoarseIdempotencyStore identities = new(clock);
        RecordingAuditWriter audit = new();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, audit, new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(), new InMemoryOperationStatusStore(), clock, new CommandSubmissionLifecycleTransitionGuard(),
            new PermissiveSpineCommandAllowlist(), Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", operation, commandType,
            System.Text.Encoding.UTF8.GetBytes(payload), CorrelationId, null, ActorId, null);
        Hexalith.ChatBot.Server.Authentication.ChatBotRequestContext issuer = new(ActorId, BoundTenant, "human", null,
            ChatBotSurfaceOrigin.Api, Principal(BoundTenant));

        string? refusal = await pipeline.RevalidateMarkedCommitAsync(envelope, issuer, TestContext.Current.CancellationToken);

        refusal.ShouldBe(reason);
        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    /// <summary>The SDK admission hook enforces the same classifier, approval and caller-metadata failures as HTTP.</summary>
    [Theory]
    [InlineData("classifier", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("approval-required", ChatBotMessageCodes.ApprovalRequired)]
    [InlineData("selector", ChatBotMessageCodes.CommandContractInvalid)]
    [InlineData("execution-record", ChatBotMessageCodes.CommandContractInvalid)]
    [InlineData("subtype", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("approval-failure", ChatBotRefusalReasonCodes.ApprovalStateInvalid)]
    public async Task SdkProcessMustContainEveryProfileFailureWithoutBookkeeping(string failure, string reason)
    {
        SyntheticAdmissionEvidenceSource source = new();
        object command = failure == "approval-failure" ? ApprovedExecutionCommand() : LowRiskExecutionCommand();
        string commandType = command.GetType().Name;
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(command, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        if (failure is "selector" or "subtype" or "execution-record")
        {
            Dictionary<string, object?> fields = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(payload.GetRawText())!;
            (string Field, object Value) metadata = failure switch
            {
                "selector" => ("admissionProfile", "ai-read-v1"),
                "execution-record" => ("executionRecord", new { outcome = "forged" }),
                "subtype" => ("assistanceKind", "undeclared-subtype"),
                _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
            };
            fields[metadata.Field] = metadata.Value;
            payload = System.Text.Json.JsonSerializer.SerializeToElement(fields);
        }
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        ChatBotAdmissionProfile profile = failure == "approval-failure" ? ChatBotAdmissionProfile.AiEffect : ChatBotAdmissionProfile.AiRead;
        source.ProfileEvidence = new(BoundTenant, ActorId, commandType, operation, profile, 8, "synthetic:owner-concurrency",
            ChatBotCommandAdmissionCatalog.RequiredStages(profile).ToDictionary(stage => stage, stage => "synthetic:" + stage),
            source.UtcNow.AddSeconds(-1), source.UtcNow.AddMinutes(1),
            new(BoundTenant, 1, "policy-snap-001", true, "read-only", ["summarize-visible-context"], true, true));
        SyntheticObservedAtomicAdmissionValidator evidence = new(new ChatBotAdmissionEvidenceValidator(source, source));
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore identities = new(source);
        InMemoryOperationStatusStore statuses = new();
        IRiskClassifier classifier = failure == "classifier" ? new SyntheticMissingRiskClassifier(0)
            : failure == "subtype" ? new DeterministicAiActionRiskClassifier()
            : new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            classifier, new AiActionApprovalGate(new Hexalith.ChatBot.Server.Governance.AiMediation.DefaultAiActionPolicyEvaluator(new FixedTenantAiPolicySnapshotProvider(false))),
            identities, audit, replay, alerts, statuses, source, new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(source), admissionEvidence: evidence);
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = Principal(BoundTenant) },
        };
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", "project-001", commandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, ActorId, new Dictionary<string, string> { ["actorId"] = ActorId, ["surfaceOrigin"] = "api" });
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, new(accessor));

        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(reason);
        evidence.OperationCalls.ShouldBe(1);
        evidence.ClassificationCalls.ShouldBe(failure is "approval-required" or "approval-failure" ? 1 : 0);
        evidence.ProfileCalls.ShouldBe(failure == "approval-failure" ? 1 : 0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Authentic markers never bypass current transport subject and tenant binding.</summary>
    [Theory]
    [InlineData("missing-tenant", "authentication_denied")]
    [InlineData("conflicting-tenant", "authentication_denied")]
    [InlineData("mismatched-tenant", "tenant_mismatch")]
    [InlineData("missing-subject", "authentication_denied")]
    [InlineData("conflicting-subject", "authentication_denied")]
    [InlineData("mismatched-user", "authentication_denied")]
    public async Task MarkedBookkeepingMustRejectInvalidCurrentTransportBindingBeforeOperationValidation(string binding, string reason)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        List<System.Security.Claims.Claim> claims = [new("sub", ActorId), new("eventstore:tenant", BoundTenant)];
        if (binding == "missing-tenant")
        {
            claims.RemoveAll(claim => claim.Type == "eventstore:tenant");
        }
        if (binding == "conflicting-tenant")
        {
            claims.Add(new("eventstore:tenant", "synthetic-foreign"));
        }
        if (binding == "missing-subject")
        {
            claims.RemoveAll(claim => claim.Type == "sub");
        }
        if (binding == "conflicting-subject")
        {
            claims.Add(new("sub", "synthetic-other"));
        }
        System.Security.Claims.ClaimsPrincipal principal = new(new System.Security.Claims.ClaimsIdentity(claims, "synthetic-authenticated"));
        string tenant = binding == "mismatched-tenant" ? "synthetic-foreign" : BoundTenant;
        string user = binding == "mismatched-user" ? "synthetic-other" : ActorId;
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(new Contracts.Commands.RecordGovernedNote(operation));
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        Dictionary<string, string> extensions = new() { ["actorId"] = user, ["surfaceOrigin"] = "api" };
        extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(operation, tenant, operation,
            nameof(Contracts.Commands.RecordGovernedNote), payload, CorrelationId, user, "api", null);
        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(operation, tenant, "chatbot", operation,
            nameof(Contracts.Commands.RecordGovernedNote), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, user, extensions);
        marker.IsValid(envelope).ShouldBeTrue();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, audit, new RecordingReplayIntentQueue(), new RecordingOperatorAlertSink(),
            new InMemoryOperationStatusStore(), clock, new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = principal },
        };
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, new(accessor));

        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(reason);
        audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(reason);
        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    /// <summary>Valid signatures cannot admit either executor terminal or any alternative result under the same identity.</summary>
    [Theory]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "valid", "original")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "absent", "original")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "other-completion-id", "original")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "valid", "source-version")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "other-result", "source-version")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "valid", "model-version")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "other-result", "model-version")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "valid", "original")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "absent", "original")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "other-completion-id", "original")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "valid", "unconfirmed")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "other-result", "unconfirmed")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "valid", "failure-reason")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "other-result", "failure-reason")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "valid", "original", true)]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "valid", "original", true)]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "absent", "original", true)]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "absent", "original", true)]
    public async Task ExecutorTerminalsShouldRefuseWithoutAtomicParticipation(
        string commandType, string markerCase, string payloadVariant, bool workload = false)
    {
        new ChatBotCommandAdmissionCatalog().Find(commandType).ShouldBe(ChatBotAdmissionProfile.CommandExecution);
        ChatBotCommandAdmissionCatalog.IsExecutorTerminalCommand(commandType).ShouldBeTrue();
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = new(new ChatBotAdmissionEvidenceValidator());
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        ChatBotCommandAdmissionPipeline pipeline = new(
            new ClaimsAuthenticationStage(),
            new ClaimsTenantBindingStage(),
            new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(),
            new PassThroughApprovalGate(),
            identities,
            audit,
            new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(),
            statuses,
            clock,
            new CommandSubmissionLifecycleTransitionGuard(),
            new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock),
            admissionEvidence: evidence);
        string actor = workload ? "ai-execution-coordinator" : ActorId;
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = workload ? ProcessRelayPrincipal() : Principal(BoundTenant) },
        };
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string conversation = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        object original = commandType == nameof(CompleteLowRiskAiAssistance)
            ? MarkedCompleteLowRisk(conversation)
            : MarkedCompleteCancellation(conversation);
        // Compare failure reasons between two unconfirmed results, keeping confirmation and completion identity fixed.
        if (payloadVariant == "failure-reason" && original is CompleteAiResponseGenerationCancellation cancellationBaseline)
        {
            original = cancellationBaseline with { Confirmed = false, FailureReasonCode = "cancellation_not_confirmed" };
        }

        object command = (payloadVariant, original) switch
        {
            ("original", _) => original,
            ("source-version", CompleteLowRiskAiAssistance completion) => completion with
            {
                Execution = completion.Execution with
                {
                    ExpectedProposalSourceVersion = completion.Execution.ExpectedProposalSourceVersion + 1,
                },
            },
            ("model-version", CompleteLowRiskAiAssistance completion) => completion with
            {
                Record = completion.Record with { ModelVersion = "test-model-v2" },
            },
            ("unconfirmed", CompleteAiResponseGenerationCancellation cancellation) => cancellation with
            {
                Confirmed = false,
                FailureReasonCode = "cancellation_not_confirmed",
            },
            ("failure-reason", CompleteAiResponseGenerationCancellation cancellation) => cancellation with
            {
                FailureReasonCode = "provider-cancellation-unobserved",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(payloadVariant), payloadVariant, null),
        };
        System.Text.Json.JsonSerializerOptions payloadOptions = new(System.Text.Json.JsonSerializerDefaults.Web);
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(command, payloadOptions);
        Dictionary<string, string> extensions = workload
            ? SignedSystemExtensions(actor, "ai-execution-coordinator")
            : new() { ["actorId"] = actor, ["surfaceOrigin"] = "ai-execution-coordinator" };
        System.Text.Json.JsonElement? markerPayload = markerCase switch
        {
            "valid" => payload,
            "absent" => null,
            "other-result" => System.Text.Json.JsonSerializer.SerializeToElement(original, payloadOptions),
            "other-completion-id" => System.Text.Json.JsonSerializer.SerializeToElement<object>(command switch
            {
                CompleteLowRiskAiAssistance completion => completion with { CompletionId = "01ARZ3NDEKTSV4RRFFQ69G5FBA" },
                CompleteAiResponseGenerationCancellation cancellation => cancellation with { CompletionId = "01ARZ3NDEKTSV4RRFFQ69G5FBA" },
                _ => throw new InvalidOperationException("Expected an executor terminal command."),
            }, payloadOptions),
            _ => throw new ArgumentOutOfRangeException(nameof(markerCase), markerCase, null),
        };
        if (markerPayload is { } signedPayload)
        {
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(
                operation,
                BoundTenant,
                conversation,
                commandType,
                signedPayload,
                CorrelationId,
                actor,
                "ai-execution-coordinator",
                null);
        }
        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(
            operation,
            BoundTenant,
            "chatbot",
            conversation,
            commandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload),
            CorrelationId,
            null,
            actor,
            extensions);
        bool validMarker = markerCase == "valid";
        marker.IsValid(envelope).ShouldBe(validMarker);
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, new(accessor));

        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)),
            TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        string failure = validMarker ? ChatBotMessageCodes.CanonicalExecutionUnavailable
            : workload ? ChatBotAuthorizationReasonCodes.AuthenticationDenied
            : ChatBotAuthorizationReasonCodes.AuthorizationDenied;
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(failure);
        if (validMarker)
        {
            audit.AuthorizationFailures.ShouldBeEmpty();
        }
        else
        {
            audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(failure);
        }

        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Even the exact signed EventStore workflow transport cannot admit a review transition.</summary>
    [Theory]
    [InlineData("valid", ChatBotMessageCodes.CanonicalExecutionUnavailable)]
    [InlineData("unsigned", ChatBotAuthorizationReasonCodes.AuthorizationDenied)]
    [InlineData("authenticated-human", ChatBotAuthorizationReasonCodes.AuthorizationDenied)]
    [InlineData("other-tenant", ChatBotAuthorizationReasonCodes.AuthorizationDenied)]
    [InlineData("different-actor", ChatBotAuthorizationReasonCodes.AuthorizationDenied)]
    [InlineData("mixed-service-identity", ChatBotAuthorizationReasonCodes.AuthorizationDenied)]
    public async Task WorkflowReviewShouldNeverAdmitThroughTheSdk(string binding, string reason)
    {
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        RecordingAuthorizationFailureCounter counter = new();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, audit, replay, alerts, statuses, clock,
            new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock),
            authorizationFailureCounter: counter, admissionEvidence: new Hexalith.ChatBot.Server.Acceptance.Story132AcceptanceAdmissionEvidenceValidator());
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = binding == "authenticated-human" ? Principal(BoundTenant) : ProcessRelayPrincipal(),
            },
        };
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string commandType = nameof(RecordWorkflowReviewTransition);
        const string actor = WorkflowReviewCommandWriter.Actor;
        RecordWorkflowReviewTransition command = new(OperationalQueueFamily.FailedIngestion, "subject-alpha", "project-alpha", 1, 0,
            "failed", "owner-unavailable");
        string stream = command.StreamId(BoundTenant);
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(command);
        Dictionary<string, string> extensions = SignedSystemExtensions(actor, "workflow");
        if (binding == "mixed-service-identity")
        {
            extensions["serviceClientId"] = "service-client-alpha";
        }

        if (binding is not ("unsigned" or "authenticated-human"))
        {
            string signedTenant = binding == "other-tenant" ? "another-tenant" : BoundTenant;
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(operation, signedTenant, stream, commandType,
                payload, CorrelationId, actor, "workflow", null);
        }

        CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", stream, commandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null,
            binding == "different-actor" ? "actor-other" : binding == "authenticated-human" ? ActorId : actor, extensions);
        marker.IsValid(envelope).ShouldBe(binding is "valid" or "different-actor" or "mixed-service-identity");
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, new(accessor));

        var result = await stage.EvaluateAsync(new(new DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode.ShouldBe(reason);
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        if (binding == "valid")
        {
            audit.AuthorizationFailures.ShouldBeEmpty();
            counter.RecordedTenants.ShouldBeEmpty();
        }
        else
        {
            var failure = audit.AuthorizationFailures.ShouldHaveSingleItem();
            failure.ReasonCode.ShouldBe(reason);
            if (binding == "authenticated-human")
            {
                failure.TenantId.ShouldBe(BoundTenant);
                failure.ActorId.ShouldBe(ActorId);
                counter.RecordedTenants.ShouldBe([BoundTenant]);
            }
        }

        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    private static System.Security.Claims.ClaimsPrincipal ProcessRelayPrincipal()
        => new(new System.Security.Claims.ClaimsIdentity(
        [
            new("sub", "workload:eventstore"),
            new("eventstore:workload", "eventstore"),
            new("eventstore:operation", "domain-service:process"),
        ], "EventStoreWorkload"));

    private static Dictionary<string, string> SignedSystemExtensions(string actor, string origin)
        => new(StringComparer.Ordinal)
        {
            ["actorId"] = actor,
            ["actorType"] = "system",
            ["surfaceOrigin"] = origin,
            [EventStoreGatewayVerifiedOrigin.ExtensionKey] = "chatbot",
            [EventStoreGatewayVerifiedOrigin.ActorExtensionKey] = actor,
        };

    /// <summary>Marked executor terminal snapshots that are empty, unparseable or contradictory fail as contract-invalid without bookkeeping.</summary>
    [Theory]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "empty")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "malformed")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "array")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "type-mismatch")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "missing-execution")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "non-positive-source-version")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "proposal-mismatch")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "proposal-mismatch", true)]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "correlation-mismatch")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "missing-record")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "record-mismatch")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "unsafe-identifier")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "empty")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "malformed")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "array")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "type-mismatch")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "unsafe-identifier")]
    public async Task MarkedExecutorTerminalSnapshotsShouldRejectMalformedOrContradictoryPayloadsAsContractInvalid(
        string commandType, string defect, bool workload = false)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = new(new ChatBotAdmissionEvidenceValidator());
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), identities, audit, replay, alerts,
            statuses, clock, new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock), admissionEvidence: evidence);
        string actor = workload ? "ai-execution-coordinator" : ActorId;
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = workload ? ProcessRelayPrincipal() : Principal(BoundTenant) },
        };
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string conversation = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        bool lowRisk = commandType == nameof(CompleteLowRiskAiAssistance);
        object command = lowRisk ? MarkedCompleteLowRisk(conversation) : MarkedCompleteCancellation(conversation);
        System.Text.Json.Nodes.JsonObject json = System.Text.Json.JsonSerializer.SerializeToNode(
            command, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.AsObject();
        byte[] payload = defect switch
        {
            "empty" => [],
            "malformed" => "{\"conversationId\":"u8.ToArray(),
            "array" => "[]"u8.ToArray(),
            "type-mismatch" => Mutate(json, node => node[lowRisk ? "execution" : "projectId"] = new System.Text.Json.Nodes.JsonArray()),
            "missing-execution" => Mutate(json, node => node.Remove("execution")),
            "non-positive-source-version" => Mutate(json, node => node["execution"]!["expectedProposalSourceVersion"] = 0),
            "proposal-mismatch" => Mutate(json, node => node["record"]!["proposalId"] = "01ARZ3NDEKTSV4RRFFQ69G5FAB"),
            "correlation-mismatch" => Mutate(json, node => node["record"]!["correlationId"] = "01ARZ3NDEKTSV4RRFFQ69G5FAB"),
            "missing-record" => Mutate(json, node => node.Remove("record")),
            "record-mismatch" => Mutate(json, node => node["record"]!["executionId"] = "01ARZ3NDEKTSV4RRFFQ69G5FAB"),
            "unsafe-identifier" => Mutate(json, node => node[lowRisk ? "completionId" : "generationId"] = "unsafe identifier"),
            _ => throw new ArgumentOutOfRangeException(nameof(defect), defect, null),
        };
        Dictionary<string, string> extensions = workload
            ? SignedSystemExtensions(actor, "ai-execution-coordinator")
            : new() { ["actorId"] = actor, ["surfaceOrigin"] = "ai-execution-coordinator" };
        IChatBotAdmissionMarker admissionMarker = new AcceptingAdmissionMarker();
        if (workload)
        {
            DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(payload);
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(operation, BoundTenant, conversation,
                commandType, document.RootElement, CorrelationId, actor, "ai-execution-coordinator", null);
            admissionMarker = marker;
        }

        Hexalith.EventStore.Contracts.Commands.CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", conversation, commandType,
            payload, CorrelationId, null, actor, extensions);
        admissionMarker.IsValid(envelope).ShouldBeTrue();
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, admissionMarker, new(accessor));

        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new Hexalith.EventStore.Contracts.Commands.DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>().ReasonCode
            .ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        if (workload)
        {
            audit.AuthorizationFailures.ShouldBeEmpty();
        }
        else
        {
            audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        }

        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    private static byte[] Mutate(System.Text.Json.Nodes.JsonObject json, Action<System.Text.Json.Nodes.JsonObject> change)
    {
        System.Text.Json.Nodes.JsonObject copy = json.DeepClone().AsObject();
        change(copy);
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(copy);
    }

    /// <summary>Profile evidence failures keep their distinct gateway outcome instead of falling through to authorization denial.</summary>
    [Theory]
    [InlineData(ChatBotRefusalReasonCodes.ApprovalStateInvalid, 409, ChatBotMessageCodes.InvalidLifecycleTransition, false)]
    [InlineData(ChatBotRefusalReasonCodes.ApprovedCommandScopeExceeded, 403, ChatBotMessageCodes.RefusalBlockedAction, false)]
    [InlineData(ChatBotMessageCodes.ProjectAiContextPackageUnavailable, 503, ChatBotMessageCodes.ProjectAiContextPackageUnavailable, true)]
    public async Task ProfileEvidenceFailuresShouldRouteToTheirTypedGatewayStatus(string reason, int status, string code, bool retryable)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        AcceptingTrackingAdmissionEvidenceValidator evidence = new(profileFailure: reason);
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities, admissionEvidence: evidence);

        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource")),
            TestContext.Current.CancellationToken);

        Hexalith.ChatBot.Client.Generated.ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(status);
        problem.Code.ShouldBe(code);
        problem.Retryable.ShouldBe(retryable);
        problem.Category.ShouldBe(status switch
        {
            403 => Hexalith.ChatBot.Client.Generated.ProblemDetailsCategory.Authorization_denied,
            409 => Hexalith.ChatBot.Client.Generated.ProblemDetailsCategory.Conflict,
            503 => Hexalith.ChatBot.Client.Generated.ProblemDetailsCategory.Internal_error,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
        });
        problem.ClientAction.ShouldBe(status switch
        {
            403 => Hexalith.ChatBot.Client.Generated.ProblemDetailsClientAction.Escalate,
            409 => DefaultProblemDetailsFactory().CreateInvalidLifecycleTransition(CorrelationId, TaskId).ClientAction,
            503 => Hexalith.ChatBot.Client.Generated.ProblemDetailsClientAction.RetryLater,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
        });
        problem.Details.Visibility.ShouldBe(Hexalith.ChatBot.Client.Generated.ProblemDetailsDetailsVisibility.Metadata_only);
        evidence.ProfileCalls.ShouldBe(1);
        evidence.AtomicCalls.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
    }

    /// <summary>
    /// A rejection flag on a structurally malformed classifier output never masks the terminal classifier outcome, while a
    /// well-formed unsupported-command rejection keeps the classifier's own precedence over its indeterminate flag.
    /// </summary>
    [Theory]
    [InlineData("rejected-undefined-risk", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("rejected-undefined-action-class", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("rejected-missing-tuple", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("rejected-indeterminate", ChatBotAuthorizationReasonCodes.CommandNotAllowlisted)]
    [InlineData("rejected-determinate", ChatBotAuthorizationReasonCodes.CommandNotAllowlisted)]
    [InlineData("indeterminate", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("rejected-missing-action-classes", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("indeterminate-outer-reason-only", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("indeterminate-record-reason-only", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("rejected-outer-only", ChatBotAuthorizationReasonCodes.CommandNotAllowlisted)]
    public async Task ClassifierMalformationShouldBeCheckedBeforeRejection(string output, string reason)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        RecordingReplayIntentQueue replay = new();
        InMemoryOperationStatusStore statuses = new();
        MutatingRiskClassifier classifier = new(new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(), classification => output switch
        {
            "rejected-indeterminate" => classification with
            {
                Record = classification.Record! with { Rejected = true, IndeterminateReason = "synthetic-indeterminate" },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "rejected-undefined-risk" => classification with
            {
                Record = classification.Record! with { Rejected = true, RiskClass = (AiActionRiskClass)int.MaxValue },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "rejected-undefined-action-class" => classification with
            {
                Record = classification.Record! with { Rejected = true, RiskActionClasses = [(AiActionRiskActionClass)int.MaxValue] },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "rejected-missing-tuple" => classification with
            {
                Record = classification.Record! with { Rejected = true, InputTuple = null! },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "indeterminate" => classification with
            {
                Record = classification.Record! with { IndeterminateReason = "synthetic-indeterminate" },
                Rejected = true,
                RejectionReasonCode = ChatBotMessageCodes.ClassifierIndeterminate,
            },
            "rejected-missing-action-classes" => classification with
            {
                Record = classification.Record! with { Rejected = true, RiskActionClasses = null! },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "indeterminate-outer-reason-only" => classification with
            {
                Record = classification.Record! with { Rejected = false, IndeterminateReason = null },
                Rejected = false,
                RejectionReasonCode = ChatBotMessageCodes.ClassifierIndeterminate,
            },
            "indeterminate-record-reason-only" => classification with
            {
                Record = classification.Record! with { Rejected = false, IndeterminateReason = "synthetic-indeterminate" },
                Rejected = false,
                RejectionReasonCode = null,
            },
            "rejected-outer-only" => classification with
            {
                Record = classification.Record! with { Rejected = false, IndeterminateReason = null },
                Rejected = true,
                RejectionReasonCode = null,
            },
            "rejected-determinate" => classification with { Record = classification.Record! with { Rejected = true }, Rejected = false, RejectionReasonCode = null },
            _ => throw new ArgumentOutOfRangeException(nameof(output), output, null),
        });
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, idempotencyStore: identities,
            operationStatusStore: statuses, riskClassifier: classifier);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), AiProposalCommand());

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.Problem.ShouldNotBeNull().Code.ShouldBe(reason == ChatBotMessageCodes.ClassifierIndeterminate
            ? ChatBotMessageCodes.ClassifierIndeterminate
            : DefaultProblemDetailsFactory().CreateCommandNotAllowlisted(CorrelationId, TaskId).Code);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await statuses.TryGetAsync(BoundTenant, submission.TaskId.ShouldNotBeNull(), TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>An absent or undeclared approval disposition fails closed, and a blocked unclassifiable command keeps its terminal outcome.</summary>
    [Theory]
    [InlineData("null", "command-not-allowlisted")]
    [InlineData("undeclared", "command-not-allowlisted")]
    [InlineData("blocked-indeterminate", ChatBotMessageCodes.ClassifierIndeterminate)]
    [InlineData("blocked-contract", ChatBotMessageCodes.CommandContractInvalid)]
    [InlineData("blocked-authority", "command-not-allowlisted")]
    public async Task ApprovalDispositionsShouldFailClosedWithTypedOutcomes(string disposition, string expected)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        ScriptedApprovalGate gate = new(disposition switch
        {
            "null" => null,
            "undeclared" => new ChatBotApprovalResult((ChatBotApprovalResultKind)int.MaxValue, "synthetic", "none"),
            "blocked-indeterminate" => ChatBotApprovalResult.Blocked(ChatBotMessageCodes.ClassifierIndeterminate),
            "blocked-contract" => ChatBotApprovalResult.Blocked(ChatBotMessageCodes.CommandContractInvalid),
            "blocked-authority" => ChatBotApprovalResult.Blocked("insufficient-authority"),
            _ => throw new ArgumentOutOfRangeException(nameof(disposition), disposition, null),
        });
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities, approvalGate: gate);

        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), AiProposalCommand()), TestContext.Current.CancellationToken);

        gate.Calls.ShouldBe(1);
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(expected == "command-not-allowlisted"
            ? DefaultProblemDetailsFactory().CreateCommandNotAllowlisted(CorrelationId, TaskId).Code
            : expected);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    /// <summary>Both admission transports contain approval dependency faults but preserve caller cancellation.</summary>
    [Theory]
    [InlineData(false, "throw")]
    [InlineData(false, "dependency-cancellation")]
    [InlineData(false, "caller-cancellation")]
    [InlineData(false, "caller-cancellation-then-throw")]
    [InlineData(true, "throw")]
    [InlineData(true, "dependency-cancellation")]
    [InlineData(true, "caller-cancellation")]
    [InlineData(true, "caller-cancellation-then-throw")]
    public async Task ApprovalGateFaultsCannotAdmitOrWriteAcrossTransports(bool sdk, string failure)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bool callerAborts = failure is "caller-cancellation" or "caller-cancellation-then-throw";
        ScriptedApprovalGate gate = new(ChatBotApprovalResult.Approved, token =>
        {
            if (callerAborts)
            {
                caller.Cancel();
                if (failure == "caller-cancellation")
                {
                    token.ThrowIfCancellationRequested();
                }
            }
            if (failure == "dependency-cancellation")
            {
                throw new OperationCanceledException(new CancellationToken(canceled: true));
            }
            throw new InvalidOperationException("synthetic-approval-dependency-sentinel");
        });
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), AiProposalCommand());
        string operation = submission.Request.CommandId;

        if (sdk)
        {
            ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
                new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier(), gate, identities, audit, replay, alerts, statuses,
                clock, new CommandSubmissionLifecycleTransitionGuard(), new PermissiveSpineCommandAllowlist(),
                Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock),
                admissionEvidence: new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyAdmissionEvidenceValidator());
            Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = submission.Principal },
            };
            ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities,
                new DataProtectionChatBotAdmissionMarker(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()), new(accessor));
            CommandEnvelope envelope = new(operation, BoundTenant, "chatbot", "project-001", nameof(ProposeAIAction),
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(submission.Request.Command), CorrelationId, null, ActorId,
                new Dictionary<string, string> { ["actorId"] = ActorId, ["surfaceOrigin"] = "api" });
            if (callerAborts)
            {
                await Should.ThrowAsync<OperationCanceledException>(() => stage.EvaluateAsync(new(new DomainServiceRequest(envelope, null)), caller.Token));
            }
            else
            {
                var result = await stage.EvaluateAsync(new(new DomainServiceRequest(envelope, null)), caller.Token);
                result.IsAccepted.ShouldBeFalse();
                result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>()
                    .ReasonCode.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
            }
        }
        else
        {
            CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, alertSink: alerts,
                clock: clock, idempotencyStore: identities, operationStatusStore: statuses, approvalGate: gate);
            if (callerAborts)
            {
                await Should.ThrowAsync<OperationCanceledException>(() => gateway.SubmitAsync(submission, caller.Token).AsTask());
            }
            else
            {
                ChatBotGatewayResult result = await gateway.SubmitAsync(submission, caller.Token);
                result.IsAccepted.ShouldBeFalse();
                result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
                result.Problem.Status.ShouldBe(503);
            }
        }

        gate.Calls.ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    private static CompleteLowRiskAiAssistance MarkedCompleteLowRisk(string conversation)
    {
        ExecuteLowRiskAIAssistance execution = new(
            "project-alpha",
            "01ARZ3NDEKTSV4RRFFQ69G5FAQ",
            "01ARZ3NDEKTSV4RRFFQ69G5FAR",
            "01ARZ3NDEKTSV4RRFFQ69G5FAS",
            ActorId,
            LowRiskAiAssistanceKind.SummarizeVisibleContext,
            "01ARZ3NDEKTSV4RRFFQ69G5FAT",
            "v1",
            "metadata_only",
            "collaboration_input",
            "disabled",
            ["evidence:visible-context"],
            ["evidence:visible-context"],
            [],
            8,
            "policy-snapshot-alpha",
            CorrelationId,
            "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        LowRiskAiAssistanceExecutionRecord record = new(
            execution.ExecutionId,
            execution.ProposalId,
            "summarize-visible-context",
            "success",
            "test-provider",
            "test-model-v1",
            new DateTimeOffset(2026, 6, 1, 0, 6, 0, TimeSpan.Zero),
            execution.SourceEvidenceReferences,
            execution.ContextPackageId,
            execution.ContextPackageVersion,
            execution.ContextPackageRedactionState,
            execution.PolicySnapshotId!,
            "low-risk-allowed",
            $"audit:{execution.ExecutionId}",
            "available",
            execution.CorrelationId,
            "metadata_only",
            "metadata_only",
            "none");
        return new CompleteLowRiskAiAssistance(execution, conversation, record, "01ARZ3NDEKTSV4RRFFQ69G5FAZ");
    }

    private static CompleteAiResponseGenerationCancellation MarkedCompleteCancellation(string conversation)
        => new(
            "project-alpha",
            conversation,
            "01ARZ3NDEKTSV4RRFFQ69G5FAQ",
            "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId,
            true,
            null,
            "01ARZ3NDEKTSV4RRFFQ69G5FAZ");

    private static SyntheticObservedAtomicAdmissionValidator SyntheticBookkeepingEvidence(FixedClock clock, string candidate = "current-profile-only")
    {
        SyntheticAdmissionEvidenceSource source = new() { UtcNow = clock.UtcNow };
        source.ProfileEvidence = new(BoundTenant, ActorId, nameof(Contracts.Commands.RecordGovernedNote), "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            ChatBotAdmissionProfile.CommandExecution, 0, "synthetic:owner-concurrency",
            ChatBotCommandAdmissionCatalog.RequiredStages(ChatBotAdmissionProfile.CommandExecution).ToDictionary(stage => stage, stage => "synthetic:" + stage),
            clock.UtcNow.AddSeconds(-1), clock.UtcNow.AddMinutes(1));
        source.ProfileEvidence = candidate switch
        {
            "absent" => null,
            "stale" => source.ProfileEvidence with { ExpiresAt = clock.UtcNow },
            "mismatched" => source.ProfileEvidence with { TenantId = "other-tenant" },
            "current-profile-only" => source.ProfileEvidence,
            _ => throw new ArgumentOutOfRangeException(nameof(candidate), candidate, null),
        };
        return new(new ChatBotAdmissionEvidenceValidator(source, clock));
    }

    /// <summary>Caller-supplied risk and effect metadata cannot replace trusted classification inputs.</summary>
    [Theory]
    [InlineData("risk")]
    [InlineData("effect")]
    [InlineData("policy")]
    [InlineData("metadata-supported")]
    public async Task CallerCannotForgeTrustedCommandRiskOrEffectMetadata(string field)
    {
        RecordingDispatcher dispatcher = new();
        InMemoryCoarseIdempotencyStore identities = new(new FixedClock());
        RecordingAuditWriter audit = new();
        InMemoryOperationStatusStore statuses = new();
        Contracts.Commands.ProposeAIAction proposal = AiProposalCommand();
        proposal = field switch
        {
            "risk" => proposal with { CommandDefaultRisk = AiActionRiskClass.LowRisk },
            "effect" => proposal with { EffectSurface = "read-only" },
            "metadata-supported" => proposal with { CommandMetadataSupported = false },
            "policy" => proposal with { TenantPolicyClassification = "low-risk" },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
        };
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), proposal);
        ChatBotGatewayResult result = await Gateway(dispatcher, auditWriter: audit, idempotencyStore: identities,
            operationStatusStore: statuses, admissionEvidence: new ChatBotAdmissionEvidenceValidator())
            .SubmitAsync(submission, TestContext.Current.CancellationToken);
        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        dispatcher.DispatchCount.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await statuses.TryGetAsync(BoundTenant, submission.TaskId.ShouldNotBeNull(), TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Profile evidence failures retain typed, metadata-only catalog outcomes.</summary>
    [Theory]
    [InlineData(ChatBotRefusalReasonCodes.ApprovalStateInvalid, ChatBotMessageCodes.InvalidLifecycleTransition)]
    [InlineData(ChatBotRefusalReasonCodes.ApprovedCommandScopeExceeded, ChatBotMessageCodes.RefusalBlockedAction)]
    [InlineData(ChatBotMessageCodes.ProjectAiContextPackageUnavailable, ChatBotMessageCodes.ProjectAiContextPackageUnavailable)]
    public void ProfileEvidenceFailuresShouldKeepTypedSafeCatalogOutcomes(string reason, string code)
    {
        Hexalith.ChatBot.Client.Generated.ProblemDetails problem = DefaultProblemDetailsFactory().CreateAuthorizationProblem(reason, CorrelationId, TaskId);
        problem.Code.ShouldBe(code);
        problem.Details.Visibility.ShouldBe(Hexalith.ChatBot.Client.Generated.ProblemDetailsDetailsVisibility.Metadata_only);
    }

    /// <summary>Marked executor terminals over the EventStore process relay must still pass full system-producer binding.</summary>
    [Theory]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "different-actor")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "mixed-service-identity")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), "missing-verified-origin")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "different-actor")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "mixed-service-identity")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), "missing-verified-origin")]
    public async Task ExecutorTerminalsShouldDenyInvalidWorkloadBindings(string commandType, string defect)
    {
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = new(new ChatBotAdmissionEvidenceValidator());
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        ChatBotCommandAdmissionPipeline pipeline = new(
            new ClaimsAuthenticationStage(),
            new ClaimsTenantBindingStage(),
            new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(),
            new PassThroughApprovalGate(),
            identities,
            audit,
            new RecordingReplayIntentQueue(),
            new RecordingOperatorAlertSink(),
            statuses,
            clock,
            new CommandSubmissionLifecycleTransitionGuard(),
            new PermissiveSpineCommandAllowlist(),
            Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Authorizer(clock),
            admissionEvidence: evidence);
        Microsoft.AspNetCore.Http.HttpContextAccessor accessor = new()
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = ProcessRelayPrincipal() },
        };
        DataProtectionChatBotAdmissionMarker marker = new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string conversation = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string actor = "ai-execution-coordinator";
        object command = commandType == nameof(CompleteLowRiskAiAssistance)
            ? MarkedCompleteLowRisk(conversation)
            : MarkedCompleteCancellation(conversation);
        System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(
            command, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Dictionary<string, string> extensions = SignedSystemExtensions(actor, "ai-execution-coordinator");
        if (defect == "mixed-service-identity")
        {
            extensions["serviceClientId"] = "service-client-alpha";
        }
        else if (defect == "missing-verified-origin")
        {
            _ = extensions.Remove(EventStoreGatewayVerifiedOrigin.ExtensionKey);
        }

        extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(
            operation, BoundTenant, conversation, commandType, payload, CorrelationId, actor, "ai-execution-coordinator", null);
        CommandEnvelope envelope = new(
            operation,
            BoundTenant,
            "chatbot",
            conversation,
            commandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload),
            CorrelationId,
            null,
            defect == "different-actor" ? "actor-other" : actor,
            extensions);
        marker.IsValid(envelope).ShouldBeTrue();
        ChatBotDomainServiceAdmissionStage stage = new(pipeline, identities, marker, new(accessor));

        Hexalith.EventStore.DomainService.DomainServiceAdmissionResult result = await stage.EvaluateAsync(
            new(new DomainServiceRequest(envelope, null)), TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>()
            .ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        (await statuses.TryGetAsync(BoundTenant, operation, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    /// <summary>Replaying a historical outcome normalizes only the returned wire copy without mutating the stored receipt.</summary>
    [Fact]
    public async Task HistoricalReplayNormalizationShouldNotMutateStoredReceipt()
    {
        RecordingDispatcher dispatcher = new();
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "allowed-resource"));
        DateTimeOffset nonUtcAcceptedAt = new(2026, 10, 6, 10, 30, 0, TimeSpan.FromHours(2));
        Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse stored = new()
        {
            CommandId = submission.Request.CommandId,
            CorrelationId = submission.CorrelationId,
            OperationId = string.Empty,
            TaskId = "   ",
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
            AcceptedAt = nonUtcAcceptedAt,
            ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted,
            RetryEligible = false,
            PriorOutcome = null,
        };
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new StoredReceiptReplayingIdempotencyStore(stored));

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeTrue();
        result.Accepted.ShouldNotBeNull();
        ReferenceEquals(result.Accepted, stored).ShouldBeFalse();
        result.Accepted.OperationId.ShouldBe(stored.CommandId);
        result.Accepted.TaskId.ShouldBeNull();
        result.Accepted.AcceptedAt.ShouldBe(nonUtcAcceptedAt.ToUniversalTime());
        result.Accepted.AcceptedAt.Offset.ShouldBe(TimeSpan.Zero);
        result.Accepted.PriorOutcome.ShouldNotBeNull();
        result.Accepted.PriorOutcome.OperationId.ShouldBe(stored.CommandId);
        result.Accepted.PriorOutcome.TaskId.ShouldBeNull();
        stored.OperationId.ShouldBeEmpty();
        stored.TaskId.ShouldBe("   ");
        stored.AcceptedAt.ShouldBe(nonUtcAcceptedAt);
        stored.AcceptedAt.Offset.ShouldBe(TimeSpan.FromHours(2));
        stored.PriorOutcome.ShouldBeNull();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    private sealed class StoredReceiptReplayingIdempotencyStore(
        Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse stored) : IIdempotencyStore
    {
        public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            CoarseIdempotencyMetadata metadata = CoarseIdempotencyMetadata.UnsafeCreateForTesting(
                "command-execution", "stored-replay", "equivalent", DateTimeOffset.MaxValue);
            context.SetIdempotency(metadata);
            return ValueTask.FromResult(CoarseIdempotencyDecision.ReplayPriorOutcome(metadata, stored));
        }

        public ValueTask RecordOutcomeAsync(
            CoarseIdempotencyMetadata metadata,
            Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse outcome,
            CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
