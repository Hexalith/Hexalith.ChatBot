using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.AiProvider;
using Hexalith.ChatBot.Server.Adapters.Conversations;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Outbound;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Server.Tests.Authentication;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Governance.Policy;
using Hexalith.ChatBot.Server.Tests.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using ContractApproveCommandCapabilityDisable = Hexalith.ChatBot.Contracts.Commands.ApproveCommandCapabilityDisable;
using ContractApproveMailboxSourceDisable = Hexalith.ChatBot.Contracts.Commands.ApproveMailboxSourceDisable;
using ContractApproveMailboxSourceQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveMailboxSourceQuarantine;
using ContractCommandCapabilityControlState = Hexalith.ChatBot.Contracts.Enums.CommandCapabilityControlState;
using ContractMailboxSourceControlState = Hexalith.ChatBot.Contracts.Enums.MailboxSourceControlState;
using ContractApproveAiActorQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveAiActorQuarantine;
using ContractAiActorControlState = Hexalith.ChatBot.Contracts.Enums.AiActorControlState;
using ContractApproveServiceClientDisable = Hexalith.ChatBot.Contracts.Commands.ApproveServiceClientDisable;
using ContractApproveServiceClientQuarantine = Hexalith.ChatBot.Contracts.Commands.ApproveServiceClientQuarantine;
using ContractServiceClientControlState = Hexalith.ChatBot.Contracts.Enums.ServiceClientControlState;
using ContractSubmitAiActorRateLimit = Hexalith.ChatBot.Contracts.Commands.SubmitAiActorRateLimit;
using ContractSubmitAiActorQuarantine = Hexalith.ChatBot.Contracts.Commands.SubmitAiActorQuarantine;
using ContractSubmitCommandCapabilityDisable = Hexalith.ChatBot.Contracts.Commands.SubmitCommandCapabilityDisable;
using ContractSubmitCommandCapabilityRateLimit = Hexalith.ChatBot.Contracts.Commands.SubmitCommandCapabilityRateLimit;
using ContractSubmitOutboundChannelRateLimit = Hexalith.ChatBot.Contracts.Commands.SubmitOutboundChannelRateLimit;
using ContractSubmitServiceClientDisable = Hexalith.ChatBot.Contracts.Commands.SubmitServiceClientDisable;
using ContractSubmitServiceClientQuarantine = Hexalith.ChatBot.Contracts.Commands.SubmitServiceClientQuarantine;
using ContractSubmitMailboxSourceQuarantine = Hexalith.ChatBot.Contracts.Commands.SubmitMailboxSourceQuarantine;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayAdmissionApiE2ETests
{
    [Theory]
    [InlineData("/api/v1/projects/protected-project-sentinel/conversation", "project-conversation")]
    [InlineData("/api/v1/projects/protected-project-sentinel/task-intents/protected-intent-sentinel", "task-intent-review")]
    public async Task TenantDeniedProjectReadsRecordInternalReasonWithoutReadingResourceMetadata(string route, string queryType)
    {
        var clock = new SystemClock();
        var owners = new RestrictedReceiptAuthorityProvider(clock, null);
        var attempts = new RecordingAttemptSink();
        using WebApplicationFactory<Program> factory = GatewayFactory("", new RecordingDispatcher(), new RecordingAuditWriter())
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<IChatBotAttemptSink>(attempts);
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owners);
            }));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, body);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.Operation.ShouldBe(queryType);
        attempt.Decision.ShouldBe(ChatBotAttemptKind.RestrictedReadDenied);
        attempt.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMissing);
        attempt.Scope.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.OperationId.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        owners.Requests.ShouldBeEmpty();
        foreach (string protectedValue in new[] { "protected-project-sentinel", "protected-intent-sentinel" })
        {
            JsonSerializer.Serialize(attempt).ShouldNotContain(protectedValue);
            body.ShouldNotContain(protectedValue);
        }
    }

    [Theory]
    [InlineData(true, true, HttpStatusCode.OK)]
    [InlineData(true, false, HttpStatusCode.ServiceUnavailable)]
    [InlineData(false, true, HttpStatusCode.Forbidden)]
    [InlineData(false, false, HttpStatusCode.Forbidden)]
    public async Task RestrictedQueueSummaryRequiresSeparateAttemptBeforeAnyRead(bool authorized, bool sinkAvailable, HttpStatusCode expected)
    {
        const string tenant = "tenant-alpha";
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAttemptSink attempts = new(sinkAvailable);
        RestrictedReadScopeProbe reads = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(tenant, dispatcher, audit,
            additionalClaims: authorized ? [new(ParticipantAuthorizationStage.TenantRoleClaim, AdminRoles.TenantAdmin)] : [])
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<IChatBotAttemptSink>(attempts);
                services.AddSingleton<IAuthoritativeEventStreamReader>(reads);
            }));
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/api/v1/admin/review-queues/pending-approval/summary",
            TestContext.Current.CancellationToken);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(expected, body);
        body.ShouldNotContain("protected-attempt-backend-sentinel");
        if (authorized && sinkAvailable)
        {
            reads.Reads.ShouldHaveSingleItem().TenantId.ShouldBe(tenant);
        }
        else
        {
            reads.Reads.ShouldBeEmpty();
        }
        if (sinkAvailable)
        {
            ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
            attempt.Decision.ShouldBe(authorized ? ChatBotAttemptKind.RestrictedReadRequested : ChatBotAttemptKind.RestrictedReadDenied);
            attempt.Scope.ShouldBe(authorized ? "queue:pending-approval" : ChatBotAttemptRecorder.Unavailable);
            attempt.ReasonCode.ShouldBe(authorized ? "queue_summary_read" : ChatBotAuthorizationReasonCodes.AuthorizationDenied);
            attempt.PolicyReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        }
        else
        {
            attempts.Records.ShouldBeEmpty();
        }
        dispatcher.DispatchCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("equivalent", HttpStatusCode.Accepted)]
    [InlineData("changed-revision", HttpStatusCode.Conflict)]
    [InlineData("retry-changed-revision", HttpStatusCode.Conflict)]
    [InlineData("changed-authority", HttpStatusCode.Conflict)]
    [InlineData("changed-origin", HttpStatusCode.Conflict)]
    [InlineData("nonterminal-outcome", HttpStatusCode.ServiceUnavailable)]
    [InlineData("changed-authorized-target", HttpStatusCode.Conflict)]
    [InlineData("forbidden-submitted", HttpStatusCode.Forbidden)]
    [InlineData("forbidden-stored", HttpStatusCode.ServiceUnavailable)]
    [InlineData("foreign-receipt", HttpStatusCode.ServiceUnavailable)]
    [InlineData("same-tenant-other-actor", HttpStatusCode.ServiceUnavailable)]
    [InlineData("absent", HttpStatusCode.ServiceUnavailable)]
    [InlineData("outage", HttpStatusCode.ServiceUnavailable)]
    [InlineData("unbound-negative-control", HttpStatusCode.BadRequest)]
    public async Task VerifiedOwnerReceiptResolvesBeforeFreshAdmissionWithoutWrites(string scenario, HttpStatusCode expected)
    {
        const string tenant = "tenant-alpha";
        const string actor = "actor-alpha";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string originalNote = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string changedNote = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        const string originalCorrelation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        const string retryCorrelation = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        bool retry = scenario == "retry-changed-revision";
        string name = retry ? nameof(RequestFailedWorkflowRetry) : nameof(RecordGovernedNote);
        CancellationToken token = TestContext.Current.CancellationToken;
        SystemClock clock = new();
        ClaimsPrincipal identity = RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
            [new("sub", actor), new("eventstore:tenant", tenant), new(ParticipantAuthorizationStage.ActorTypeClaim, "human")], "test")));
        ChatBotRequestContext originalActor = new(actor, tenant, "human", null, ChatBotSurfaceOrigin.Api, identity);
        ChatBotRequestAuthorizer authorizer = RegressionAuthorityFixture.Authorizer(clock);
        IChatBotCommand command = retry
            ? new RequestFailedWorkflowRetry(operation, originalNote, "message-intake", "graph_throttled", 7, null)
            : new RecordGovernedNote(originalNote);
        ChatBotAuthorityDecision authority = await authorizer.AuthorizeAsync(originalActor, name, false, command, token);
        ChatBotAuthorityPrincipal principal = authority.Principal.ShouldNotBeNull();
        var originalSubmission = new ChatBotCommandSubmission(identity, new()
        {
            CommandId = operation,
            CommandType = name,
            Command = command,
            Concurrency = new() { ExpectedRevision = 7 },
        }, originalCorrelation, null, ChatBotSurfaceOrigin.Api);
        var originalContext = new ChatBotGatewayContext(originalSubmission, new(actor, principal, "human", null, originalActor),
            new(tenant), AuthorityEvidenceReferences: authority.EvidenceReferences);
        var receipt = new ChatBotCommittedReceipt(scenario == "foreign-receipt" ? "foreign-tenant-sentinel" : tenant,
            scenario == "same-tenant-other-actor" ? "other-actor-receipt-sentinel" : actor,
            name, principal.ReceiptScope, ChatBotReceiptFingerprint.Create(originalContext), 8, new()
            {
                CommandId = operation,
                OperationId = operation,
                CorrelationId = originalCorrelation,
                AcceptedAt = clock.UtcNow.AddSeconds(-1),
                LifecycleState = scenario == "nonterminal-outcome" ? Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed
                    : Hexalith.ChatBot.Client.Generated.LifecycleState.Associated,
                ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted,
            });
        var receipts = new SyntheticCommittedReceiptReader(scenario == "absent" ? null : receipt, scenario != "outage");
        var owners = new RestrictedReceiptAuthorityProvider(clock, scenario switch
        {
            "forbidden-stored" => originalNote,
            "forbidden-submitted" => changedNote,
            _ => null,
        }, scenario == "changed-authority");
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore identities = new(clock);
        InMemoryOperationStatusStore statuses = new();
        InMemoryAuditReplayIntentQueue replay = new();
        // The same otherwise authorized request would get a contract failure from fresh revision validation.
        SyntheticAdmissionEvidenceSource freshSource = new();
        freshSource.ProfileEvidence = new(tenant, actor, name, operation, ChatBotAdmissionProfile.CommandExecution,
            99, null, new Dictionary<string, string>(), clock.UtcNow.AddSeconds(-1), clock.UtcNow.AddMinutes(1));
        SyntheticObservedAtomicAdmissionValidator fresh = new(new ChatBotAdmissionEvidenceValidator(freshSource, clock));
        using WebApplicationFactory<Program> factory = GatewayFactory(tenant, dispatcher, audit, replay, operationStatusStore: statuses,
            idempotencyStore: identities, admissionEvidence: fresh)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                if (scenario != "unbound-negative-control")
                {
                    services.AddSingleton<IChatBotCommittedReceiptReader>(receipts);
                }
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owners);
            }));
        using HttpClient client = factory.CreateClient();
        // A same-tenant receipt for another actor stays invisible even when its fingerprint would produce a conflict.
        string note = scenario is "changed-authorized-target" or "forbidden-submitted" or "forbidden-stored" or "same-tenant-other-actor"
            or "absent" or "outage" or "unbound-negative-control" ? changedNote : originalNote;
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", retryCorrelation);
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            commandId = operation, commandType = name, command = retry ? (object)command : new { noteId = note }, requestSchemaVersion = "v1",
            origin = scenario == "changed-origin" ? "ui" : "api",
            concurrency = new { expectedRevision = scenario is "changed-revision" or "retry-changed-revision" ? 8 : 7 },
        }, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.SendAsync(request, token);
        string body = await response.Content.ReadAsStringAsync(token);
        response.StatusCode.ShouldBe(expected, body);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement json = document.RootElement;
        if (expected == HttpStatusCode.Accepted)
        {
            json.GetProperty("commandId").GetString().ShouldBe(operation);
            json.GetProperty("operationId").GetString().ShouldBe(operation);
            json.GetProperty("correlationId").GetString().ShouldBe(originalCorrelation);
            json.GetProperty("priorOutcome").GetProperty("correlationId").GetString().ShouldBe(originalCorrelation);
            response.Headers.GetValues("X-Correlation-Id").ShouldBe([originalCorrelation]);
            json.TryGetProperty("revision", out _).ShouldBeFalse();
        }
        else
        {
            json.TryGetProperty("priorOutcome", out _).ShouldBeFalse();
            body.ShouldNotContain(originalCorrelation);
            body.ShouldNotContain(operation);
            if (expected == HttpStatusCode.Conflict)
            {
                json.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.IdempotencyConflict);
                json.GetProperty("code").GetString().ShouldBe(retry
                    ? ChatBotMessageCodes.IdempotencyConflictRetry : ChatBotMessageCodes.IdempotencyConflictCommandExecution);
            }
            if (expected == HttpStatusCode.ServiceUnavailable)
            {
                json.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.CanonicalExecutionUnavailable);
                json.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
                json.GetProperty("retryable").GetBoolean().ShouldBeFalse();
            }
        }
        if (scenario == "unbound-negative-control")
        {
            json.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
            fresh.OperationCalls.ShouldBe(1);
            fresh.OperationFailure.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        }
        else
        {
            fresh.OperationCalls.ShouldBe(0);
        }
        if (scenario is "forbidden-submitted" or "unbound-negative-control") { receipts.Reads.ShouldBeEmpty(); }
        else { receipts.Reads.ShouldHaveSingleItem().ShouldBe((tenant, actor, operation)); }
        owners.Requests.ShouldAllBe(scope => scope.TenantId == tenant);
        body.ShouldNotContain(originalNote);
        body.ShouldNotContain(changedNote);
        body.ShouldNotContain("foreign-tenant-sentinel");
        body.ShouldNotContain("other-actor-receipt-sentinel");
        body.ShouldNotContain("protected-receipt-sentinel");
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        (await statuses.TryGetAsync(tenant, operation, token)).ShouldBeNull();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("noncanonical-operation")]
    [InlineData("01arz3ndektsv4rrffq69g5fay")]
    public async Task BoundReceiptReaderRequiresACanonicalLifetimeUlid(string id)
    {
        var receipts = new SyntheticCommittedReceiptReader(null);
        var dispatcher = new RecordingDispatcher();
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, new RecordingAuditWriter())
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotCommittedReceiptReader>(receipts)));
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        var principal = RegressionAuthorityFixture.Principal(TrustedAuthorityFixture.Principal());
        var submission = new ChatBotCommandSubmission(principal,
            new() { CommandId = id, CommandType = nameof(RecordGovernedNote), Command = new RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAV") },
            "01ARZ3NDEKTSV4RRFFQ69G5FAW", null);

        ChatBotGatewayResult result = await scope.ServiceProvider.GetRequiredService<CommandGateway>()
            .SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        receipts.Reads.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Fact]
    public async Task AuthorityLapseBeforeCommittedReceiptReadRecordsTheBoundDenialWithoutReading()
    {
        const string tenant = "tenant-alpha";
        const string actor = "actor-alpha";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        var clock = new TrustedAuthorityClock();
        var owners = new SyntheticOwnerAuthorityProvider(clock)
        {
            Transform = evidence => evidence with { ExpiresAt = clock.UtcNow.AddSeconds(1) },
        };
        IAuthorizationStage authorization = TrustedAuthorityBoundaryProxy.Create<IAuthorizationStage>(
            new PassThroughAuthorizationStage(), _ => clock.UtcNow += TimeSpan.FromSeconds(2));
        var receipts = new SyntheticCommittedReceiptReader(null);
        var dispatcher = new RecordingDispatcher();
        var audit = new RecordingAuditWriter();
        var counter = new BoundaryAuthorizationFailureCounter();
        var attempts = new RecordingAttemptSink();
        var identities = new InMemoryCoarseIdempotencyStore(clock);
        using WebApplicationFactory<Program> factory = GatewayFactory(tenant, dispatcher, audit, idempotencyStore: identities)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<ISystemClock>(clock);
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owners);
                services.AddSingleton(authorization);
                services.AddSingleton<IChatBotCommittedReceiptReader>(receipts);
                services.AddSingleton<IAuthorizationFailureCounter>(counter);
                services.AddSingleton<IChatBotAttemptSink>(attempts);
            }));
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        var submission = new ChatBotCommandSubmission(TrustedAuthorityFixture.Principal(),
            new() { CommandId = operation, CommandType = nameof(RecordGovernedNote), Command = new RecordGovernedNote(operation) },
            correlation, null);

        ChatBotGatewayResult result = await scope.ServiceProvider.GetRequiredService<CommandGateway>()
            .SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        audit.AuthorizationFailures.ShouldHaveSingleItem().ShouldBe(new(tenant, actor, nameof(RecordGovernedNote),
            ChatBotAuthorizationReasonCodes.AuthorizationDenied, correlation, null, "api"));
        counter.Tenants.ShouldBe([tenant]);
        ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.AuthorizationDenial);
        attempt.OperationId.ShouldBe(operation);
        attempt.TenantId.ShouldBe(tenant);
        attempt.ActorId.ShouldBe(actor);
        receipts.Reads.ShouldBeEmpty();
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeniedDecisionAttemptsRecordStableOperationAndOnlyOwnerAuthorizedSlot(bool ownerSlotMatches)
    {
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string ownerSlot = "private-owner-slot";
        const string forgedSlot = "arbitrary-caller-slot-sentinel";
        const string payloadSentinel = "outbound-draft-body-sentinel";
        const string name = nameof(DecideOutboundApproval);
        var attemptSink = new RecordingAttemptSink();
        var dispatcher = new RecordingDispatcher();
        var audit = new RecordingAuditWriter();
        var identities = new InMemoryCoarseIdempotencyStore(new SystemClock());
        var source = new SyntheticAdmissionEvidenceSource();
        source.ProfileEvidence = new("tenant-alpha", "actor-alpha", name, operation, ChatBotAdmissionProfile.HumanEffect,
            2, null, ChatBotCommandAdmissionCatalog.RequiredStagesForCommand(name).ToDictionary(stage => stage, _ => "owner-evidence"),
            source.UtcNow.AddSeconds(-1), source.UtcNow.AddMinutes(1), AuthorizedDecisionSlotId: ownerSlot);
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, audit,
            idempotencyStore: identities, projectOwners: ["project-001"],
            lifecycleTransitionGuard: new FixedLifecycleTransitionGuard(
                LifecycleTransitionValidation.Invalid(new LifecycleTransitionDefinition("Received", "Associated"))),
            admissionEvidence: new ChatBotAdmissionEvidenceValidator(source, source))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<IChatBotAttemptSink>(attemptSink);
                services.AddSingleton<IApprovalGate, PassThroughApprovalGate>();
            }));
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            commandId = operation,
            commandType = name,
            requestSchemaVersion = "v1",
            command = OutboundApprovalDecisionCommand() with { ApprovedContent = new("Metadata title", payloadSentinel, "text/plain") },
            concurrency = new { expectedRevision = 2, decisionSlotId = ownerSlotMatches ? ownerSlot : forgedSlot },
        }, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.InvalidLifecycleTransition);
        ChatBotAttemptRecord attempt = attemptSink.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.InvalidTransition);
        attempt.OperationId.ShouldBe(operation);
        if (ownerSlotMatches)
        {
            attempt.DecisionSlotReference.ShouldMatch("^decision-slot:[0-9a-f]{64}$");
        }
        else
        {
            attempt.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        }

        string persisted = JsonSerializer.Serialize(attempt);
        foreach (string sentinel in new[] { ownerSlot, forgedSlot, payloadSentinel })
        {
            persisted.ShouldNotContain(sentinel);
            body.ShouldNotContain(sentinel);
        }
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    /// <summary>Contains a determinate synthetic-qualified read request routed by the real approval gate without creating any proposal or execution.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommandGatewayApi_ShouldRecordBlockedAiForPolicyDisallowanceOrUnresolvedSnapshot(bool policyAvailable)
    {
        RecordingAttemptSink attempts = new();
        RecordingDispatcher dispatcher = new();
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAiAssistanceProvider provider = new();
        RecordingAuditWriter audit = new();
        InMemoryAuditReplayIntentQueue replay = new();
        InMemoryOperatorAlertSink alerts = new();
        InMemoryOperationStatusStore statuses = new();
        InMemoryCoarseIdempotencyStore identities = new(new SystemClock());
        SyntheticAdmissionEvidenceSource syntheticSource = new();
        syntheticSource.ProfileEvidence = new("tenant-alpha", "actor-alpha", nameof(ExecuteLowRiskAIAssistance), "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            Hexalith.ChatBot.Server.Gateway.Admission.ChatBotAdmissionProfile.AiRead, 8, null, new Dictionary<string, string>(),
            syntheticSource.UtcNow.AddSeconds(-1), syntheticSource.UtcNow.AddMinutes(1),
            Policy: new("tenant-alpha", 99, "unrelated-profile-policy-sentinel", true, "read-only", [], true, true));
        SyntheticObservedAtomicAdmissionValidator evidence = new(new Hexalith.ChatBot.Server.Gateway.Admission.ChatBotAdmissionEvidenceValidator(syntheticSource, syntheticSource));
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, audit, replay, alerts, statuses, identities,
            projectOwners: ["project-001"], admissionEvidence: evidence)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<IRiskClassifier, Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier>();
                services.AddSingleton<IApprovalGate, AiActionApprovalGate>();
                services.AddSingleton<IAiActionPolicyEvaluator, DefaultAiActionPolicyEvaluator>();
                services.AddSingleton<ITenantAiPolicySnapshotProvider>(policyAvailable
                    ? new FixedTenantAiPolicySnapshotProvider(lowRiskAllowed: false)
                    : new UnavailableTenantAiPolicySnapshotProvider());
                services.AddSingleton<IChatBotAttemptSink>(attempts);
                services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                services.AddSingleton<IAiAssistanceProvider>(provider);
            }));
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = LowRiskAiExecutionSubmissionRequest();

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(policyAvailable ? HttpStatusCode.Conflict : HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(
            policyAvailable ? ChatBotProblemTypes.ApprovalRequired : ChatBotProblemTypes.CommandNotAllowlisted);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(
            policyAvailable ? ChatBotMessageCodes.ApprovalRequired : ChatBotMessageCodes.RefusalBlockedAction);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.BlockedAi);
        attempt.ReasonCode.ShouldBe(policyAvailable ? "low_risk_policy_false" : ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        attempt.PolicyReference.ShouldBe(policyAvailable ? "policy-snap-001:1" : ChatBotAttemptRecorder.Unavailable);
        JsonSerializer.Serialize(attempt).ShouldNotContain("unrelated-profile-policy-sentinel");
        evidence.OperationCalls.ShouldBe(1);
        evidence.OperationFailure.ShouldBeNull();
        evidence.ClassificationCalls.ShouldBe(1);
        evidence.ClassificationFailure.ShouldBeNull();
        evidence.ProfileCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        identities.RecordCount.ShouldBe(0);
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        eventStore.Submitted.ShouldBeEmpty();
        provider.ExecuteCount.ShouldBe(0);
        (await statuses.TryGetAsync("tenant-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAY", TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData("valid-matching", "policy-snap-001:7")]
    [InlineData("mismatched", ChatBotAttemptRecorder.Unavailable)]
    [InlineData("stale", ChatBotAttemptRecorder.Unavailable)]
    [InlineData("foreign-tenant", ChatBotAttemptRecorder.Unavailable)]
    [InlineData("clr-command", "policy-snap-001:7")]
    public async Task NonApprovalAiRefusalRecordsOnlyTheExactCurrentPolicyReference(string scenario, string expectedReference)
    {
        const string tenant = "tenant-alpha";
        const string actor = "actor-alpha";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string name = nameof(ExecuteLowRiskAIAssistance);
        CancellationToken token = TestContext.Current.CancellationToken;
        var attempts = new RecordingAttemptSink();
        var dispatcher = new RecordingDispatcher();
        var audit = new RecordingAuditWriter();
        var source = new SyntheticAdmissionEvidenceSource();
        var identities = new InMemoryCoarseIdempotencyStore(source);
        var statuses = new InMemoryOperationStatusStore();
        // Omit required profile stages to force a post-approval, non-mutating refusal in every row.
        source.ProfileEvidence = new(tenant, actor, name, operation, ChatBotAdmissionProfile.AiRead, 8, null,
            new Dictionary<string, string>(), source.UtcNow.AddSeconds(-1), source.UtcNow.AddMinutes(1),
            Policy: new(scenario == "foreign-tenant" ? "foreign-policy-tenant-sentinel" : tenant, 7,
                scenario == "mismatched" ? "other-policy-id-sentinel" : "policy-snap-001",
                true, "read-only", ["summarize-visible-context"], true, scenario != "stale"));
        var evidence = new SyntheticObservedAtomicAdmissionValidator(new ChatBotAdmissionEvidenceValidator(source, source));
        using WebApplicationFactory<Program> factory = GatewayFactory(tenant, dispatcher, audit,
            operationStatusStore: statuses, idempotencyStore: identities, projectOwners: ["project-001"], admissionEvidence: evidence)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton<IRiskClassifier, SyntheticLegacyRiskClassifier>();
                services.AddSingleton<IApprovalGate, PassThroughApprovalGate>();
                services.AddSingleton<IChatBotAttemptSink>(attempts);
            }));

        if (scenario == "clr-command")
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            ClaimsPrincipal principal = TrustedAuthorityFixture.Principal();
            principal.AddIdentity(new ClaimsIdentity([new(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001")], "synthetic-project-owner"));
            RegressionAuthorityFixture.SetEvidence(principal);
            var submission = new ChatBotCommandSubmission(principal,
                new() { CommandId = operation, CommandType = name, Command = LowRiskAiExecutionCommand() },
                "01ARZ3NDEKTSV4RRFFQ69G5FAW", null, ChatBotSurfaceOrigin.Ui);
            ChatBotGatewayResult result = await scope.ServiceProvider.GetRequiredService<CommandGateway>().SubmitAsync(submission, token);
            result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            evidence.OperationContext.ShouldNotBeNull().Submission.Request.Command.ShouldBeOfType<ExecuteLowRiskAIAssistance>();
        }
        else
        {
            using HttpClient client = factory.CreateClient();
            using HttpRequestMessage request = LowRiskAiExecutionSubmissionRequest();
            using HttpResponseMessage response = await client.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
            using JsonDocument problem = JsonDocument.Parse(body);
            problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            body.ShouldNotContain("policy-snap-001");
            body.ShouldNotContain("other-policy-id-sentinel");
            body.ShouldNotContain("foreign-policy-tenant-sentinel");
        }

        ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.BlockedAi);
        attempt.ReasonCode.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        attempt.OperationId.ShouldBe(operation);
        attempt.PolicyReference.ShouldBe(expectedReference);
        JsonSerializer.Serialize(attempt).ShouldNotContain("other-policy-id-sentinel");
        JsonSerializer.Serialize(attempt).ShouldNotContain("foreign-policy-tenant-sentinel");
        evidence.OperationFailure.ShouldBeNull();
        evidence.ClassificationFailure.ShouldBeNull();
        evidence.ProfileCalls.ShouldBe(1);
        evidence.AtomicCalls.ShouldBe(0);
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        (await statuses.TryGetAsync(tenant, operation, token)).ShouldBeNull();
    }

    private static void AssertReplayBody(string firstBody, string replayBody)
    {
        using JsonDocument first = JsonDocument.Parse(firstBody);
        using JsonDocument replay = JsonDocument.Parse(replayBody);
        foreach (JsonProperty property in first.RootElement.EnumerateObject())
        {
            replay.RootElement.GetProperty(property.Name).GetRawText().ShouldBe(property.Value.GetRawText());
        }

        replay.RootElement.GetProperty("priorOutcome").GetRawText().ShouldBe(first.RootElement.GetRawText());
    }

    [Fact]
    public async Task BrowserAcceptanceEvidenceCannotCommitAnUnguardedHttpMutation()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryAuditReplayIntentQueue replay = new();
        InMemoryOperatorAlertSink alerts = new();
        InMemoryOperationStatusStore statuses = new();
        InMemoryCoarseIdempotencyStore identities = new(new SystemClock());
        RecordingEventStoreGatewayClient eventStore = new();
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, audit, replay, alerts, statuses,
            identities, admissionEvidence: new Hexalith.ChatBot.Server.Acceptance.Story132AcceptanceAdmissionEvidenceValidator())
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IEventStoreGatewayClient>(eventStore)));
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = CommandSubmissionRequest("tenant-alpha", "synthetic-resource");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.CanonicalExecutionUnavailable);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("synthetic-resource", Case.Insensitive);
        identities.Records.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        eventStore.Submitted.ShouldBeEmpty();
        (await statuses.TryGetAsync("tenant-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAY", TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalConcurrencyHttpRequestShouldFailClosedBeforeReservationAuditOrDispatch(bool withConcurrency)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        SyntheticObservedAtomicAdmissionValidator evidence = new(new Hexalith.ChatBot.Server.Gateway.Admission.ChatBotAdmissionEvidenceValidator());
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, audit, idempotencyStore: idempotency, admissionEvidence: evidence);
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = CommandSubmissionRequest("tenant-alpha", "resource");
        if (withConcurrency)
        {
            using HttpContent originalContent = request.Content!;
            // Build the guarded body structurally, so the guard cannot be lost to a formatting-sensitive text edit.
            System.Text.Json.Nodes.JsonObject body = System.Text.Json.Nodes.JsonNode.Parse(
                await originalContent.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
            body["concurrency"] = new System.Text.Json.Nodes.JsonObject { ["expectedRevision"] = 7, ["decisionSlotId"] = "decision:alpha" };
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        // The guard parsed at the HTTP boundary is exactly the one admission evaluates.
        evidence.OperationCalls.ShouldBe(1);
        Hexalith.ChatBot.Client.Generated.CommandOperationConcurrency? observed = evidence.OperationContext.ShouldNotBeNull().Submission.Request.Concurrency;
        if (withConcurrency)
        {
            observed.ShouldNotBeNull().ExpectedRevision.ShouldBe(7);
            observed.DecisionSlotId.ShouldBe("decision:alpha");
        }
        else
        {
            observed.ShouldBeNull();
        }
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.CanonicalExecutionUnavailable);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("clientAction").GetString().ShouldBe("none");
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"expectedRevision\":-1}")]
    [InlineData("{\"expectedRevision\":\"0\"}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":null}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\"decision slot\"}")]
    [InlineData("{\"expectedRevision\":0,\"syntheticEnabled\":true}")]
    [InlineData("{\"expectedRevision\":0,\"\\uD800\":false}")]
    [InlineData("{\"expectedRevision\":0,\"\\uDC00\":false}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\"\\uD800\"}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\"\\uDC00\"}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\" decision:alpha \"}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\"decision:alpha\\n\"}")]
    public async Task MalformedConcurrencyGuardShouldReturnTypedContractFailureWithoutAdmissionEffects(string guard)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        InMemoryOperationStatusStore statuses = new();
        SyntheticObservedAtomicAdmissionValidator evidence = new(new Hexalith.ChatBot.Server.Gateway.Admission.ChatBotAdmissionEvidenceValidator());
        using WebApplicationFactory<Program> factory = GatewayFactory("tenant-alpha", dispatcher, audit, operationStatusStore: statuses,
            idempotencyStore: idempotency, admissionEvidence: evidence);
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = CommandSubmissionRequest("tenant-alpha", "resource");
        request.Headers.Remove("X-Correlation-Id").ShouldBeTrue();
        using HttpContent originalContent = request.Content!;
        string body = await originalContent.ReadAsStringAsync(TestContext.Current.CancellationToken);
        // Keep malformed escapes in the request so the hosted adapter handles their decoding.
        request.Content = new StringContent(body.TrimEnd()[..^1] + ",\"concurrency\":" + guard + "}", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        string responseBody = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(responseBody);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.ValidationFailure);
        problem.RootElement.GetProperty("clientAction").GetString().ShouldBe("correct-request");
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        problem.RootElement.GetProperty("correlationId").GetString().ShouldBe(commandId);
        response.Headers.GetValues("X-Correlation-Id").Single().ShouldBe(commandId);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        responseBody.ShouldNotContain("decision slot");
        responseBody.ShouldNotContain("syntheticEnabled");
        evidence.OperationCalls.ShouldBe(0);
        evidence.AtomicCalls.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        (await statuses.TryGetAsync("tenant-alpha", commandId, TestContext.Current.CancellationToken)).ShouldBeNull();
        string taskId = request.Headers.GetValues("X-Hexalith-Task-Id").Single();
        (await statuses.TryGetAsync("tenant-alpha", taskId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FBZ")]
    [InlineData("not-an-intake-ulid")]
    public async Task CommandGatewayApiRejectsCallerParticipantEvidenceBeforeDirectoryOrStateAccess(string intakeId)
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingParticipantDirectory directory = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        InMemoryOperationStatusStore statuses = new();
        using WebApplicationFactory<Program> factory = ParticipantResolutionGatewayFactory(
            "tenant-alpha", eventStore, auditWriter, directory, idempotencyStore)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IOperationStatusStore>(statuses)));
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = ParticipantResolutionSubmissionRequest(intakeId);
        CancellationToken token = TestContext.Current.CancellationToken;
        using HttpResponseMessage response = await client.SendAsync(request, token);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(token);
        body.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        body.ShouldNotContain("sender@example.test");
        body.ShouldNotContain("Sender Raw");
        directory.Lookups.ShouldBeEmpty();
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.Records.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        auditWriter.Envelopes.ShouldBeEmpty();
        (await statuses.TryGetAsync("tenant-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAY", token)).ShouldBeNull();
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldScoreMailboxAssociationBeforeEventStoreSubmission()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingAiAssistanceProvider ai = new();
        SyntheticOwnerAuthorityProvider owner = new(new SystemClock())
        {
            Transform = evidence => evidence with { EvidenceId = evidence.Request.ResourceId },
        };
        AssociationDeterministicSignal signal = AssociationSignal("project-001", 0.9);
        AssociationDeterministicSignal foreign = signal with { ProjectId = "tenant-beta:other-project", Weight = double.NaN };
        AssociationDeterministicSignal unrequested = signal with { ProjectId = "project-002", EvidenceFingerprint = "unrequested-fingerprint" };
        RecordingProjectDirectory directory = new(request => new ProjectDirectoryAssociationResult(
            true,
            [
                new("project-001", "Roadmap", [signal, unrequested, foreign, ..request.Signals, ..request.Signals]),
                new(foreign.ProjectId, "Foreign Project", [foreign]),
                new(unrequested.ProjectId, "Unrequested Project", [unrequested]),
            ], [
                new(unrequested.ProjectId, AssociationExclusionState.Stale, AssociationReasonCode.AuthorizationEvidenceUnavailable,
                    unrequested.EvidenceReference, unrequested.EvidenceFingerprint),
            ]));
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = AssociationScoringGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            directory,
            idempotencyStore,
            ai: ai,
            owner: owner);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AssociationScoringSubmissionRequest(signal, forgeResult: true), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        ai.ExecuteCount.ShouldBe(0);
        directory.Request.ShouldNotBeNull();
        directory.Request.TenantId.ShouldBe("tenant-alpha");
        directory.Request.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        directory.Request.SourceConversationId.ShouldBe("conversation-001");
        directory.Request.SourceThreadId.ShouldBe("thread-001");

        SubmitCommandRequest submitted = eventStore.Submitted.ShouldHaveSingleItem();
        submitted.Tenant.ShouldBe("tenant-alpha");
        submitted.Domain.ShouldBe("chatbot");
        submitted.AggregateId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAB");
        submitted.CommandType.ShouldBe(nameof(ScoreMailboxMessageAssociation));
        submitted.Extensions.ShouldNotBeNull();
        submitted.Extensions["surfaceOrigin"].ShouldBe("mailbox");

        JsonElement payload = submitted.Payload;
        payload.TryGetProperty("Result", out JsonElement result).ShouldBeTrue();
        result.GetProperty("Outcome").GetString().ShouldBe("auto-associated");
        result.GetProperty("ThresholdBand").GetString().ShouldBe("auto");
        result.GetProperty("ConfidenceScore").GetDouble().ShouldBe(0.9);
        result.GetProperty("CorrelationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        payload.GetProperty("DeterministicSignals").EnumerateArray().ShouldHaveSingleItem().GetProperty("ProjectId").GetString().ShouldBe("project-001");
        payload.GetProperty("Exclusions").EnumerateArray().ShouldBeEmpty();
        payload.GetRawText().ShouldNotContain("unrequested-fingerprint");
        payload.GetRawText().ShouldNotContain("tenant-beta");
        payload.GetRawText().ShouldNotContain("forged-routing");
        result.GetProperty("KernelVersion").GetString().ShouldBe("association-deterministic.kernel.m0.v3");
        result.GetProperty("RedactionState").GetString().ShouldBe("metadata_only");
        payload.GetProperty("ThresholdPolicy").GetProperty("PolicyVersion").GetString().ShouldBe("association-thresholds.m0.default.v1");

        JsonElement candidate = payload.GetProperty("Candidates").EnumerateArray().ShouldHaveSingleItem();
        candidate.GetProperty("ProjectId").GetString().ShouldBe("project-001");
        candidate.GetProperty("Rank").GetInt32().ShouldBe(1);
        candidate.GetProperty("RequiredEvidenceComplete").GetBoolean().ShouldBeTrue();
        string trustedFingerprint = directory.Request.Signals.ShouldHaveSingleItem().EvidenceFingerprint;
        trustedFingerprint.ShouldNotBe(signal.EvidenceFingerprint);
        candidate.GetProperty("EvidenceRefs").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("EvidenceFingerprint").GetString().ShouldBe(trustedFingerprint);
        payload.TryGetProperty("result", out _).ShouldBeFalse();

        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == nameof(ScoreMailboxMessageAssociation));
        auditWriter.Envelopes.SelectMany(static envelope => envelope.SourceEvidenceRefs)
            .ShouldNotContain(static evidence => evidence.Contains("forged-", StringComparison.Ordinal));
        owner.Requests.Where(static request => request.Owner == "Projects").Select(request => request.ResourceId)
            .ShouldBe([signal.ProjectId, signal.ProjectId]);
        owner.Requests.Count(request => request.ResourceId == "01ARZ3NDEKTSV4RRFFQ69G5FAY").ShouldBe(2);
        var associated = ReduceAssociation(submitted).ShouldBeOfType<MailboxEmailAssociatedToProject>();
        associated.RoutingAudit.ShouldNotBeNull().OperationId.ShouldBe(submitted.MessageId);
        associated.RoutingAudit.ActorId.ShouldBe(submitted.Extensions["actorId"]);
        associated.RoutingAudit.Origin.ShouldBe("mailbox");
        associated.RoutingAudit.CaptureVersion.ShouldBe(2);
        auditWriter.Envelopes.Last().PolicySnapshotId.ShouldBe(associated.ThresholdPolicyVersion);
        auditWriter.Envelopes.Last().SourceEvidenceRefs.ShouldContain($"score:{associated.RoutingAudit.ScoreDigest}");
        owner.Requests.ShouldNotContain(static request => request.ResourceId.StartsWith("forged-", StringComparison.Ordinal));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(
            CoarseIdempotencyOperationClass.AssociationScoring.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("Roadmap", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldSubmitSourceBoundRuleEvidenceWithNoCallerNominations()
    {
        const string tenant = "tenant-alpha";
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var eventStore = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var audit = new RecordingAuditWriter();
        var attempts = new RecordingAttemptSink();
        var directory = new RecordingProjectDirectory(request =>
        {
            owner.Transform = evidence => evidence with { EvidenceId = evidence.Request.ResourceId, Version = "refreshed-v2" };
            return new(true, [new ProjectAssociationCandidateEvidence("project-001", "Roadmap", request.Signals)], []);
        });
        var rule = new MailboxRoutingRule("rule-1", MailboxRoutingRuleKind.SourceContext, "intake", "project-001", 10, "route");
        TenantPolicyChangeSet values = new([.. TenantPolicySchema.DefaultM0Values.Select(value =>
            value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules ? value with { AssociationRulesValue = [rule] } : value)]);
        AssociationPolicyResolution policy = AssociationPolicyFixture.Create(tenant, "rule-policy", DateTimeOffset.UtcNow.AddMinutes(-1),
            values, [new(rule.RoutingRuleId, "controlled-mailbox-001", "intake")]);
        using WebApplicationFactory<Program> factory = AssociationScoringGatewayFactory(tenant, eventStore,
            audit, directory, new InMemoryCoarseIdempotencyStore(new SystemClock()), owner: owner, associationPolicy: policy)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(
            AssociationScoringSubmissionRequest(null), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        directory.Request.ShouldNotBeNull().Signals.ShouldHaveSingleItem().SignalClass.ShouldBe(AssociationSignalClass.MailboxRoutingRule);
        JsonElement payload = eventStore.Submitted.ShouldHaveSingleItem().Payload;
        payload.GetProperty("Result").GetProperty("Outcome").GetString().ShouldBe("auto-associated");
        payload.GetProperty("ThresholdPolicy").GetProperty("PolicyVersion").GetString().ShouldBe("rule-policy");

        var completed = eventStore.AssociationEvents.Single().ShouldBeOfType<MailboxEmailAssociatedToProject>();
        var receipt = ScoringReceipt(factory.Services, completed);
        var canonical = factory.Services.GetRequiredService<IChatBotAdmissionEvidenceValidator>()
            .ShouldBeOfType<SyntheticAssociationAdmissionValidator>().Admitted.ShouldNotBeNull().AdmissionEnvelope.ShouldNotBeNull();
        foreach (var envelope in new[] { canonical, audit.Envelopes.Last() })
        {
            envelope.SourceEvidenceRefs.ShouldContain($"ChatBot:{completed.IntakeId}:refreshed-v2");
            envelope.SourceEvidenceRefs.ShouldContain($"Projects:{completed.ProjectId}:refreshed-v2");
        }
        owner.Transform = static evidence => evidence;
        receipt.AuthorityScope.ShouldContain(item => item.ResourceId == completed.IntakeId);
        receipt.AuthorityScope.ShouldContain(item => item.ResourceId == completed.ProjectId);
        await ReplayAsync(receipt, HttpStatusCode.Accepted);
        foreach (string target in new[] { completed.IntakeId, completed.ProjectId })
        {
            await ReplayAsync(receipt with { AuthorityScope = [.. receipt.AuthorityScope.Where(item => item.ResourceId != target)] },
                HttpStatusCode.ServiceUnavailable);
            owner.Allows = grant => grant.ResourceId != target;
            await ReplayAsync(receipt, HttpStatusCode.ServiceUnavailable);
            owner.Allows = static _ => true;
        }

        // No receipt reader is registered on the original host. Omitted revision still means zero.
        owner.Allows = grant => grant.ResourceId != completed.IntakeId;
        foreach (long? revision in new long?[] { null, 1 })
        {
            using var stale = await client.SendAsync(AssociationScoringSubmissionRequest(null, initialRevision: revision),
                TestContext.Current.CancellationToken);
            stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            var conflict = attempts.Records.Last();
            conflict.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationStaleEvidence);
            conflict.EvidenceReferences.ShouldContain($"expected-revision:{revision ?? 0}");
            conflict.EvidenceReferences.ShouldContain("revision:1");
        }
        eventStore.Submitted.Count.ShouldBe(1);

        async Task ReplayAsync(ChatBotCommittedReceipt stored, HttpStatusCode expected)
        {
            using var bound = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotCommittedReceiptReader>(new SyntheticCommittedReceiptReader(stored))));
            using var replayClient = bound.CreateClient();
            using var duplicate = await replayClient.SendAsync(AssociationScoringSubmissionRequest(null), TestContext.Current.CancellationToken).ConfigureAwait(true);
            duplicate.StatusCode.ShouldBe(expected, await duplicate.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        }
    }

    private static ChatBotCommittedReceipt ScoringReceipt(IServiceProvider services, MailboxEmailAssociatedToProject completed)
    {
        var admitted = services.GetRequiredService<IChatBotAdmissionEvidenceValidator>()
            .ShouldBeOfType<SyntheticAssociationAdmissionValidator>().Admitted.ShouldNotBeNull();
        var principal = admitted.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
        var audit = completed.RoutingAudit.ShouldNotBeNull();
        return new ChatBotCommittedReceipt(completed.TenantId, audit.ActorId, nameof(ScoreMailboxMessageAssociation),
            principal.ScoringReceiptScope.ShouldNotBeNull(), ChatBotReceiptFingerprint.Create(admitted), completed.SourceVersion, new()
            {
                CommandId = audit.DeliveryId,
                OperationId = audit.DeliveryId,
                CorrelationId = completed.CorrelationId,
                AcceptedAt = completed.DetectedAt,
                LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Associated,
                ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted,
            }, audit.ScoringScopeDigest);
    }

    [Fact]
    public async Task AssociationRevisionRefreshTimeoutRequiresIndependentPendingAdmission()
    {
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var directory = new RecordingProjectDirectory(request => new(true,
            [new("project-001", "Roadmap", request.Signals)], []));
        int proofs = 0;
        var validator = new SyntheticAssociationAdmissionValidator(() => { proofs++; return store.AssociationEvents.Count; })
        {
            DelayAutomaticRefresh = true,
        };
        using var factory = AssociationScoringGatewayFactory("tenant-alpha", store, new RecordingAuditWriter(), directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)));
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal("project-001", 0.9)),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        proofs.ShouldBe(2);
        var pending = store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        pending.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        pending.RoutingAudit.ShouldNotBeNull().Pending.ShouldBeTrue();
        pending.RoutingAudit.OperationId.ShouldBe(store.Submitted.Single().MessageId);
        pending.RoutingAudit.Reason.ShouldBe(AssociationRoutingAudit.PendingReason);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommandGatewayApi_ShouldPersistSourceLinkedReviewWhenAssociationAuthorizationEvidenceIsUnavailable(bool delay, bool delayRefresh)
    {
        RecordingEventStoreGatewayClient eventStore = new(persistAssociation: true);
        RecordingAiAssistanceProvider ai = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryAssociationProjectionStore projections = new();
        var attempts = new RecordingAttemptSink();
        AssociationDeterministicSignal signal = AssociationSignal("project-001", 0.9);
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable(
            [
                new AssociationExclusion(
                    "suppressed",
                    AssociationExclusionState.Unavailable,
                    AssociationReasonCode.AuthorizationEvidenceUnavailable,
                    "suppressed",
                    "suppressed"),
            ]), delay, delayRefresh);
        using WebApplicationFactory<Program> factory = AssociationScoringGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()),
            ai: ai,
            projections: projections)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AssociationScoringSubmissionRequest(signal), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        SubmitCommandRequest submitted = eventStore.Submitted.ShouldHaveSingleItem();
        JsonElement payload = submitted.Payload;
        payload.GetProperty("Candidates").EnumerateArray().ShouldBeEmpty();
        payload.GetProperty("Exclusions").EnumerateArray().ShouldBeEmpty();
        payload.GetProperty("DeterministicSignals").EnumerateArray().ShouldBeEmpty();
        ai.ExecuteCount.ShouldBe(0);
        directory.LookupToken.IsCancellationRequested.ShouldBe(delay);

        JsonElement result = payload.GetProperty("Result");
        result.GetProperty("Outcome").GetString().ShouldBe("failed-closed");
        result.GetProperty("ThresholdBand").GetString().ShouldBe("fail-closed");
        result.GetProperty("ConfidenceScore").GetDouble().ShouldBe(0.0);
        result.GetProperty("ReasonCodes").EnumerateArray().ShouldHaveSingleItem().GetString()
            .ShouldBe("authorization-evidence-unavailable");

        var persisted = eventStore.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
        persisted.RoutingAudit.ShouldNotBeNull().Pending.ShouldBe(delay);
        persisted.RoutingAudit.OperationId.ShouldBe(submitted.MessageId);
        auditWriter.Envelopes.Last().SourceEvidenceRefs.ShouldContain($"routing-reason:{persisted.RoutingAudit.Reason}");
        auditWriter.Envelopes.Last().Outcome.ShouldBe("proposed");
        auditWriter.Envelopes.Last().SourceEvidenceRefs.ShouldContain(delay ? "intended-routing:pending-review" : "intended-routing:NeedsReview");
        persisted.RoutingAudit.StateTransition.ShouldBe("Received->NeedsReview");
        GovernedOperationState replay = new();
        replay.Apply(persisted);
        replay.AssociationLifecycleState.ShouldBe(LifecycleState.NeedsReview);
        replay.AssociationDecisionSource.ShouldNotBeNull().IntakeId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        replay.CurrentAssociationProjectId.ShouldBeNull();

        ProjectionEventDto record = new(AssociationProjectionTranslator.FailedClosedEventType,
            JsonSerializer.SerializeToUtf8Bytes(persisted, JsonSerializerOptions.Web), "json", persisted.SourceVersion,
            persisted.DetectedAt, persisted.CorrelationId, submitted.MessageId);
        ProjectionRequest projectionRequest = new(submitted.Tenant, submitted.Domain, submitted.AggregateId, [record]);
        PublishedAssociationEvent published = ChatBotProjectionPayload
            .TryCreatePublishedEvent<PublishedAssociationEvent>(projectionRequest, record).ShouldNotBeNull();
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull();
        CancellationToken token = TestContext.Current.CancellationToken;
        using IServiceScope scope = factory.Services.CreateScope();
        var source = scope.ServiceProvider.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(submitted.AggregateId, record);
        var projects = new InMemoryProjectConversationProjectionStore();
        var projection = new AssociationProjectionHandler(projections, new SystemClock(), projects);
        await projection.HandleAsync(notification, token);
        AssociationCandidateView view = (await projections.GetAsync(submitted.Tenant, submitted.AggregateId, token)).ShouldNotBeNull();
        view.ReasonCodes.ShouldBe([AssociationReasonCode.AuthorizationEvidenceUnavailable]);
        ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view with { ReasonCodes = null }, persisted.CorrelationId)
            .ReasonCodes.ShouldBe([AssociationReasonCode.NoAuthorizedCandidate]);

        using HttpResponseMessage routing = await client.GetAsync($"/api/v1/associations/{submitted.AggregateId}/routing-status", token);
        string routingBody = await routing.Content.ReadAsStringAsync(token);
        routing.StatusCode.ShouldBe(HttpStatusCode.OK, routingBody);
        AssociationRoutingStatus status = JsonSerializer.Deserialize<AssociationRoutingStatus>(routingBody, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.ReasonCodes.ShouldBe([AssociationReasonCode.AuthorizationEvidenceUnavailable]);
        status.AssociationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAB");
        status.IntakeId.ShouldBe(persisted.IntakeId);
        status.OperationId.ShouldBe(submitted.MessageId);
        status.ScoringPending.ShouldBe(delay);
        status.ResponsibleOwnerRole.ShouldNotBeNullOrWhiteSpace();
        status.SafeNextAction.ShouldNotBeNullOrWhiteSpace();
        if (delay)
        {
            status.RoutingReason.ShouldBe(AssociationRoutingAudit.PendingReason);
            view.ResponsibleOwnerRole.ShouldBe(status.ResponsibleOwnerRole);
            view.SafeNextAction.ShouldBe(status.SafeNextAction);
        }
        status.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        status.NextActionReasonCodes.ShouldBe([ChatBotMessageCodes.AssociationContextUnavailable]);
        ChatBotMessageCatalog.Resolve(status.NextActionReasonCodes[0]).NextAction.ShouldBe(ChatBotMessageNextActions.RetryLater);

        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);

        string acceptedBody = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        acceptedBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        acceptedBody.ShouldNotContain("project-001", Case.Insensitive);
        acceptedBody.ShouldNotContain("Secret Project", Case.Insensitive);

        (await projects.ReadPageAsync(submitted.Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
        if (delay)
        {
            using var later = await client.SendAsync(AssociationScoringSubmissionRequest(signal, pendingOperationId: submitted.MessageId), token);
            later.StatusCode.ShouldBe(HttpStatusCode.Accepted, await later.Content.ReadAsStringAsync(token));
            eventStore.AssociationEvents.Count.ShouldBe(2);
            var completed = eventStore.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociatedToProject>();
            auditWriter.Envelopes.Last().StateTransition.ShouldBe("Received->Proposed");
            completed.RoutingAudit!.StateTransition.ShouldBe("NeedsReview->Associated");
            auditWriter.Envelopes.Last().SourceEvidenceRefs.ShouldContain($"scoring-operation:{submitted.MessageId}");
            completed.RoutingAudit!.OperationId.ShouldBe(submitted.MessageId);
            completed.CorrelationId.ShouldBe(persisted.CorrelationId);
            completed.SourceVersion.ShouldBe(2);
            ProjectionEventDto resolved = new(AssociationProjectionTranslator.AutoAssociatedEventType,
                JsonSerializer.SerializeToUtf8Bytes(completed, JsonSerializerOptions.Web), "json", 2, completed.DetectedAt,
                completed.CorrelationId, completed.RoutingAudit.DeliveryId);
            var outcome = AssociationProjectionTranslator.TryCreateNotification(
                ChatBotProjectionPayload.TryCreatePublishedEvent<PublishedAssociationEvent>(projectionRequest, resolved)).ShouldNotBeNull();
            await projection.HandleAsync(outcome, token);
            (await projection.HandleAsync(notification, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
            var final = (await projections.GetAsync(submitted.Tenant, submitted.AggregateId, token)).ShouldNotBeNull();
            final.ScoringPending.ShouldBeFalse();
            final.OperationId.ShouldBe(status.OperationId);
            final.ProjectId.ShouldBe("project-001");
            (await projects.ReadPageAsync(submitted.Tenant, "project-001", null, 10, token)).Items.ShouldNotBeEmpty();
            // The bound receipt path replays the original delivery before fresh revision validation.
            var receipt = ScoringReceipt(scope.ServiceProvider, completed);
            using var bound = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotCommittedReceiptReader>(new SyntheticCommittedReceiptReader(receipt))));
            using var replayClient = bound.CreateClient();
            using var duplicate = await replayClient.SendAsync(AssociationScoringSubmissionRequest(signal, pendingOperationId: submitted.MessageId), token);
            duplicate.StatusCode.ShouldBe(HttpStatusCode.Accepted, await duplicate.Content.ReadAsStringAsync(token));

            // Without a verified receipt, the same old revision must never execute again.
            using var stale = await client.SendAsync(AssociationScoringSubmissionRequest(signal, pendingOperationId: submitted.MessageId), token);
            stale.StatusCode.ShouldBe(HttpStatusCode.Conflict, await stale.Content.ReadAsStringAsync(token));
            var attempt = attempts.Records.Single(item => item.ReasonCode == ChatBotMessageCodes.AssociationStaleEvidence);
            attempt.EvidenceReferences.ShouldContain("expected-revision:1");
            attempt.EvidenceReferences.ShouldContain("revision:2");
            attempt.EvidenceReferences.ShouldContain("state:unavailable");
            (await projections.GetAsync(submitted.Tenant, submitted.AggregateId, token)).ShouldBe(final);
            eventStore.Submitted.Count.ShouldBe(2);
            eventStore.AssociationEvents.Count.ShouldBe(2);
        }
    }

    private const string DecisionSchema = "chatbot.association-decision-command.v1";
    private const string ReviewId = "01ARZ3NDEKTSV4RRFFQ69G5FAB";
    private const string ReviewIntake = "01ARZ3NDEKTSV4RRFFQ69G5FAY";

    private static HttpRequestMessage DecisionRequest(IChatBotCommand decision, string id, bool worker = false)
        => new(HttpMethod.Post, "/api/v1/commands")
        {
            Content = JsonContent.Create(new { commandId = id, commandType = decision.GetType().Name,
                origin = worker ? "worker" : "ui", command = (object)decision, requestSchemaVersion = "v1" }),
        };

    /// <summary>A reviewer with access to this intake cannot invoke the worker transition, even by claiming a worker origin.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationMarkDeniesHumanBeforeReservingReceivedItem(bool claimWorkerOrigin)
    {
        const string tenant = "tenant-alpha";
        var token = TestContext.Current.CancellationToken;
        var capture = MailboxAssociationContextFold.Normalize(tenant, ReviewIntake, MailboxAssociationProjectionTests.Events()[1]);
        var mark = new MarkEmailAssociationNeedsReview(ReviewId, ReviewIntake, AssociationDecisionKind.NeedsReview,
            null, capture.CaptureDigest, capture.SourceVersion, DecisionSchema)
        {
            ExpectedRevision = 0,
            DecisionSlotId = AssociationDecisionSlot.ForRound(ReviewId, 0),
        };
        var store = new RecordingEventStoreGatewayClient(true);
        var reservations = new InMemoryCoarseIdempotencyStore(new SystemClock());
        var attempts = new RecordingAttemptSink();
        using var factory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using var client = factory.CreateClient();
        using var request = DecisionRequest(mark, "01ARZ3NDEKTSV4RRFFQ69G5FA1", claimWorkerOrigin);
        using var response = await client.SendAsync(request, token);
        string body = await response.Content.ReadAsStringAsync(token);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, body);
        body.ShouldNotContain(capture.CaptureDigest);
        store.Submitted.ShouldBeEmpty();
        store.AssociationEvents.ShouldBeEmpty();
        reservations.RecordCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(true, "duplicate", "current")]
    [InlineData(true, "duplicate", "missing")]
    [InlineData(true, "duplicate", "changed")]
    [InlineData(true, "duplicate", "other-tenant")]
    [InlineData(true, "declared-exclusion", "current")]
    [InlineData(true, "declared-exclusion", "missing")]
    [InlineData(true, "declared-exclusion", "changed")]
    [InlineData(true, "declared-exclusion", "other-tenant")]
    [InlineData(false, "duplicate", "current")]
    [InlineData(false, "duplicate", "missing")]
    [InlineData(false, "duplicate", "changed")]
    [InlineData(false, "duplicate", "other-tenant")]
    [InlineData(false, "declared-exclusion", "current")]
    [InlineData(false, "declared-exclusion", "missing")]
    [InlineData(false, "declared-exclusion", "changed")]
    [InlineData(false, "declared-exclusion", "other-tenant")]
    public async Task AssociationSkipRequiresIndependentProofForEitherTrigger(bool worker, string reason, string proof)
    {
        const string tenant = "tenant-alpha";
        var token = TestContext.Current.CancellationToken;
        var capture = MailboxAssociationContextFold.Normalize(tenant, ReviewIntake, MailboxAssociationProjectionTests.Events()[1]);
        var skip = new SkipEmailAssociation(ReviewId, ReviewIntake, capture.CaptureDigest, capture.SourceVersion,
            DecisionSchema, AssociationDecisionSlot.ForRound(ReviewId, 0), 0, reason, "proof-001");
        var store = new RecordingEventStoreGatewayClient(true);
        var reservations = new InMemoryCoarseIdempotencyStore(new SystemClock());
        var validator = new SyntheticAssociationAdmissionValidator(() => 0)
        {
            DecisionProof = proof == "missing" ? new Dictionary<string, string>() : new Dictionary<string, string>
            {
                [$"skip-{skip.Reason}"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = proof == "other-tenant" ? "tenant-beta" : tenant, skip.AssociationId, skip.IntakeId, skip.Reason, skip.EvidenceReference,
                    CaptureDigest = proof == "changed" ? "old" : capture.CaptureDigest,
                }),
            },
        };
        using var factory = AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new RecordingProjectDirectory(_ => new(true, [], [])), reservations, owner: new SyntheticOwnerAuthorityProvider(new SystemClock()),
            workerOperation: worker ? nameof(SkipEmailAssociation) : null)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAdmissionEvidenceValidator>(validator).AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using var client = factory.CreateClient();
        using var result = await client.SendAsync(DecisionRequest(skip, "01ARZ3NDEKTSV4RRFFQ69G5FAD", worker), token);
        result.StatusCode.ShouldBe(proof == "current" ? HttpStatusCode.Accepted : HttpStatusCode.Conflict,
            await result.Content.ReadAsStringAsync(token));
        if (proof != "current")
        {
            store.AssociationEvents.ShouldBeEmpty();
            reservations.RecordCount.ShouldBe(0);
            return;
        }
        var skipped = store.AssociationEvents.Single().ShouldBeOfType<MailboxEmailAssociationSkipped>();
        validator.Admitted!.AdmissionEnvelope!.SourceEvidenceRefs.ShouldContain("decision-kind:Skip");
        skipped.DecisionAudit!.SkipProof.ShouldBe(skip.EvidenceReference);
        skipped.DecisionAudit.Reason.ShouldBe(skip.Reason);
        skipped.DecisionAudit.CaptureDigest.ShouldBe(capture.CaptureDigest);
        skipped.CandidateProjectIds.ShouldBeEmpty();
        skipped.SuccessorAssociationId.ShouldNotBeNull().ShouldBe(skipped.DecisionAudit.SuccessorAssociationId);
        skipped.SuccessorAssociationId.ShouldNotBe(ReviewId);
    }

    [Theory]
    [InlineData("current")]
    [InlineData("ineligible")]
    [InlineData("changed-owner")]
    [InlineData("changed-evidence")]
    public async Task AssociationReviewRequiresEligibleOwnerAndRefreshesAnEmptySetOnResume(string scenario)
    {
        const string tenant = "tenant-alpha";
        var token = TestContext.Current.CancellationToken;
        var capture = MailboxAssociationContextFold.Normalize(tenant, ReviewIntake, MailboxAssociationProjectionTests.Events()[1]);
        var store = new RecordingEventStoreGatewayClient(true);
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var reservations = new InMemoryCoarseIdempotencyStore(clock);
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var directory = new RecordingProjectDirectory(request => scenario == "changed-evidence"
            ? new(false, [], []) : new(true, [], [], ConversationAmbiguous: true));
        var validator = new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count)
        {
            Clock = clock,
            DecisionProof = scenario == "ineligible" ? new Dictionary<string, string>() : new Dictionary<string, string>
            {
                ["defer-owner"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = tenant, AssociationId = ReviewId, IntakeId = ReviewIntake,
                    OwnerId = scenario == "changed-owner" ? "other" : "actor-alpha",
                }),
            },
        };
        WebApplicationFactory<Program> Factory(bool worker) => AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(),
            directory, reservations, owner: owner, workerOperation: worker ? nameof(MarkEmailAssociationNeedsReview) : null)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<ISystemClock>(clock)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator).AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using var workerHost = Factory(true);
        using var worker = workerHost.CreateClient();
        var mark = new MarkEmailAssociationNeedsReview(ReviewId, ReviewIntake, AssociationDecisionKind.NeedsReview,
            null, capture.CaptureDigest, capture.SourceVersion, DecisionSchema)
            { ExpectedRevision = 0, DecisionSlotId = AssociationDecisionSlot.ForRound(ReviewId, 0) };
        using var marked = await worker.SendAsync(DecisionRequest(mark, "01ARZ3NDEKTSV4RRFFQ69G5FA1", true), token);
        marked.StatusCode.ShouldBe(HttpStatusCode.Accepted, await marked.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Single().ShouldBeOfType<MailboxEmailAssociationMarkedNeedsReview>();

        using var host = Factory(false);
        using var client = host.CreateClient();
        var source = host.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        async Task Submit(IChatBotCommand command, string delivery, HttpStatusCode expected = HttpStatusCode.Accepted)
        {
            source.SetAssociationEvent(ReviewId, store.Stream[0], [.. store.Stream.Skip(1)]);
            using var response = await client.SendAsync(DecisionRequest(command, delivery), token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(token).ConfigureAwait(true));
        }

        const string deferId = "01ARZ3NDEKTSV4RRFFQ69G5FA2";
        var defer = new DeferEmailProjectAssociation(ReviewId, ReviewIntake, AssociationDecisionKind.Defer,
            "Review later", capture.CaptureDigest, 1, DecisionSchema)
        {
            ExpectedRevision = 1, DecisionSlotId = AssociationDecisionSlot.ForRound(ReviewId, 1),
            OwnerId = "actor-alpha", Reason = "waiting", RevisitAt = clock.UtcNow.AddSeconds(1),
        };
        bool denied = scenario is "ineligible" or "changed-owner";
        await Submit(defer, deferId, denied ? HttpStatusCode.Conflict : HttpStatusCode.Accepted);
        if (denied)
        {
            store.AssociationEvents.Count.ShouldBe(1);
            reservations.RecordCount.ShouldBe(1);
            return;
        }
        store.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociationDeferred>();
        store.AssociationEvents[2].ShouldBeOfType<MailboxAssociationAnnotated>().EnvelopeId.ShouldBe(deferId);
        clock.UtcNow = clock.UtcNow.AddSeconds(2);
        var resume = new ResumeEmailAssociationReview(ReviewId, ReviewIntake, capture.CaptureDigest, 3, DecisionSchema,
            AssociationDecisionSlot.ForRound(ReviewId, 3), 3);
        await Submit(resume, "01ARZ3NDEKTSV4RRFFQ69G5FA3", scenario == "changed-evidence" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Accepted);
        directory.Request.ShouldNotBeNull().Signals.ShouldBeEmpty();
        if (scenario == "changed-evidence")
        {
            store.AssociationEvents.Count.ShouldBe(3);
            return;
        }
        store.AssociationEvents[3].ShouldBeOfType<MailboxEmailAssociationResumed>();
        await Submit(new RejectEmailProjectAssociation(ReviewId, ReviewIntake, AssociationDecisionKind.Reject,
            null, capture.CaptureDigest, 4, DecisionSchema)
            { ExpectedRevision = 4, DecisionSlotId = AssociationDecisionSlot.ForRound(ReviewId, 4), Reason = "no-match" },
            "01ARZ3NDEKTSV4RRFFQ69G5FA4");
        store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationRejected>();
        await Submit(new AddWorkflowResolutionAnnotation(ReviewId, ReviewIntake, deferId, "note-123",
            AssociationDecisionSlot.ForRound(ReviewId, 5), 5, DecisionSchema), "01ARZ3NDEKTSV4RRFFQ69G5FA5");
        store.AssociationEvents.Last().ShouldBeOfType<MailboxAssociationAnnotated>().EnvelopeId.ShouldBe(deferId);
        validator.Admitted!.AdmissionEnvelope!.SourceEvidenceRefs.ShouldContain($"annotation-target:{deferId}");
        validator.Admitted.AdmissionEnvelope.SourceEvidenceRefs.ShouldContain("note-reference:note-123");
    }

    [Theory]
    [InlineData("current")]
    [InlineData("changed")]
    [InlineData("atomic-refusal")]
    [InlineData("profile-refusal")]
    [InlineData("inline-note")]
    [InlineData("interrupted-note")]
    [InlineData("legacy")]
    [InlineData("legacy-changed-policy")]
    [InlineData("post-acceptance-expiry")]
    [InlineData("missing-kind")]
    [InlineData("ambiguity-changed")]
    [InlineData("wrong-slot")]
    [InlineData("stale")]
    [InlineData("invalid-note")]
    [InlineData("rule-thread-conflict")]
    [InlineData("corrected-annotation")]
    [InlineData("stale-authorized-slot")]
    [InlineData("directory-outage")]
    [InlineData("revoked")]
    [InlineData("stale-revision")]
    [InlineData("sink-outage")]
    [InlineData("reject-drift")]
    [InlineData("defer-resume")]
    [InlineData("resume-changed")]
    public async Task AssociationConfirmationRequiresCurrentOwnerEvidenceAndReplaysOnlyTheSelectedProject(string scenario)
    {
        const string tenant = "tenant-alpha";
        const string project = "project-002";
        const string alternative = "project-001";
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAD";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var ingestion = new RecordingDecisionIngestion();
        var durable = new CommandGatewayTests.FakeCoarseIdempotencyStateClient();
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true)
        {
            OnAccepted = request =>
            {
                if (scenario == "interrupted-note" && request.CommandType == nameof(AssociateEmailToProject))
                {
                    durable.ThrowOutcomeWrites = 100;
                }
                if (scenario == "post-acceptance-expiry" && request.CommandType == nameof(AssociateEmailToProject))
                {
                    clock.UtcNow += TimeSpan.FromMinutes(6);
                }
            },
        };
        var validator = new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count)
        {
            Clock = clock,
            DecisionProof = new Dictionary<string, string>
            {
                ["defer-owner"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = tenant, AssociationId = ReviewId, IntakeId = ReviewIntake, OwnerId = "actor-alpha",
                }),
            },
            AuthorizedSlot = scenario == "stale-authorized-slot" ? AssociationDecisionSlot.ForRound(ReviewId, 2) : null,
            RefuseFinalAudit = scenario == "atomic-refusal", RefuseFinalProfile = scenario == "profile-refusal",
        };
        var attempts = new RecordingAttemptSink(scenario != "sink-outage");
        var audit = new RecordingAuditWriter();
        var directory = new RecordingProjectDirectory(request =>
            scenario == "directory-outage" && store.AssociationEvents.Count > 0 ? new(false, [], []) :
            scenario is "changed" or "reject-drift" && store.AssociationEvents.Count > 0 ||
            scenario == "resume-changed" && store.AssociationEvents.Count == 2
                ? new(true, [], [])
                : new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId).Select(group =>
                    new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))], [],
                    ConversationAmbiguous: scenario is not ("ambiguity-changed" or "rule-thread-conflict") || store.AssociationEvents.Count == 0,
                    OwnerConversationAmbiguous: scenario == "rule-thread-conflict" ? false : null));
        var reservations = new InMemoryCoarseIdempotencyStore(new SystemClock());
        var views = new InMemoryAssociationProjectionStore();
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory,
            scenario == "interrupted-note" ? new DaprCoarseIdempotencyStore(durable, clock) : reservations,
            projections: views, owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock).AddSingleton<IIngestionBindingCoordinator>(ingestion)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)));
        using HttpClient client = factory.CreateClient();
        using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9),
            alternative: AssociationSignal(alternative, 0.9)), token);
        routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        scored.Candidates.Count.ShouldBe(2);
        scored.Candidates[1].ProjectId.ShouldBe(project);
        int projectChecks = 0;
        owner.Allows = request => scenario is "reject-drift" or "defer-resume" or "resume-changed" ||
            request.ResourceId != alternative && (scenario != "revoked" || request.ResourceId != project || ++projectChecks == 1);
        if (scenario is "legacy" or "legacy-changed-policy")
        {
            scored = scored with { Thresholds = null };
            if (scenario == "legacy-changed-policy")
            {
                scored = scored with { RoutingAudit = scored.RoutingAudit! with { PolicyDigest = new string('a', 64) } };
            }
        }
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        var routed = new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId);
        source.SetAssociationEvent(scored.AssociationId, routed);
        if (scenario is "legacy" or "legacy-changed-policy")
        {
            store.ReplayHistoricalScore(routed);
        }

        string slot = Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(scored.AssociationId, 1);
        var command = new AssociateEmailToProject(scored.AssociationId, scored.IntakeId, project, AssociationDecisionKind.Associate,
            scenario switch { "invalid-note" => "Bearer secret", "inline-note" or "interrupted-note" => "Verified destination", _ => null },
            scenario is "stale" or "sink-outage" ? "old-hash" : scored.Candidates[1].EvidenceRefs.Single().EvidenceFingerprint,
            1, "chatbot.association-decision-command.v1") { ExpectedRevision = 1, DecisionSlotId = scenario == "wrong-slot" ? delivery : slot };
        if (scenario is "reject-drift" or "defer-resume" or "resume-changed")
        {
            IChatBotCommand disposition = scenario == "reject-drift"
                ? new RejectEmailProjectAssociation(scored.AssociationId, scored.IntakeId, AssociationDecisionKind.Reject,
                    null, command.CandidateEvidenceFingerprint, 1, DecisionSchema) { ExpectedRevision = 1, DecisionSlotId = slot, Reason = "no-match" }
                : new DeferEmailProjectAssociation(scored.AssociationId, scored.IntakeId, AssociationDecisionKind.Defer,
                    null, command.CandidateEvidenceFingerprint, 1, DecisionSchema)
                    { ExpectedRevision = 1, DecisionSlotId = slot, Reason = "waiting", OwnerId = "actor-alpha", RevisitAt = clock.UtcNow.AddSeconds(5) };
            using var decision = await client.SendAsync(DecisionRequest(disposition, delivery), token);
            decision.StatusCode.ShouldBe(HttpStatusCode.Accepted, await decision.Content.ReadAsStringAsync(token));
            if (scenario == "reject-drift")
            {
                var rejected = store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationRejected>();
                rejected.Candidates!.Count.ShouldBe(2);
                rejected.EvidenceRefs.ShouldBe(rejected.Candidates.SelectMany(candidate => candidate.EvidenceRefs));
                rejected.EvidenceRefs.Count.ShouldBe(2);
                rejected.EvidenceRefs.ShouldAllBe(reference => reference.FreshnessState == "unavailable");
                rejected.EvidenceRefs.Select(reference => reference.EvidenceFingerprint)
                    .ShouldBe(scored.Candidates.SelectMany(candidate => candidate.EvidenceRefs).Select(reference => reference.EvidenceFingerprint));
                rejected.Candidates.Select(candidate => candidate.ConfidenceScore)
                    .ShouldBe(scored.Candidates.Select(candidate => candidate.ConfidenceScore));
                return;
            }

            store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationDeferred>().Candidates!.Count.ShouldBe(2);
            source.SetAssociationEvent(scored.AssociationId, routed, store.Stream[1]);
            clock.UtcNow += TimeSpan.FromSeconds(6);
            var resume = new ResumeEmailAssociationReview(scored.AssociationId, scored.IntakeId, command.CandidateEvidenceFingerprint,
                2, DecisionSchema, AssociationDecisionSlot.ForRound(scored.AssociationId, 2), 2);
            var prior = store.AssociationEvents.ToArray();
            int reserved = reservations.RecordCount;
            using var resumed = await client.SendAsync(DecisionRequest(resume, "01ARZ3NDEKTSV4RRFFQ69G5FAE"), token);
            if (scenario == "resume-changed")
            {
                // Story 2.13 Note 2 (Story 2.8 F5): resuming after candidate snapshot drift rescores the
                // immutable source against current candidates instead of deadlocking while preserving the prior deferral.
                resumed.StatusCode.ShouldBe(HttpStatusCode.Accepted, await resumed.Content.ReadAsStringAsync(token));
                MailboxEmailAssociationResumed rescoredResume = store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationResumed>();
                rescoredResume.RescoredOnResume.ShouldBeTrue();
                rescoredResume.Candidates.ShouldNotBeNull().ShouldBeEmpty();
                store.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociationDeferred>();
                audit.Envelopes.Last().SourceEvidenceRefs.ShouldContain("decision-kind:Resume");
                audit.Envelopes.Last().SourceEvidenceRefs.ShouldContain("rescored-on-resume:true");
                return;
            }
            resumed.StatusCode.ShouldBe(HttpStatusCode.Accepted, await resumed.Content.ReadAsStringAsync(token));
            store.AssociationEvents.Last().ShouldBeOfType<MailboxEmailAssociationResumed>().Candidates!.Count.ShouldBe(2);
            audit.Envelopes.Last().SourceEvidenceRefs.ShouldContain("decision-kind:Resume");
            return;
        }

        if (scenario is "stale-revision" or "stale-authorized-slot")
        {
            command = command with { ExpectedRevision = 2, SourceVersion = 2, DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 2) };
        }
        using var request = DecisionRequest(command, delivery);
        if (scenario == "missing-kind")
        {
            var json = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
            json["command"]!.AsObject().Remove("decisionKind").ShouldBeTrue();
            request.Content = JsonContent.Create(json);
        }
        using var response = await client.SendAsync(request, token);
        string body = await response.Content.ReadAsStringAsync(token);
        if (scenario == "interrupted-note")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
            var interrupted = durable.IdentityRecords.Single(item => item.CommandId == delivery);
            interrupted.PriorOutcome.ShouldBeNull();
            var prepared = interrupted.DomainReservation!.PreparedOutcome.ShouldNotBeNull();
            interrupted.DomainReservation.SdkSubmissionAccepted.ShouldBeTrue();
            store.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociationConfirmed>();
            var note = store.AssociationEvents[2].ShouldBeOfType<MailboxAssociationAnnotated>();
            note.EnvelopeId.ShouldBe(delivery);
            durable.ThrowOutcomeWrites = 0;
            var platform = new DurableRecoveryEventStoreClient
            {
                Evidence = new(prepared.CorrelationId, nameof(CommandStatus.Completed), (int)CommandStatus.Completed, MessageId: delivery)
                {
                    TenantId = tenant, Domain = "chatbot", AggregateId = scored.AssociationId,
                    CommittedEventSequence = note.SourceVersion, EventCount = 2,
                },
            };
            var replacementStore = new RecordingEventStoreGatewayClient();
            using var replacement = AssociationScoringGatewayFactory(tenant, replacementStore, new RecordingAuditWriter(),
                new RecordingProjectDirectory(_ => new(false, [], [])),
                new DaprCoarseIdempotencyStore(durable, clock, eventStore: platform),
                owner: new SyntheticOwnerAuthorityProvider(clock))
                .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                    services.AddSingleton<ISystemClock>(clock)
                        .AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticLegacyAdmissionEvidenceValidator())));
            using var restarted = replacement.CreateClient();
            using var recovered = await restarted.SendAsync(DecisionRequest(command, delivery), token);
            recovered.StatusCode.ShouldBe(HttpStatusCode.Accepted, await recovered.Content.ReadAsStringAsync(token));
            using var replayed = JsonDocument.Parse(await recovered.Content.ReadAsStringAsync(token));
            replayed.RootElement.GetProperty("priorOutcome").GetProperty("commandId").GetString().ShouldBe(delivery);
            replayed.RootElement.GetProperty("acceptedAt").GetDateTimeOffset().ShouldBe(prepared.AcceptedAt);
            replayed.RootElement.GetProperty("correlationId").GetString().ShouldBe(prepared.CorrelationId);
            durable.IdentityRecords.Single(item => item.CommandId == delivery).PriorOutcome!.CommandId.ShouldBe(delivery);
            durable.ReceiptRecords.Single(item => item.CommandId == delivery).PriorOutcome!.CommandId.ShouldBe(delivery);
            replacementStore.Submitted.ShouldBeEmpty();
            platform.SubmissionCount.ShouldBe(0);
            store.Submitted.Count.ShouldBe(2);
            return;
        }

        if (scenario is "atomic-refusal" or "missing-kind" or "wrong-slot" or "invalid-note")
        {
            response.IsSuccessStatusCode.ShouldBeFalse(body);
            if (scenario == "atomic-refusal")
            {
                validator.FinalAuditChecked.ShouldBeTrue();
                attempts.Records.ShouldBeEmpty();
                body.ShouldContain(ChatBotMessageCodes.AuditUnavailable);
            }
            else { response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body); }
            store.AssociationEvents.Count.ShouldBe(1);
            store.Submitted.Count.ShouldBe(1);
            reservations.RecordCount.ShouldBe(1);
            ingestion.Requests.ShouldBeEmpty();
            return;
        }

        if (scenario is "revoked" or "directory-outage" or "sink-outage" or "profile-refusal")
        {
            response.StatusCode.ShouldBe(scenario == "revoked" ? HttpStatusCode.Forbidden : HttpStatusCode.ServiceUnavailable, body);
            store.Submitted.Count.ShouldBe(1);
            reservations.RecordCount.ShouldBe(1);
            if (scenario == "sink-outage") { body.ShouldContain(ChatBotMessageCodes.AuditUnavailable); }
            if (scenario == "directory-outage") { attempts.Records.ShouldBeEmpty(); }
            if (scenario == "profile-refusal")
            {
                body.ShouldContain(ChatBotMessageCodes.DependencyDegraded);
                body.ShouldNotContain(ChatBotMessageCodes.AssociationStaleEvidence);
                attempts.Records.ShouldBeEmpty();
                ingestion.Requests.ShouldBeEmpty();
            }
            return;
        }
        if (scenario is "stale-revision" or "stale-authorized-slot")
        {
            var refusal = attempts.Records.Single();
            refusal.EvidenceReferences.ShouldContain("expected-revision:2");
            refusal.EvidenceReferences.ShouldContain("revision:1");
            if (scenario == "stale-authorized-slot")
            {
                refusal.DecisionSlotReference.ShouldStartWith("decision-slot:");
                refusal.DecisionSlotReference.ShouldNotContain(command.DecisionSlotId!);
            }
            else { refusal.DecisionSlotReference.ShouldBe("unavailable"); }
        }
        if (scenario is not ("current" or "legacy" or "post-acceptance-expiry" or "rule-thread-conflict" or "corrected-annotation" or "inline-note"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
            body.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
            using var problem = JsonDocument.Parse(body);
            problem.RootElement.GetProperty("clientAction").GetString().ShouldBe("correct-request");
            problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
            body.ShouldNotContain("mailboxAssociationContext", Case.Insensitive);
            body.ShouldNotContain(project);
            body.ShouldNotContain(scored.IntakeId);
            reservations.RecordCount.ShouldBe(1);
            store.Submitted.Count.ShouldBe(1);
            attempts.Records.ShouldContain(item => item.ReasonCode == ChatBotMessageCodes.AssociationStaleEvidence);
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, body);
        var submitted = store.Submitted.Last();
        submitted.CommandType.ShouldBe(nameof(AssociateEmailToProject));
        submitted.Payload.GetProperty("ProjectId").GetString().ShouldBe(project);
        submitted.Payload.TryGetProperty("associationId", out _).ShouldBeFalse();
        var confirmed = store.AssociationEvents[1].ShouldBeOfType<MailboxEmailAssociationConfirmed>();
        confirmed.CandidateProjectIds.ShouldBe([project]);
        var proof = confirmed.DecisionAudit.ShouldNotBeNull();
        proof.CaptureDigest.ShouldBe(scored.RoutingAudit!.CaptureDigest);
        proof.DecisionSlotId.ShouldBe(slot);
        submitted.Extensions!["decidedAt"].ShouldBe(proof.CheckedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        var state = new GovernedOperationState();
        state.Apply(scored);
        if (scenario == "legacy")
        {
            state.AssociationDecisionSource!.Thresholds.ShouldBeNull();
            var payload = JsonNode.Parse(submitted.Payload.GetRawText())!.AsObject();
            payload.Remove("RestoredPolicy").ShouldBeTrue();
            var unrestored = new CommandEnvelope(delivery, tenant, submitted.Domain, scored.AssociationId,
                submitted.CommandType, JsonSerializer.SerializeToUtf8Bytes(payload), confirmed.CorrelationId, null,
                confirmed.ActorId, submitted.Extensions);
            GovernedOperationAggregate.Handle(command, state, unrestored).IsRejection.ShouldBeTrue();
        }
        state.Apply(confirmed);
        state.CurrentAssociationProjectId.ShouldBe(project);
        state.DecisionHistory[delivery].ShouldBe(proof);
        if (scenario == "corrected-annotation")
        {
            const string correctedProject = "project-003";
            var correction = new CorrectEmailProjectAssociation(scored.AssociationId, scored.IntakeId, project, correctedProject,
                AssociationCorrectionKind.ProjectReassignment, "corrected", scored.AssociationId, command.CandidateEvidenceFingerprint,
                2, "chatbot.association-correction-command.v1")
            {
                DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 2),
                ExpectedRevision = 2,
            };
            var correctionInput = AssociationDecisionInput.From(correction);
            var correctionSource = state.AssociationDecisionSource!;
            var correctionAudit = AssociationDecisionAudit.Create(
                correctionInput,
                correctionSource,
                "01ARZ3NDEKTSV4RRFFQ69G5FAE",
                confirmed.ActorId,
                "human",
                "ui",
                confirmed.CorrelationId,
                new string('a', 64),
                new string('b', 64),
                confirmed.DecidedAt,
                confirmed.DecidedAt.AddMinutes(5));
            var envelope = new CommandEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FAE", tenant, submitted.Domain, scored.AssociationId,
                nameof(CorrectEmailProjectAssociation), JsonSerializer.SerializeToUtf8Bytes(correctionAudit.Bind(correctionInput, correctionSource,
                    impactManifest: TestCorrectionImpactInventory.For(tenant, correction, correctionAudit.EnvelopeId,
                        confirmed.CorrelationId, confirmed.DecidedAt))), confirmed.CorrelationId, null,
                confirmed.ActorId, submitted.Extensions);
            var suppressed = correction with { CandidateEvidenceFingerprint = scored.Candidates[0].EvidenceRefs.Single().EvidenceFingerprint };
            GovernedOperationAggregate.Handle(suppressed, state, envelope).IsRejection.ShouldBeTrue();
            var corrected = GovernedOperationAggregate.Handle(correction, state, envelope)
                .Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>();
            corrected.CandidateProjectIds.ShouldBe([project, correctedProject]);
            corrected.ConfidenceInputs.ShouldBeEmpty();
            corrected.EvidenceRefs.Single().EvidenceFingerprint.ShouldBe(command.CandidateEvidenceFingerprint);
            JsonSerializer.Serialize(corrected).ShouldNotContain(alternative);
            state.DecisionHistory[delivery].ShouldBe(proof);
            store.AssociationEvents.Add(corrected);
            var correctionRecord = new ProjectionEventDto(typeof(MailboxEmailAssociationCorrected).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(corrected), "json", 3, corrected.CorrectedAt, corrected.CorrelationId, envelope.MessageId);
            source.SetAssociationEvent(scored.AssociationId, routed, store.Stream[1], correctionRecord);
            using var correctedServices = factory.Services.CreateScope();
            var correctedScope = await correctedServices.ServiceProvider.GetRequiredService<MailboxAssociationSourceReader>()
                .ReadRoutingScopeAsync(tenant, scored.AssociationId, token);
            correctedScope.ShouldNotBeNull().ProjectIds.ShouldBe([project, correctedProject], ignoreOrder: true);
            owner.Allows = grant => grant.ResourceId != correctedProject;
            var annotation = new AddWorkflowResolutionAnnotation(scored.AssociationId, scored.IntakeId, delivery, "note-123",
                AssociationDecisionSlot.ForRound(scored.AssociationId, 3), 3, DecisionSchema);
            using var refused = await client.SendAsync(DecisionRequest(annotation, "01ARZ3NDEKTSV4RRFFQ69G5FAF"), token);
            refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await refused.Content.ReadAsStringAsync(token));
            owner.Requests.ShouldContain(grant => grant.ResourceId == correctedProject && grant.Operation == nameof(AddWorkflowResolutionAnnotation));
            store.Submitted.Count.ShouldBe(2);
            return;
        }

        ingestion.Requests.Single().AssociatedProjectId.ShouldBe(project);
        ingestion.Requests.Single().IntakeId.ShouldBe(scored.IntakeId);
        if (scenario == "post-acceptance-expiry")
        {
            validator.Admitted!.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>().IsCurrent(clock.UtcNow).ShouldBeFalse();
            validator.Admitted.ExternalEffectAttempted.ShouldBeTrue();
            validator.Admitted.SdkSubmissionAccepted.ShouldBeTrue();
            return;
        }

        var membership = new InMemoryProjectConversationProjectionStore();
        var handler = new AssociationProjectionHandler(views, new SystemClock(), membership);
        var capture = MailboxAssociationProjectionTests.Events()[1];
        await handler.HandleAsync(JsonSerializer.Deserialize<MailboxMessageIntakeCaptured>(capture.Payload, JsonSerializerOptions.Web)!,
            tenant, capture.SequenceNumber, capture.CorrelationId, token);
        var decided = new ProjectionEventDto(typeof(MailboxEmailAssociationConfirmed).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(confirmed), "json", 2, confirmed.DecidedAt, confirmed.CorrelationId, delivery);
        var replay = new ProjectionRequest(tenant, submitted.Domain, submitted.AggregateId, [routed, decided]);
        foreach (var record in replay.Events)
        {
            var published = ChatBotProjectionPayload.TryCreatePublishedEvent<PublishedAssociationEvent>(replay, record).ShouldNotBeNull();
            await handler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull(), token);
        }

        var view = (await views.GetAsync(tenant, confirmed.AssociationId, token)).ShouldNotBeNull();
        var projected = (await membership.GetIngestionSourceAsync(tenant, project, confirmed.AssociationId, scored.IntakeId, token))
            .ShouldNotBeNull();
        projected.SourceVersion.ShouldBe(confirmed.SourceVersion);
        var binding = ingestion.Requests.Single();
        binding.SourceVersion.ShouldBe(projected.SourceVersion);
        binding.WorkflowInstanceId.ShouldBe(DaprIngestionBindingCoordinator.WorkflowInstanceIdFor(
            tenant, confirmed.AssociationId, scored.IntakeId, projected.SourceVersion));
        if (scenario == "inline-note")
        {
            var note = store.AssociationEvents[2].ShouldBeOfType<MailboxAssociationAnnotated>();
            note.SourceVersion.ShouldBe(binding.SourceVersion + 1);
            var prior = (await membership.ReadPageAsync(tenant, project, null, 10, token)).Items;
            var annotation = ChatBotProjectionPayload.TryCreatePublishedEvent<PublishedAssociationEvent>(replay, store.Stream[2]).ShouldNotBeNull();
            (await handler.ApplyAnnotationAsync(annotation, token)).ShouldBeTrue();
            (await views.GetAsync(tenant, confirmed.AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(note.SourceVersion);
            (await membership.ReadPageAsync(tenant, project, null, 10, token)).Items.ShouldBe(prior);
            (await membership.GetIngestionSourceAsync(tenant, project, confirmed.AssociationId, scored.IntakeId, token))
                .ShouldNotBeNull().SourceVersion.ShouldBe(binding.SourceVersion);
        }
        view.Candidates.Single().ProjectId.ShouldBe(project);
        view.DecisionEnvelopeId.ShouldBe(delivery);
        view.ProjectId.ShouldBe(project);

        var items = (await membership.ReadPageAsync(tenant, project, null, 10, token)).Items;
        items.Select(item => item.Kind).ShouldBe([ProjectConversationItemKind.EmailDerived, ProjectConversationItemKind.SystemDecision], ignoreOrder: true);
        items.ShouldAllBe(item => item.IntakeId == scored.IntakeId && item.AssociationId == scored.AssociationId);
        (await membership.ReadPageAsync(tenant, alternative, null, 10, token)).Items.ShouldBeEmpty();
        source.SetAssociationEvent(scored.AssociationId, routed, [.. store.Stream.Skip(1)]);
        using var services = factory.Services.CreateScope();
        var scope = await services.ServiceProvider.GetRequiredService<MailboxAssociationSourceReader>()
            .ReadRoutingScopeAsync(tenant, scored.AssociationId, token);
        scope.ShouldNotBeNull().ProjectIds.ShouldBe([project]);
        using var status = await client.GetAsync($"/api/v1/associations/{scored.AssociationId}/routing-status", token);
        string statusBody = await status.Content.ReadAsStringAsync(token);
        status.StatusCode.ShouldBe(HttpStatusCode.OK, statusBody);
        statusBody.ShouldContain(project);
        statusBody.ShouldNotContain(alternative);
        statusBody.ShouldNotContain(scored.Candidates[0].EvidenceRefs.Single().EvidenceFingerprint);

        var admitted = factory.Services.GetRequiredService<IChatBotAdmissionEvidenceValidator>()
            .ShouldBeOfType<SyntheticAssociationAdmissionValidator>().Admitted.ShouldNotBeNull();
        var principal = admitted.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>();
        var participating = admitted.AdmissionEnvelope.ShouldNotBeNull();
        AssociationRoutingAudit.Digest(participating).ShouldBe(proof.EnvelopeDigest);
        participating.StateTransition.ShouldBe("NeedsReview->Associated");
        participating.PolicySnapshotId.ShouldBe(scored.ThresholdPolicyVersion);
        participating.SourceEvidenceRefs.ShouldContain($"capture:{proof.CaptureDigest}");
        participating.SourceEvidenceRefs.ShouldContain($"decision-slot:{slot}");
        participating.SourceEvidenceRefs.ShouldContain($"policy:{proof.PolicyDigest}");
        participating.SourceEvidenceRefs.ShouldContain($"decision-envelope:{delivery}");
        participating.SourceEvidenceRefs.ShouldContain($"decision:{proof.InputDigest}");
        participating.SourceEvidenceRefs.ShouldContain($"kernel:{scored.DerivationKernelVersion}");
        participating.SourceEvidenceRefs.ShouldContain("revision:1");
        var post = audit.Envelopes.Last();
        post.PolicySnapshotId.ShouldBe(participating.PolicySnapshotId);
        post.SourceEvidenceRefs.ShouldContain($"decision-slot:{slot}");
        principal.ScoringAuthorityReferences.ShouldNotBeEmpty();
        foreach (var reference in principal.ScoringAuthorityReferences)
        {
            participating.SourceEvidenceRefs.ShouldContain(reference);
            post.SourceEvidenceRefs.ShouldContain(reference);
        }
        foreach (var operation in new[] { nameof(AssociateEmailToProject), nameof(RejectEmailProjectAssociation),
            nameof(DeferEmailProjectAssociation), nameof(ResumeEmailAssociationReview), nameof(AddWorkflowResolutionAnnotation),
            nameof(SkipEmailAssociation), nameof(MarkEmailAssociationNeedsReview) })
        {
            ChatBotAuditPathMap.Resolve(post with { CommandName = operation }).ShouldNotBeNull().Code.ShouldBe("ambiguous-user-association");
        }
        var receipt = new ChatBotCommittedReceipt(tenant, confirmed.ActorId, nameof(AssociateEmailToProject),
            principal.ScoringReceiptScope!, ChatBotReceiptFingerprint.Create(admitted), store.Stream.Count, new()
            {
                CommandId = delivery, OperationId = delivery, CorrelationId = confirmed.CorrelationId,
                AcceptedAt = confirmed.DecidedAt, LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Associated,
                ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted,
            }, proof.AuthorityDigest, slot);
        var reader = new SyntheticCommittedReceiptReader(receipt);
        using var bound = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IChatBotCommittedReceiptReader>(reader)));
        using var retryClient = bound.CreateClient();
        using var duplicate = await retryClient.SendAsync(DecisionRequest(command, "01ARZ3NDEKTSV4RRFFQ69G5FAF"), token);
        string replayBody = await duplicate.Content.ReadAsStringAsync(token);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Accepted, replayBody);
        reader.Reads.Single().Operation.ShouldBe(slot);
        using var duplicateJson = JsonDocument.Parse(replayBody);
        var original = duplicateJson.RootElement;
        original.GetProperty("commandId").GetString().ShouldBe(delivery);
        original.GetProperty("operationId").GetString().ShouldBe(delivery);
        original.GetProperty("acceptedAt").GetDateTimeOffset().ShouldBe(receipt.Outcome.AcceptedAt);
        original.GetProperty("correlationId").GetString().ShouldBe(confirmed.CorrelationId);
        original.GetProperty("lifecycleState").GetString().ShouldBe("Associated");
        ingestion.Requests.Count.ShouldBe(1);
        using var conflict = await retryClient.SendAsync(DecisionRequest(command with { DecisionNote = "Different rationale" }, delivery), token);
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        attempts.Records.Last().EvidenceReferences.ShouldContain($"original:{delivery}");
        attempts.Records.Last().DecisionSlotReference.ShouldStartWith("decision-slot:");
        attempts.Records.Last().DecisionSlotReference.ShouldNotContain(slot);
        store.AssociationEvents.Count.ShouldBe(scenario == "inline-note" ? 3 : 2);
    }

    private sealed class RecordingDecisionIngestion : IIngestionBindingCoordinator
    {
        internal List<IngestionBindingRequest> Requests { get; } = [];
        public bool IsReady => true;

        public ValueTask StartAsync(IngestionBindingRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task AssociationControlledFixtureReplaysAndConflictsAfterStreamAdvancementWithoutReceiptReader()
    {
        const string tenant = "tenant-alpha";
        const string project = "project-001";
        const string alternative = "project-002";
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAD";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        var audit = new RecordingAuditWriter();
        var directory = new RecordingProjectDirectory(request => new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId)
            .Select(group => new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))], []));
        var reservations = new InMemoryCoarseIdempotencyStore(clock);
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory, reservations, owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count) { Clock = clock })));
        using HttpClient client = factory.CreateClient();

        using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9),
            alternative: AssociationSignal(alternative, 0.9)), token);
        routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(scored.AssociationId, new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId));

        string slot = AssociationDecisionSlot.ForRound(scored.AssociationId, 1);
        var confirm = new AssociateEmailToProject(scored.AssociationId, scored.IntakeId, project, AssociationDecisionKind.Associate,
            null, scored.Candidates.Single(c => c.ProjectId == project).EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        { ExpectedRevision = 1, DecisionSlotId = slot };
        using var first = await client.SendAsync(DecisionRequest(confirm, delivery), token);
        first.StatusCode.ShouldBe(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync(token));
        store.AssociationEvents.Count.ShouldBe(2);

        // Stream head is now 2 and NO committed receipt reader is registered.
        // Equivalent replay (same and fresh command ID) still replays the original accepted outcome.
        foreach (string retryId in new[] { delivery, "01ARZ3NDEKTSV4RRFFQ69G5FAE" })
        {
            using var replay = await client.SendAsync(DecisionRequest(confirm, retryId), token);
            string replayBody = await replay.Content.ReadAsStringAsync(token);
            replay.StatusCode.ShouldBe(HttpStatusCode.Accepted, replayBody);
            using var json = JsonDocument.Parse(replayBody);
            json.RootElement.GetProperty("commandId").GetString().ShouldBe(delivery);
        }

        // Competing disposition on revision 1 yields typed conflict and records an audited attempt.
        var reject = new RejectEmailProjectAssociation(scored.AssociationId, scored.IntakeId, AssociationDecisionKind.Reject,
            null, confirm.CandidateEvidenceFingerprint, 1, DecisionSchema)
        { ExpectedRevision = 1, DecisionSlotId = slot, Reason = "no-match" };
        using var conflict = await client.SendAsync(DecisionRequest(reject, "01ARZ3NDEKTSV4RRFFQ69G5FAF"), token);
        string conflictBody = await conflict.Content.ReadAsStringAsync(token);
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict, conflictBody);
        conflictBody.ShouldContain(CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode);
        attempts.Records.ShouldContain(item => item.ReasonCode == CoarseIdempotencyOperationClass.AssociationDecision.ConflictCode &&
            item.EvidenceReferences.Contains($"original:{delivery}"));

        // Genuine stale revision (revision 0 has no prior decision admission) still fails with AssociationStaleEvidence.
        int countBeforeStale = reservations.RecordCount;
        var staleSkip = new SkipEmailAssociation(scored.AssociationId, scored.IntakeId, scored.RoutingAudit!.CaptureDigest!, 1,
            DecisionSchema, AssociationDecisionSlot.ForRound(scored.AssociationId, 0), 0, "duplicate", "proof-001");
        using var stale = await client.SendAsync(DecisionRequest(staleSkip, "01ARZ3NDEKTSV4RRFFQ69G5FB1"), token);
        string staleBody = await stale.Content.ReadAsStringAsync(token);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict, staleBody);
        staleBody.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
        reservations.RecordCount.ShouldBe(countBeforeStale);
        store.AssociationEvents.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("zero-candidate-resume-owner-ambiguity")]
    [InlineData("rule-only-confirm-ambiguity")]
    [InlineData("candidate-confirm-owner-ambiguity")]
    public async Task AssociationBindDecisionDetectsOwnerAmbiguityDriftOnZeroCandidateResumeAndRuleOnlyConfirm(string scenario)
    {
        const string tenant = "tenant-alpha";
        const string project = "project-001";
        const string alternative = "project-002";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        var audit = new RecordingAuditWriter();
        var validator = new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count)
        {
            Clock = clock,
            DecisionProof = new Dictionary<string, string>
            {
                ["defer-owner"] = AssociationRoutingAudit.Digest(new
                {
                    TenantId = tenant, AssociationId = ReviewId, IntakeId = ReviewIntake, OwnerId = "actor-alpha",
                }),
            },
        };
        var directory = new RecordingProjectDirectory(request =>
        {
            if (scenario == "zero-candidate-resume-owner-ambiguity")
            {
                bool drifted = store.AssociationEvents.Count >= 2;
                return new(true, [], [], ConversationAmbiguous: drifted, OwnerConversationAmbiguous: drifted);
            }

            bool afterScore = store.AssociationEvents.Count > 0;
            bool ownerAmbiguous = scenario == "candidate-confirm-owner-ambiguity" && afterScore;
            bool conversationAmbiguous = afterScore;
            return new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId)
                .Select(group => new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))],
                [], ConversationAmbiguous: conversationAmbiguous, OwnerConversationAmbiguous: ownerAmbiguous);
        });
        AssociationPolicyResolution? associationPolicy = null;
        if (scenario == "rule-only-confirm-ambiguity")
        {
            var ruleA = new MailboxRoutingRule("rule-1", MailboxRoutingRuleKind.SourceContext, "intake", project, 10, "route-a");
            TenantPolicyChangeSet ruleValues = new([.. TenantPolicySchema.DefaultM0Values.Select(value =>
                value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules ? value with { AssociationRulesValue = [ruleA] } : value)]);
            associationPolicy = AssociationPolicyFixture.Create(tenant, "rule-policy", clock.UtcNow.AddMinutes(-1),
                ruleValues, [new(ruleA.RoutingRuleId, "controlled-mailbox-001", "intake")]);
        }

        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory, new InMemoryCoarseIdempotencyStore(clock),
                owner: owner, associationPolicy: associationPolicy)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)));
        using HttpClient client = factory.CreateClient();
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();

        if (scenario == "zero-candidate-resume-owner-ambiguity")
        {
            using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9)), token);
            routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
            var routed = new ProjectionEventDto(typeof(MailboxAssociationScoringFailedClosed).FullName!,
                JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId);
            source.SetAssociationEvent(scored.AssociationId, routed);

            var defer = new DeferEmailProjectAssociation(scored.AssociationId, scored.IntakeId, AssociationDecisionKind.Defer,
                null, scored.RoutingAudit!.CaptureDigest!, 1, DecisionSchema)
            {
                ExpectedRevision = 1,
                DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 1),
                Reason = "waiting",
                OwnerId = "actor-alpha",
                RevisitAt = clock.UtcNow.AddSeconds(5),
            };
            using var deferred = await client.SendAsync(DecisionRequest(defer, "01ARZ3NDEKTSV4RRFFQ69G5FAD"), token);
            deferred.StatusCode.ShouldBe(HttpStatusCode.Accepted, await deferred.Content.ReadAsStringAsync(token));
            source.SetAssociationEvent(scored.AssociationId, routed, store.Stream[1]);
            clock.UtcNow += TimeSpan.FromSeconds(10);

            var resume = new ResumeEmailAssociationReview(scored.AssociationId, scored.IntakeId, scored.RoutingAudit.CaptureDigest!,
                2, DecisionSchema, AssociationDecisionSlot.ForRound(scored.AssociationId, 2), 2);
            using var resumed = await client.SendAsync(DecisionRequest(resume, "01ARZ3NDEKTSV4RRFFQ69G5FAE"), token);
            string body = await resumed.Content.ReadAsStringAsync(token);
            resumed.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
            body.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
            store.AssociationEvents.Count.ShouldBe(2);
            return;
        }

        using var scoreResponse = await client.SendAsync(
            scenario == "rule-only-confirm-ambiguity"
                ? AssociationScoringSubmissionRequest(AssociationSignal(alternative, 0.9))
                : AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9), alternative: AssociationSignal(alternative, 0.9)),
            token);
        scoreResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var generated = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        generated.Candidates.Count.ShouldBe(2);
        source.SetAssociationEvent(generated.AssociationId, new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(generated), "json", 1, generated.DetectedAt, generated.CorrelationId, store.Submitted[0].MessageId));

        var selectedCandidate = generated.Candidates.Single(c => c.ProjectId == project);
        var confirm = new AssociateEmailToProject(generated.AssociationId, generated.IntakeId, project, AssociationDecisionKind.Associate,
            null, selectedCandidate.EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        {
            ExpectedRevision = 1,
            DecisionSlotId = AssociationDecisionSlot.ForRound(generated.AssociationId, 1),
        };
        using var confirmResponse = await client.SendAsync(DecisionRequest(confirm, "01ARZ3NDEKTSV4RRFFQ69G5FAD"), token);
        string confirmBody = await confirmResponse.Content.ReadAsStringAsync(token);
        confirmResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict, confirmBody);
        confirmBody.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
        store.AssociationEvents.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AssociationAnnotationSucceedsAfterTenantPolicyUpdate()
    {
        const string tenant = "tenant-alpha";
        const string project = "project-001";
        const string alternative = "project-002";
        const string decisionDelivery = "01ARZ3NDEKTSV4RRFFQ69G5FAD";
        const string annotationDelivery = "01ARZ3NDEKTSV4RRFFQ69G5FAE";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        var audit = new RecordingAuditWriter();
        var policySource = new TestAssociationPolicySource(AssociationPolicyResolution.Missing);
        var directory = new RecordingProjectDirectory(request => new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId)
            .Select(group => new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))], []));
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory, new InMemoryCoarseIdempotencyStore(clock), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock)
                .AddSingleton<IAssociationPolicySource>(policySource)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count) { Clock = clock })));
        using HttpClient client = factory.CreateClient();

        using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9),
            alternative: AssociationSignal(alternative, 0.9)), token);
        routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        var routed = new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId);
        source.SetAssociationEvent(scored.AssociationId, routed);

        var confirm = new AssociateEmailToProject(scored.AssociationId, scored.IntakeId, project, AssociationDecisionKind.Associate,
            null, scored.Candidates.Single(c => c.ProjectId == project).EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        { ExpectedRevision = 1, DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 1) };
        using var confirmResponse = await client.SendAsync(DecisionRequest(confirm, decisionDelivery), token);
        confirmResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted, await confirmResponse.Content.ReadAsStringAsync(token));
        source.SetAssociationEvent(scored.AssociationId, routed, store.Stream[1]);

        // Update tenant policy to a new version after the decision committed.
        policySource.Resolution = AssociationPolicyFixture.Create(tenant, "policy-v2", clock.UtcNow, new TenantPolicyChangeSet([.. TenantPolicySchema.DefaultM0Values]));

        var annotation = new AddWorkflowResolutionAnnotation(scored.AssociationId, scored.IntakeId, decisionDelivery,
            "note-ref-after-policy-update", AssociationDecisionSlot.ForRound(scored.AssociationId, 2), 2, DecisionSchema);
        using var annotationResponse = await client.SendAsync(DecisionRequest(annotation, annotationDelivery), token);
        string annotationBody = await annotationResponse.Content.ReadAsStringAsync(token);
        annotationResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted, annotationBody);
        var annotated = store.AssociationEvents.Last().ShouldBeOfType<MailboxAssociationAnnotated>();
        annotated.EnvelopeId.ShouldBe(decisionDelivery);
        annotated.DecisionAudit.PolicyDigest.ShouldBe(scored.RoutingAudit!.PolicyDigest);
    }

    [Fact]
    public async Task AssociationDispatchStaleRevisionAttemptIncludesObservedOwnerRevisionAndState()
    {
        const string tenant = "tenant-alpha";
        const string project = "project-001";
        const string alternative = "project-002";
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAD";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        var audit = new RecordingAuditWriter();
        var directory = new RecordingProjectDirectory(request => new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId)
            .Select(group => new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))], []));
        int confirmValidateCalls = 0;
        var validator = new DispatchDriftAdmissionValidator(
            () => store.AssociationEvents.Count,
            context =>
            {
                if (context.Submission.Request.CommandType == nameof(AssociateEmailToProject) && ++confirmValidateCalls == 2)
                {
                    return (2L, "Associated");
                }

                return (store.AssociationEvents.Count, store.AssociationEvents.Count == 0 ? "Received" : "NeedsReview");
            },
            clock);
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory, new InMemoryCoarseIdempotencyStore(clock), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(validator)));
        using HttpClient client = factory.CreateClient();

        using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9),
            alternative: AssociationSignal(alternative, 0.9)), token);
        routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(scored.AssociationId, new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId));

        var confirm = new AssociateEmailToProject(scored.AssociationId, scored.IntakeId, project, AssociationDecisionKind.Associate,
            null, scored.Candidates.Single(c => c.ProjectId == project).EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        { ExpectedRevision = 1, DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 1) };
        using var response = await client.SendAsync(DecisionRequest(confirm, delivery), token);
        string body = await response.Content.ReadAsStringAsync(token);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
        body.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);

        var refusal = attempts.Records.ShouldHaveSingleItem();
        refusal.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationStaleEvidence);
        refusal.EvidenceReferences.ShouldContain("expected-revision:1");
        refusal.EvidenceReferences.ShouldContain("revision:2");
        refusal.EvidenceReferences.ShouldContain("state:Associated");
    }

    [Theory]
    [InlineData("policy-changed")]
    [InlineData("policy-unavailable")]
    [InlineData("authority-revoked")]
    public async Task AssociationBindDecisionEnforcesPostLookupPolicyAndAuthorityRechecks(string scenario)
    {
        const string tenant = "tenant-alpha";
        const string project = "project-001";
        const string alternative = "project-002";
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAD";
        var token = TestContext.Current.CancellationToken;
        var clock = new TrustedAuthorityClock { UtcNow = DateTimeOffset.UtcNow };
        int projectGrantChecks = 0;
        var owner = new SyntheticOwnerAuthorityProvider(clock)
        {
            Allows = request =>
            {
                if (scenario == "authority-revoked" && request.Operation == nameof(AssociateEmailToProject) &&
                    request.Owner == "Projects" && request.ResourceId == project)
                {
                    // Pass admission (#1) and first RefreshAssociationAsync (#2), then fail TOCTOU recheck (#3).
                    return ++projectGrantChecks < 3;
                }

                return true;
            },
        };
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        var audit = new RecordingAuditWriter();
        int policyReadsDuringConfirm = 0;
        var policySource = new DynamicAssociationPolicySource((t, _) =>
        {
            if (store.AssociationEvents.Count > 0 && ++policyReadsDuringConfirm == 2)
            {
                return scenario switch
                {
                    "policy-changed" => AssociationPolicyFixture.Create(t, "policy-toctou", clock.UtcNow, new TenantPolicyChangeSet([.. TenantPolicySchema.DefaultM0Values])),
                    "policy-unavailable" => new AssociationPolicyResolution(false, null),
                    _ => AssociationPolicyResolution.Missing,
                };
            }

            return AssociationPolicyResolution.Missing;
        });
        var directory = new RecordingProjectDirectory(request => new(true, [.. request.Signals.GroupBy(signal => signal.ProjectId)
            .Select(group => new ProjectAssociationCandidateEvidence(group.Key, group.Key == project ? "Roadmap" : "Alternative", [.. group]))], []));
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory, new InMemoryCoarseIdempotencyStore(clock), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<IChatBotAttemptSink>(attempts)
                .AddSingleton<ISystemClock>(clock)
                .AddSingleton<IAssociationPolicySource>(policySource)
                .AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticAssociationAdmissionValidator(() => store.AssociationEvents.Count) { Clock = clock })));
        using HttpClient client = factory.CreateClient();

        using var routing = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9),
            alternative: AssociationSignal(alternative, 0.9)), token);
        routing.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scored = store.AssociationEvents.Single().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        var source = factory.Services.GetRequiredKeyedService<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey)
            .ShouldBeOfType<MailboxAssociationProjectionTestSource>();
        source.SetAssociationEvent(scored.AssociationId, new ProjectionEventDto(typeof(MailboxAssociationCandidatesGenerated).FullName!,
            JsonSerializer.SerializeToUtf8Bytes(scored), "json", 1, scored.DetectedAt, scored.CorrelationId, store.Submitted[0].MessageId));

        var confirm = new AssociateEmailToProject(scored.AssociationId, scored.IntakeId, project, AssociationDecisionKind.Associate,
            null, scored.Candidates.Single(c => c.ProjectId == project).EvidenceRefs.Single().EvidenceFingerprint, 1, DecisionSchema)
        { ExpectedRevision = 1, DecisionSlotId = AssociationDecisionSlot.ForRound(scored.AssociationId, 1) };
        using var response = await client.SendAsync(DecisionRequest(confirm, delivery), token);
        string body = await response.Content.ReadAsStringAsync(token);
        store.AssociationEvents.Count.ShouldBe(1);
        if (scenario == "policy-changed")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
            body.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
        }
        else if (scenario == "policy-unavailable")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
            body.ShouldContain(ChatBotMessageCodes.DependencyDegraded);
        }
        else
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, body);
            body.ShouldContain(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        }
    }

    private sealed class DynamicAssociationPolicySource(Func<string, CancellationToken, AssociationPolicyResolution> resolve) : IAssociationPolicySource
    {
        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(resolve(tenantId, cancellationToken));
        }
    }

    private sealed class DispatchDriftAdmissionValidator(
        Func<long> fallbackRevision,
        Func<ChatBotGatewayContext, (long Revision, string State)> observe,
        ISystemClock clock) : IChatBotAdmissionEvidenceValidator
    {
        public ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            (long revision, string state) = observe(context);
            DateTimeOffset now = clock.UtcNow;
            string? slot = AssociationDecisionInput.Supports(context.Submission.Request.CommandType)
                ? AssociationDecisionSlot.ForRound(
                    AssociationDecisionInput.Parse(context.Submission.Request.CommandType!, context.Submission.Request.Command).AssociationId,
                    revision)
                : null;
            var proof = new ChatBotProfileAdmissionEvidence(
                context.TenantBinding.TenantId,
                context.Actor.ActorId,
                context.Submission.Request.CommandType!,
                context.Submission.Request.CommandId!,
                context.AdmissionProfile!.Value,
                revision,
                null,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["association-state"] = state },
                now.AddSeconds(-5),
                now.AddMinutes(5),
                AuthorizedDecisionSlotId: slot);
            context.SetAdmissionEvidence(proof);
            if (AssociationDecisionInput.Supports(context.Submission.Request.CommandType))
            {
                var input = AssociationDecisionInput.Parse(context.Submission.Request.CommandType!, context.Submission.Request.Command);
                if (input.Revision != revision)
                {
                    context.ExpectedAssociationRevision = input.Revision;
                    return ValueTask.FromResult<string?>(ChatBotMessageCodes.AssociationStaleEvidence);
                }
            }
            else if (fallbackRevision() != revision)
            {
                return ValueTask.FromResult<string?>(ChatBotMessageCodes.AssociationStaleEvidence);
            }

            return ValueTask.FromResult<string?>(null);
        }

        public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);

        public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);

        public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("eligible")]
    [InlineData("ambiguous")]
    [InlineData("unauthorized")]
    [InlineData("stale")]
    [InlineData("no-match")]
    [InlineData("scorer-error")]
    [InlineData("revision-race")]
    [InlineData("reassigned")]
    [InlineData("new-ambiguity")]
    public async Task AssociationRoutingPersistsOnlyTheAuthorizedDisposition(string scenario)
    {
        const string tenant = "tenant-alpha";
        const string association = "01ARZ3NDEKTSV4RRFFQ69G5FAB";
        const string project = "project-001";
        var token = TestContext.Current.CancellationToken;
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var audit = new RecordingAuditWriter();
        var attempts = new RecordingAttemptSink();
        var views = new InMemoryAssociationProjectionStore();
        var projects = new InMemoryProjectConversationProjectionStore();
        long revision = 0;
        int reads = 0;
        var directory = new RecordingProjectDirectory(request =>
        {
            reads++;
            if (scenario == "revision-race") { revision = 1; }
            if (reads == 2 && scenario == "reassigned") { return new(true, [], []); }
            var signal = request.Signals.Single();
            return scenario switch
            {
                "scorer-error" => throw new InvalidOperationException("private-sentinel"),
                "no-match" => new(true, [], []),
                "unauthorized" or "stale" => new(true, [new(project, "private-sentinel", request.Signals)],
                    [new(project, scenario == "stale" ? AssociationExclusionState.Stale : AssociationExclusionState.Unauthorized,
                        AssociationReasonCode.AuthorizationEvidenceUnavailable, signal.EvidenceReference, signal.EvidenceFingerprint)]),
                _ => new(true, [new(project, "Roadmap", request.Signals)], [], ConversationAmbiguous: scenario == "ambiguous" || reads == 2 && scenario == "new-ambiguity"),
            };
        });
        using var factory = AssociationScoringGatewayFactory(tenant, store, audit, directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()), projections: views)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAttemptSink>(attempts)
                    .AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticAssociationAdmissionValidator(() => revision))));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(project, 0.9)), token);
        var body = await response.Content.ReadAsStringAsync(token);
        body.ShouldNotContain("private-sentinel");
        if (scenario is "revision-race" or "reassigned" or "new-ambiguity")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
            store.AssociationEvents.ShouldBeEmpty();
            audit.Envelopes.ShouldNotContain(item => item.Phase == AuditCommitPhase.PostCommit);
            var refusal = attempts.Records.ShouldHaveSingleItem();
            refusal.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationStaleEvidence);
            refusal.EvidenceReferences.ShouldContain("expected-revision:0");
            refusal.EvidenceReferences.ShouldContain(scenario == "revision-race" ? "revision:1" : "revision:0");
            refusal.EvidenceReferences.ShouldContain(scenario == "revision-race" ? "state:unavailable" : "state:Received");
            reads.ShouldBe(2);
            (await views.GetAsync(tenant, association, token)).ShouldBeNull();
            (await projects.ReadPageAsync(tenant, project, null, 10, token)).Items.ShouldBeEmpty();
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, body);
        object committed = store.AssociationEvents.ShouldHaveSingleItem();
        var submitted = store.Submitted.Single();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(committed, JsonSerializerOptions.Web);
        Encoding.UTF8.GetString(bytes).ShouldNotContain("private-sentinel");
        var record = new ProjectionEventDto(committed.GetType().FullName!, bytes, "json", 1,
            DateTimeOffset.UtcNow, submitted.CorrelationId!, submitted.MessageId);
        var request = new ProjectionRequest(tenant, submitted.Domain, association, [record]);
        var published = ChatBotProjectionPayload.TryCreatePublishedEvent<PublishedAssociationEvent>(request, record).ShouldNotBeNull();
        var binding = published.RoutingAudit.ShouldNotBeNull();
        binding.OperationId.ShouldBe(submitted.MessageId);
        binding.ExpectedRevision.ShouldBe(0);
        binding.CaptureVersion.ShouldBe(2);
        binding.Pending.ShouldBeFalse();
        var envelope = JsonSerializer.Deserialize<AuditEnvelope>(JsonSerializer.SerializeToUtf8Bytes(
            audit.Envelopes.Single(item => item.Phase == AuditCommitPhase.PostCommit))).ShouldNotBeNull();
        envelope.PolicySnapshotId.ShouldBe(published.ThresholdPolicyVersion);
        envelope.ReasonCode.ShouldBe("eventstore_dispatch_accepted");
        envelope.SourceEvidenceRefs.ShouldContain($"routing-reason:{binding.Reason}");
        envelope.SourceEvidenceRefs.Single(item => item.StartsWith("operation:", StringComparison.Ordinal)).ShouldBe($"operation:{submitted.MessageId}");
        envelope.SourceEvidenceRefs.ShouldContain($"command:{submitted.MessageId}");
        envelope.CorrelationId.ShouldBe(binding.CorrelationId);
        envelope.ActorId.ShouldBe(binding.ActorId);
        envelope.SourceEvidenceRefs.ShouldContain($"score:{binding.ScoreDigest}");
        envelope.SourceEvidenceRefs.ShouldContain($"kernel:{DeterministicAssociationScorer.CurrentKernelVersion}");
        bool eligible = scenario == "eligible";
        envelope.StateTransition.ShouldBe("Received->Proposed");
        envelope.Outcome.ShouldBe("proposed");
        binding.StateTransition.ShouldBe(eligible ? "Received->Associated" : "Received->NeedsReview");
        var handler = new AssociationProjectionHandler(views, new SystemClock(), projects);
        await handler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(published).ShouldNotBeNull(), token);
        var view = (await views.GetAsync(tenant, association, token)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(eligible ? LifecycleState.Associated : LifecycleState.NeedsReview);
        view.OperationId.ShouldBe(binding.OperationId);
        view.ProjectId.ShouldBe(eligible ? project : null);
        view.Candidates.Count.ShouldBe(eligible || scenario == "ambiguous" ? 1 : 0);
        if (scenario == "ambiguous") { view.ReasonCodes.ShouldNotBeNull().ShouldContain(AssociationReasonCode.ConflictingDeterministicEvidence); }
        var page = await projects.ReadPageAsync(tenant, project, null, 10, token);
        page.Items.Any().ShouldBe(eligible);
    }

    /// <summary>Learned projects share the reader's 32-project budget with retained deterministic exclusions.</summary>
    [Theory]
    [InlineData(32, false)]
    [InlineData(33, false)]
    [InlineData(31, true)]
    [InlineData(32, true)]
    public async Task LearnedRoutingKeepsCommittedScopeReadableAsync(int learnedProjects, bool archivedNomination)
    {
        const string tenant = "tenant-alpha";
        const string association = "01ARZ3NDEKTSV4RRFFQ69G5FAB";
        const string archived = "project-archived";
        CancellationToken token = TestContext.Current.CancellationToken;
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var directory = new RecordingProjectDirectory(request =>
        {
            if (request.Signals is [{ ProjectId: archived } signal])
            {
                return new(true, [], [new(archived, AssociationExclusionState.Archived, AssociationReasonCode.NoAuthorizedCandidate,
                    signal.EvidenceReference, signal.EvidenceFingerprint)]);
            }

            return new(true, [.. request.Signals.Select(item => new ProjectAssociationCandidateEvidence(item.ProjectId, null, [item]))], []);
        });
        using var factory = await LearnedScoringGatewayAsync(learnedProjects, store, owner, directory);
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(
            AssociationScoringSubmissionRequest(archivedNomination ? AssociationSignal(archived, 0.9) : null), token);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(token));
        var source = new MailboxAssociationProjectionTestSource([], association: (association, store.Stream.ShouldHaveSingleItem()));
        var scope = (await new MailboxAssociationSourceReader(source).ReadRoutingScopeAsync(tenant, association, token)).ShouldNotBeNull();
        scope.ProjectIds.Count.ShouldBeLessThanOrEqualTo(32);
        owner.Requests.Where(static request => request.Owner == "Projects")
            .Select(static request => request.ResourceId).Distinct(StringComparer.Ordinal).Count().ShouldBeLessThanOrEqualTo(32);
        if (learnedProjects + (archivedNomination ? 1 : 0) == 32)
        {
            var generated = store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
            generated.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
            generated.Candidates.Count.ShouldBe(learnedProjects);
            generated.ReasonCodes.ShouldContain(AssociationReasonCode.CorrectionLearnedSignalApplied);
            scope.ProjectIds.Count.ShouldBe(32);
            if (archivedNomination)
            {
                generated.Exclusions.ShouldHaveSingleItem().ProjectId.ShouldBe(archived);
                scope.ProjectIds.ShouldContain(archived);
            }
        }
        else
        {
            var failed = store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationScoringFailedClosed>();
            failed.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
            failed.ReasonCodes.ShouldContain(AssociationReasonCode.AuthorizationEvidenceUnavailable);
            failed.RoutingAudit.ShouldNotBeNull().Pending.ShouldBeFalse();
        }
    }

    /// <summary>A conflicting learned project can change the decision without appearing among candidates or exclusions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LearnedConflictRequiresCurrentProjectAuthorityAtDispatchAsync(bool revoke)
    {
        const string learned = "learned-001";
        const string deterministic = "project-001";
        CancellationToken token = TestContext.Current.CancellationToken;
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var attempts = new RecordingAttemptSink();
        bool learnedVerified = false;
        var directory = new RecordingProjectDirectory(request =>
        {
            var signal = request.Signals.Single();
            if (signal.ProjectId == learned)
            {
                learnedVerified = true;
                owner.Allows = grant => !revoke || grant.ResourceId != learned;
            }

            return new(true, [new(signal.ProjectId, null, [signal])], []);
        });
        using var factory = (await LearnedScoringGatewayAsync(1, store, owner, directory))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(deterministic, 0.9)), token);
        var body = await response.Content.ReadAsStringAsync(token);

        learnedVerified.ShouldBeTrue();
        if (revoke)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, body);
            body.ShouldNotContain(learned);
            attempts.Records.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
            store.Submitted.ShouldBeEmpty();
            store.AssociationEvents.ShouldBeEmpty();
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, body);
        var generated = store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCandidatesGenerated>();
        generated.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        generated.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe(deterministic);
        generated.Exclusions.ShouldBeEmpty();
        var conflict = generated.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        conflict.TargetProjectId.ShouldBe(learned);
        conflict.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict);
        conflict.AppliedContribution.ShouldBe(0.0);
        var admitted = factory.Services.GetRequiredService<IChatBotAdmissionEvidenceValidator>()
            .ShouldBeOfType<SyntheticAssociationAdmissionValidator>().Admitted.ShouldNotBeNull();
        admitted.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>().ScoringReceiptScope.ShouldNotBeNull()
            .ShouldContain(grant => grant.Owner == "Projects" && grant.ResourceId == learned);
    }

    /// <summary>Receipt replay rechecks even a stale, disclosed learned project that contributed no score.</summary>
    [Fact]
    public async Task LearnedProjectRevocationWithholdsAnAutomaticScoringReceiptAsync()
    {
        const string learned = "learned-001";
        const string deterministic = "project-001";
        CancellationToken token = TestContext.Current.CancellationToken;
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var store = new RecordingEventStoreGatewayClient(persistAssociation: true);
        var directory = new RecordingProjectDirectory(request =>
            new(true, [new(request.Signals.Single().ProjectId, null, request.Signals)], []));
        using var factory = await LearnedScoringGatewayAsync(1, store, owner, directory, expired: true);
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(deterministic, 0.9)), token);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(token));
        var associated = store.AssociationEvents.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociatedToProject>();
        associated.ProjectId.ShouldBe(deterministic);
        var stale = associated.LearnedSignalEvaluations.ShouldNotBeNull().ShouldHaveSingleItem();
        stale.TargetProjectId.ShouldBe(learned);
        stale.ReasonCode.ShouldBe(AssociationReasonCode.CorrectionLearnedSignalStale);
        stale.AppliedContribution.ShouldBe(0.0);

        var receipt = ScoringReceipt(factory.Services, associated);
        receipt.AuthorityScope.ShouldContain(grant => grant.Owner == "Projects" && grant.ResourceId == learned);
        var reader = new SyntheticCommittedReceiptReader(receipt);
        using var bound = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IChatBotCommittedReceiptReader>(reader)));
        using var retryClient = bound.CreateClient();
        using var replay = await retryClient.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(deterministic, 0.9)), token);
        replay.StatusCode.ShouldBe(HttpStatusCode.Accepted, await replay.Content.ReadAsStringAsync(token));
        using var outcome = JsonDocument.Parse(await replay.Content.ReadAsStringAsync(token));
        outcome.RootElement.GetProperty("lifecycleState").GetString().ShouldBe("Associated");

        owner.Allows = grant => grant.ResourceId != learned;
        using var denied = await retryClient.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal(deterministic, 0.9)), token);
        var body = await denied.Content.ReadAsStringAsync(token);
        denied.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
        body.ShouldNotContain(learned);
        reader.Reads.Count.ShouldBe(2);
        store.Submitted.Count.ShouldBe(1);
        store.AssociationEvents.Count.ShouldBe(1);
    }

    private static async Task<WebApplicationFactory<Program>> LearnedScoringGatewayAsync(
        int learnedProjects, RecordingEventStoreGatewayClient store, SyntheticOwnerAuthorityProvider owner,
        RecordingProjectDirectory directory, bool expired = false)
    {
        const string tenant = "tenant-alpha";
        const string policyId = "approved-policy-v2";
        const string calibration = "eval-run-m1";
        const string source = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        var now = DateTimeOffset.UtcNow;
        TenantPolicyChangeSet values = new([.. TenantPolicySchema.DefaultM0Values,
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true)]);
        var policy = AssociationPolicyFixture.Create(tenant, policyId, now.AddMinutes(-1), values, evaluationRunReference: calibration);
        var signals = new InMemoryCorrectionLearnedSignalStore();
        for (int i = 1; i <= learnedProjects; i++)
        {
            await signals.RecordAsync(new CorrectionLearnedSignalRecord(
                $"signal-{i}", tenant, $"learned-{i:000}", "project-prior", $"{source}:correction:{i + 1}", source,
                "controlled-mailbox-001", "thread-001", CorrectionLearnedSignalRecord.CurrentDatasetVersion, policyId,
                $"correction-decision:{i}", "conversation-thread-correction", "thread-001", "bounded-m1-candidate", 0.20,
                calibration, true, DeterministicAssociationScorer.MetadataOnlyRedactionState, "human-project-reassignment",
                now.AddSeconds(-30), expired ? now.AddSeconds(-1) : now.AddDays(1), $"fp-sig-{i}"), TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return AssociationScoringGatewayFactory(tenant, store, new RecordingAuditWriter(), directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()), owner: owner, associationPolicy: policy)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services
                .AddSingleton<ICorrectionLearnedSignalStore>(signals)
                .AddSingleton<IAssociationCalibrationSource>(new Stages.CurrentCalibrationSource(policy.Snapshot!))));
    }

    [Theory]
    [InlineData("project-001", true)]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAY", true)]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAB", true)]
    [InlineData("project-001", false)]
    public async Task AssociationRefreshRefusesRevocationAndRecordsOnlyTheAttempt(string revoked, bool sinkAvailable)
    {
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var eventStore = new RecordingEventStoreGatewayClient();
        var attempts = new RecordingAttemptSink(sinkAvailable);
        var audit = new RecordingAuditWriter();
        var directory = new RecordingProjectDirectory(request =>
        {
            owner.Allows = grant => grant.ResourceId != revoked;
            return new(true, [new("project-001", "protected-project", request.Signals)], []);
        });
        using var factory = AssociationScoringGatewayFactory("tenant-alpha", eventStore, audit, directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal("project-001", 0.9)),
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(sinkAvailable ? HttpStatusCode.Forbidden : HttpStatusCode.ServiceUnavailable, body);
        body.ShouldNotContain("protected-project");
        body.ShouldNotContain("protected-attempt-backend-sentinel");
        eventStore.Submitted.ShouldBeEmpty();
        audit.Envelopes.ShouldNotContain(item => item.Phase == AuditCommitPhase.PostCommit);
        if (sinkAvailable)
        {
            var attempt = attempts.Records.ShouldHaveSingleItem();
            attempt.ActorId.ShouldNotBe(ChatBotAttemptRecorder.Unavailable);
            attempt.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            attempt.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
            attempt.EvidenceReferences.ShouldContain("state:Received");
        }
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    public async Task AssociationCommitRechecksCurrentPolicyAndRuleOnlyProject(bool changePolicy, int changeAtRead)
    {
        const string tenant = "tenant-alpha";
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var rule = new MailboxRoutingRule("rule-1", MailboxRoutingRuleKind.SourceContext, "intake", "project-001", 10, "route");
        TenantPolicyChangeSet values = new([.. TenantPolicySchema.DefaultM0Values.Select(value =>
            value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules ? value with { AssociationRulesValue = [rule] } : value)]);
        var current = new TestAssociationPolicySource(AssociationPolicyFixture.Create(tenant, "rule-policy",
            DateTimeOffset.UtcNow.AddMinutes(-1), values, [new(rule.RoutingRuleId, "controlled-mailbox-001", "intake")]));
        var eventStore = new RecordingEventStoreGatewayClient();
        var attempts = new RecordingAttemptSink();
        int reads = 0;
        var directory = new RecordingProjectDirectory(request =>
        {
            if (++reads == changeAtRead)
            {
                if (changePolicy) { current.Resolution = AssociationPolicyResolution.Missing; }
                else { owner.Allows = grant => grant.Owner != "Projects"; }
            }
            return new(true, [new("project-001", "protected-project", request.Signals)], []);
        });
        using var factory = AssociationScoringGatewayFactory(tenant, eventStore, new RecordingAuditWriter(), directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()), owner: owner)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAttemptSink>(attempts).AddSingleton<IAssociationPolicySource>(current)));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(null), TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(changePolicy ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Forbidden,
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        eventStore.Submitted.ShouldBeEmpty();
        var attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.PolicyReference.ShouldBe("rule-policy");
        attempt.ReasonCode.ShouldBe(changePolicy ? ChatBotMessageCodes.AssociationStaleEvidence : ChatBotAuthorizationReasonCodes.AuthorizationDenied);
    }

    [Fact]
    public async Task AssociationPreCommitAuditFailurePreventsDispatch()
    {
        var eventStore = new RecordingEventStoreGatewayClient();
        var audit = new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() };
        var directory = new RecordingProjectDirectory(ProjectDirectoryAssociationResult.Unavailable());
        using var factory = AssociationScoringGatewayFactory("tenant-alpha", eventStore, audit, directory,
            new InMemoryCoarseIdempotencyStore(new SystemClock()));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationScoringSubmissionRequest(AssociationSignal("project-001", 0.9)),
            TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        directory.Request.ShouldBeNull();
        eventStore.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommandGatewayApi_DeniesUnauthorizedSubmittedProjectBeforeDirectoryLookup()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter audit = new();
        RecordingProjectDirectory directory = new(ProjectDirectoryAssociationResult.Unavailable());
        using WebApplicationFactory<Program> factory = AssociationScoringGatewayFactory(
            "tenant-alpha", eventStore, audit, directory, new InMemoryCoarseIdempotencyStore(new SystemClock()));
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = AssociationScoringSubmissionRequest(AssociationSignal("project-ungranted", 0.9));
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("project-ungranted");
        directory.Request.ShouldBeNull();
        eventStore.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task AssociationScoringUsesUnavailableProductionDirectoryAndRefusesCanonicalWrite()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter audit = new();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                RegressionAuthorityFixture.AddOwners(services);
                services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TestPrincipalStartupFilter("tenant-alpha"));
                services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                services.AddSingleton<IAuditWriter>(audit);
            }));
        using HttpClient client = factory.CreateClient();
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IProjectDirectory>().ShouldBeOfType<UnavailableProjectDirectory>();
        using HttpRequestMessage request = AssociationScoringSubmissionRequest(AssociationSignal("project-001", 0.9));
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        eventStore.Submitted.ShouldBeEmpty();
        audit.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptAssociationCorrectionThroughUiSpineAndForwardMetadataOnlyPayload()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        RecordingWorkflowRuntime workflowRuntime = new();
        using WebApplicationFactory<Program> factory = AssociationCorrectionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            AssociationCorrectionDependencyReadinessStatus.Ready,
            workflowRuntime);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AssociationCorrectionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        string responseBody = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, responseBody);

        eventStore.Submitted.Count.ShouldBe(1);
        SubmitCommandRequest submitted = eventStore.Submitted[0];
        submitted.Tenant.ShouldBe("tenant-alpha");
        submitted.Domain.ShouldBe("chatbot");
        submitted.AggregateId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAV");
        submitted.CommandType.ShouldBe(nameof(CorrectEmailProjectAssociation));
        submitted.Extensions.ShouldNotBeNull();
        submitted.Extensions["surfaceOrigin"].ShouldBe("ui");
        submitted.Extensions["taskId"].ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");

        JsonElement payload = submitted.Payload;
        payload.GetProperty("AssociationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAV");
        payload.GetProperty("IntakeId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FBZ");
        payload.GetProperty("PriorProjectId").GetString().ShouldBe("project-alpha");
        payload.GetProperty("TargetProjectId").GetString().ShouldBe("project-beta");
        payload.GetProperty("CorrectionKind").GetString().ShouldBe("project-reassignment");
        payload.GetProperty("CorrectionRationale").GetString().ShouldBe("Safe metadata-only correction rationale.");
        payload.GetProperty("PredecessorAssociationId").GetString().ShouldBe(submitted.AggregateId);
        payload.GetProperty("CandidateEvidenceFingerprint").GetString().ShouldBe("evidence:subject-match:sha256");
        payload.GetProperty("SourceVersion").GetInt64().ShouldBe(9);
        payload.GetProperty("SchemaVersion").GetString().ShouldBe("chatbot.association-correction-command.v1");
        payload.TryGetProperty("associationId", out _).ShouldBeFalse();
        payload.TryGetProperty("actorId", out _).ShouldBeFalse();
        payload.TryGetProperty("tenantId", out _).ShouldBeFalse();
        CorrectionPropagationRequest scheduled = workflowRuntime.Scheduled.ShouldHaveSingleItem();
        scheduled.WorkflowInstanceId.ShouldBe(
            DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(
                "tenant-alpha",
                "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                DaprCorrectionPropagationCoordinator.CorrectionIdFor("01ARZ3NDEKTSV4RRFFQ69G5FAV", 10),
                10));
        scheduled.CorrectedProjectId.ShouldBe("project-beta");
        scheduled.CorrectedCaseId.ShouldBeEmpty();

        var command = payload.Deserialize<CorrectEmailProjectAssociation>().ShouldNotBeNull();
        var envelope = new CommandEnvelope(submitted.MessageId, submitted.Tenant, submitted.Domain, submitted.AggregateId,
            submitted.CommandType, JsonSerializer.SerializeToUtf8Bytes(payload), scheduled.CorrelationId, null,
            submitted.Extensions["actorId"], submitted.Extensions);
        var marker = factory.Services.GetRequiredService<IChatBotAdmissionMarker>();
        marker.IsValid(envelope).ShouldBeTrue();
        var fixture = factory.Services.GetRequiredService<AssociationCorrectionTestFixture>();
        var state = (await fixture.AssociationSource.ReadDecisionStateAsync(submitted.Tenant, submitted.AggregateId,
            command.SourceVersion, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        var committed = GovernedOperationAggregate.Handle(command, state, envelope).Events.Single()
            .ShouldBeOfType<MailboxEmailAssociationCorrected>();
        state.Apply(committed);
        var frozen = state.CorrectionImpactManifest.ShouldNotBeNull();
        frozen.Matches(scheduled).ShouldBeTrue();
        frozen.IncludesVector.ShouldBeTrue();
        frozen.Items.Count.ShouldBe(23);
        frozen.SourceVersion.ShouldBe(10);
        frozen.OperationId.ShouldBe(submitted.MessageId);
        frozen.CorrelationId.ShouldBe(submitted.CorrelationId);
        committed.DecisionAudit!.ImpactManifestDigest.ShouldBe(frozen.InventoryDigest);
        var forged = JsonNode.Parse(payload.GetRawText())!.AsObject();
        forged["ImpactManifest"]!["Items"]![0]!["ActorId"] = "coordinator";
        var changed = envelope with { Payload = JsonSerializer.SerializeToUtf8Bytes(forged) };
        marker.IsValid(changed).ShouldBeFalse();
        var originalState = await fixture.AssociationSource.ReadDecisionStateAsync(submitted.Tenant, submitted.AggregateId,
            command.SourceVersion, TestContext.Current.CancellationToken);
        GovernedOperationAggregate.Handle(command, originalState.ShouldNotBeNull(), changed).IsRejection.ShouldBeTrue();
        foreach (string submittedPayload in eventStore.Submitted.Select(static request => request.Payload.GetRawText()))
        {
            submittedPayload.ShouldNotContain("sender@example.test", Case.Insensitive);
            submittedPayload.ShouldNotContain("rawBody", Case.Insensitive);
            submittedPayload.ShouldNotContain("Authorization:", Case.Insensitive);
            submittedPayload.ShouldNotContain("Bearer ", Case.Insensitive);
        }

        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == nameof(CorrectEmailProjectAssociation));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(
            CoarseIdempotencyOperationClass.Correction.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        root.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        root.GetProperty("lifecycleState").GetString().ShouldBe("Proposed");
        string operationId = root.GetProperty("operationId").GetString().ShouldNotBeNull();
        operationId.ShouldBe(root.GetProperty("commandId").GetString());
        operationId.ShouldNotBe(root.GetProperty("taskId").GetString());
        scheduled.OperationId.ShouldBe(operationId);
        OperationStatusWorkflowStatusSink statusSink = new(
            factory.Services.GetRequiredService<IOperationStatusStore>(),
            factory.Services.GetRequiredService<ISystemClock>());
        await statusSink.ReportAsync(scheduled, CorrectionPropagationWorkflowStatuses.Completed, 0,
            CorrectionPropagationWorkflowFailureCodes.None, TestContext.Current.CancellationToken);
        using HttpResponseMessage polled = await client.GetAsync($"/api/v1/operations/{operationId}", TestContext.Current.CancellationToken);
        polled.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument operation = JsonDocument.Parse(await polled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        JsonElement status = operation.RootElement;
        status.GetProperty("operationId").GetString().ShouldBe(operationId);
        status.GetProperty("commandId").GetString().ShouldBe(operationId);
        status.GetProperty("correlationId").GetString().ShouldBe(root.GetProperty("correlationId").GetString());
        status.GetProperty("workflowInstanceId").GetString().ShouldBe(scheduled.WorkflowInstanceId);
        status.GetProperty("workflowStatus").GetString().ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        status.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.Completed);
        status.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationComplete);

        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-alpha", Case.Insensitive);
        body.ShouldNotContain("project-beta", Case.Insensitive);
        body.ShouldNotContain("Safe metadata-only correction rationale.", Case.Insensitive);
        body.ShouldNotContain("rawBody", Case.Insensitive);
        body.ShouldNotContain("sender@example.test", Case.Insensitive);
    }

    [Fact]
    public async Task CorrectionWithoutInventoryAdapterRefusesBeforeReservationEvenWithCallerSuppliedInventory()
    {
        var store = new RecordingEventStoreGatewayClient();
        var audit = new RecordingAuditWriter();
        var reservations = new AlwaysConflictingIdempotencyStore();
        var workflow = new RecordingWorkflowRuntime();
        var attempts = new RecordingAttemptSink();
        var token = TestContext.Current.CancellationToken;
        using var factory = AssociationCorrectionGatewayFactory("tenant-alpha", store, audit, reservations,
            AssociationCorrectionDependencyReadinessStatus.Ready, workflow, withInventory: false)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();
        using var request = AssociationCorrectionSubmissionRequest();
        var document = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
        document["command"]!["impactManifest"] = new JsonObject { ["items"] = new JsonArray() };
        request.Content = JsonContent.Create(document);
        using var response = await client.SendAsync(request, token);
        var body = await response.Content.ReadAsStringAsync(token);
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
        body.ShouldNotContain("project-beta");
        attempts.Records.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        reservations.Admissions.ShouldBe(0);
        workflow.Scheduled.ShouldBeEmpty();
        store.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldFailClosedWhenAssociationCorrectionProjectionDependencyIsUnavailable()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = AssociationCorrectionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            new AssociationCorrectionDependencyReadinessStatus(
                IsWorkflowRuntimeReady: true,
                IsProjectionInvalidationReady: false,
                IsAuditWriterReady: true,
                IsIdempotencyStoreReady: true));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AssociationCorrectionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(
            ChatBotAuthorizationReasonCodes.AssociationCorrectionProjectionUnavailable);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionProjectionUnavailable);
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-alpha", Case.Insensitive);
        body.ShouldNotContain("project-beta", Case.Insensitive);
        body.ShouldNotContain("Safe metadata-only correction rationale.", Case.Insensitive);
        body.ShouldNotContain("System.InvalidOperationException", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldFailClosedWhenAssociationCorrectionWorkflowRuntimeIsUnavailable()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        RecordingWorkflowRuntime workflowRuntime = new();
        using WebApplicationFactory<Program> factory = AssociationCorrectionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            new AssociationCorrectionDependencyReadinessStatus(
                IsWorkflowRuntimeReady: false,
                IsProjectionInvalidationReady: true,
                IsAuditWriterReady: true,
                IsIdempotencyStoreReady: true),
            workflowRuntime);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AssociationCorrectionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        eventStore.Submitted.ShouldBeEmpty();
        workflowRuntime.Scheduled.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(
            ChatBotAuthorizationReasonCodes.AssociationCorrectionWorkflowUnavailable);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionWorkflowUnavailable);
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-alpha", Case.Insensitive);
        body.ShouldNotContain("project-beta", Case.Insensitive);
        body.ShouldNotContain("Safe metadata-only correction rationale.", Case.Insensitive);
        body.ShouldNotContain("System.InvalidOperationException", Case.Insensitive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommandGatewayApi_ShouldTerminateIndeterminateProposalBeforeEventStoreSubmission(bool sinkAvailable)
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        RecordingAttemptSink attempts = new(sinkAvailable);
        using WebApplicationFactory<Program> factory = AiActionProposalGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(AiActionProposalSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        eventStore.Submitted.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
        body.ShouldNotContain("protected-attempt-backend-sentinel");
        if (sinkAvailable)
        {
            ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
            attempt.Decision.ShouldBe(ChatBotAttemptKind.BlockedAi);
            attempt.ReasonCode.ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
            attempt.PolicyReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            attempt.OperationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
            attempt.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            JsonSerializer.Serialize(attempt).ShouldNotContain("raw-prompt");
        }
        else
        {
            attempts.Records.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldTerminateUnmappedRequesterAuthorityWithoutStartingProvider()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingAiAssistanceProvider provider = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = LowRiskAiExecutionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            provider,
            lowRiskAllowed: true);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(LowRiskAiExecutionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        provider.ExecuteCount.ShouldBe(0);
        eventStore.Submitted.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldTerminateIndeterminateAssistanceBeforePolicyOrProviderCall()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingAiAssistanceProvider provider = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = LowRiskAiExecutionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            provider,
            lowRiskAllowed: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(LowRiskAiExecutionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        factory.Services.GetRequiredService<ITenantAiPolicySnapshotProvider>()
            .ShouldBeOfType<FixedTenantAiPolicySnapshotProvider>().CallCount.ShouldBe(0);
        provider.ExecuteCount.ShouldBe(0);
        eventStore.Submitted.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.ClassifierIndeterminate);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
    }

    /// <summary>Verifies dispatcher mechanics under synthetic admission; production refuses until owner evidence and commit participation exist (Story 1.8).</summary>
    [Fact]
    public async Task SyntheticDispatcherMechanics_ShouldExecuteApprovedAiActionThroughAllowlistedConversationAppend()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingConversationWriter conversationWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = ApprovedAiExecutionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            conversationWriter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(ApprovedAiExecutionSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        conversationWriter.PrepareCount.ShouldBe(1);
        conversationWriter.LastRequest.ShouldNotBeNull();
        conversationWriter.LastRequest.TenantId.ShouldBe("tenant-alpha");
        conversationWriter.LastRequest.ProjectId.ShouldBe("project-001");
        conversationWriter.LastRequest.CommandName.ShouldBe("Project.AppendConversationMessage");
        conversationWriter.LastRequest.CommandAllowlistVersion.ShouldBe("ai-action-command-allowlist.m0");
        conversationWriter.LastRequest.ApprovalId.ShouldBe("approval:ai-proposal-001");
        conversationWriter.LastRequest.ProposalId.ShouldBe("ai-proposal-001");

        SubmitCommandRequest submitted = eventStore.Submitted.ShouldHaveSingleItem();
        submitted.Tenant.ShouldBe("tenant-alpha");
        submitted.Domain.ShouldBe("chatbot");
        submitted.AggregateId.ShouldBe("project-001");
        submitted.CommandType.ShouldBe(nameof(ExecuteApprovedAIAction));
        submitted.Extensions.ShouldNotBeNull();
        submitted.Extensions["surfaceOrigin"].ShouldBe("ui");

        JsonElement payload = submitted.Payload;
        payload.GetProperty("CommandName").GetString().ShouldBe("Project.AppendConversationMessage");
        payload.GetProperty("CommandAllowlistVersion").GetString().ShouldBe("ai-action-command-allowlist.m0");
        JsonElement record = payload.GetProperty("ExecutionRecord");
        record.GetProperty("Outcome").GetString().ShouldBe("success");
        record.GetProperty("CommandName").GetString().ShouldBe("Project.AppendConversationMessage");
        record.GetProperty("CommandAllowlistVersion").GetString().ShouldBe("ai-action-command-allowlist.m0");
        record.GetProperty("ApprovalId").GetString().ShouldBe("approval:ai-proposal-001");
        record.GetProperty("ProposalId").GetString().ShouldBe("ai-proposal-001");
        record.GetProperty("AuditStatus").GetString().ShouldBe("available");
        record.GetProperty("GeneratedContentVisibility").GetString().ShouldBe("metadata_only");
        record.GetProperty("SafeNextAction").GetString().ShouldBe("none");
        payload.GetRawText().ShouldNotContain("raw prompt", Case.Insensitive);
        payload.GetRawText().ShouldNotContain("provider payload", Case.Insensitive);
        payload.GetRawText().ShouldNotContain("raw-body", Case.Insensitive);

        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == nameof(ExecuteApprovedAIAction));
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.SourceEvidenceRefs.Contains("approved-ai-command:Project.AppendConversationMessage") &&
            envelope.SourceEvidenceRefs.Contains("ai-action-command-allowlist:ai-action-command-allowlist.m0") &&
            envelope.SourceEvidenceRefs.Contains("approval:approval:ai-proposal-001") &&
            envelope.SourceEvidenceRefs.Contains("proposal:ai-proposal-001"));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(
            CoarseIdempotencyOperationClass.ApprovedAiActionExecution.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        accepted.RootElement.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        accepted.RootElement.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        accepted.RootElement.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("raw prompt", Case.Insensitive);
        body.ShouldNotContain("provider payload", Case.Insensitive);
        body.ShouldNotContain("raw-body", Case.Insensitive);
    }

    /// <summary>Verifies v1 dispatcher mechanics with synthetic admission and classification; production refuses this target.</summary>
    [Fact]
    public async Task SyntheticDispatcherMechanics_ShouldPreserveApprovedAiActionV1TargetAndVersion()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingConversationWriter conversationWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = ApprovedAiExecutionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            conversationWriter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                ApprovedAiExecutionSubmissionRequest(
                    AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
                    AiActionCommandMetadataProvider.V1AllowlistVersion),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        conversationWriter.PrepareCount.ShouldBe(1);
        conversationWriter.LastRequest.ShouldNotBeNull();
        conversationWriter.LastRequest.CommandName.ShouldBe(AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName);
        conversationWriter.LastRequest.CommandAllowlistVersion.ShouldBe(AiActionCommandMetadataProvider.V1AllowlistVersion);

        SubmitCommandRequest submitted = eventStore.Submitted.ShouldHaveSingleItem();
        submitted.CommandType.ShouldBe(nameof(ExecuteApprovedAIAction));
        JsonElement payload = submitted.Payload;
        payload.GetProperty("CommandName").GetString().ShouldBe(AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName);
        payload.GetProperty("CommandAllowlistVersion").GetString().ShouldBe(AiActionCommandMetadataProvider.V1AllowlistVersion);
        JsonElement record = payload.GetProperty("ExecutionRecord");
        record.GetProperty("CommandName").GetString().ShouldBe(AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName);
        record.GetProperty("CommandAllowlistVersion").GetString().ShouldBe(AiActionCommandMetadataProvider.V1AllowlistVersion);
        record.GetProperty("Outcome").GetString().ShouldBe("success");

        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.SourceEvidenceRefs.Contains($"approved-ai-command:{AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName}") &&
            envelope.SourceEvidenceRefs.Contains($"ai-action-command-allowlist:{AiActionCommandMetadataProvider.V1AllowlistVersion}"));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(
            CoarseIdempotencyOperationClass.ApprovedAiActionExecution.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("raw prompt", Case.Insensitive);
        body.ShouldNotContain("provider payload", Case.Insensitive);
        body.ShouldNotContain("raw-body", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldFailClosedApprovedAiActionForNonAllowlistedCommandBeforeMutation()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        RecordingConversationWriter conversationWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = ApprovedAiExecutionGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            conversationWriter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(ApprovedAiExecutionSubmissionRequest("Project.SendEmail"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        conversationWriter.PrepareCount.ShouldBe(0);
        eventStore.Submitted.ShouldBeEmpty();
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.Escalate);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("Project.SendEmail", Case.Insensitive);
        body.ShouldNotContain("raw prompt", Case.Insensitive);
        body.ShouldNotContain("provider payload", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldDenyDraftWithoutTrustedOutboundAuthorityMapping()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = OutboundDraftGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            OutboundDraftAuthorityClaims());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(OutboundDraftSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotDisabledActionReasons.InsufficientAuthority);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("Governed draft content.", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
    }

    [Theory]
    [InlineData("missing-project-authority", false, true, true, false, ChatBotDisabledActionReasons.InsufficientAuthority)]
    [InlineData("missing-outbound-draft-scope", true, false, true, false, ChatBotDisabledActionReasons.InsufficientAuthority)]
    [InlineData("m365-send-posture-present", true, true, true, true, ChatBotDisabledActionReasons.InsufficientAuthority)]
    [InlineData("tenant-policy-disables-draft-only", true, true, false, false, ChatBotDisabledActionReasons.InsufficientAuthority)]
    public async Task CommandGatewayApi_ShouldDenyOutboundDraftAuthorityGapsBeforeDurableMutation(
        string caseName,
        bool includeProjectAuthority,
        bool includeOutboundDraftScope,
        bool includeTenantPolicy,
        bool hasM365SendPosture,
        string expectedAuditReason)
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = OutboundDraftGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            OutboundDraftAuthorityClaims(includeProjectAuthority, includeOutboundDraftScope, includeTenantPolicy));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                OutboundDraftSubmissionRequest(
                    OutboundDraftCommand() with { HasM365SendPosture = hasM365SendPosture }),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, caseName);
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(expectedAuditReason);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RequestAccess);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("project-001", Case.Insensitive);
        body.ShouldNotContain("recipient:party-001", Case.Insensitive);
        body.ShouldNotContain("Governed draft content.", Case.Insensitive);
        body.ShouldNotContain("policy-snap-001", Case.Insensitive);
        body.ShouldNotContain("m365", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldDenyRepeatedDraftsBeforeCreatingReplayAuthority()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = OutboundDraftGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            OutboundDraftAuthorityClaims());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client
            .SendAsync(OutboundDraftSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string firstBody = await first.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage replay = await client
            .SendAsync(OutboundDraftSubmissionRequest(), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string replayBody = await replay.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage conflict = await client
            .SendAsync(
                OutboundDraftSubmissionRequest(
                    OutboundDraftCommand() with
                    {
                        GovernedContent = new Hexalith.ChatBot.Contracts.Commands.OutboundDraftContent(
                            "Changed status",
                            "Changed governed draft content with sender@example.test and Project Alpha.",
                            "text/plain"),
                    },
                    commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBY"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string conflictBody = await conflict.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        foreach (HttpResponseMessage denied in new[] { first, replay, conflict }) { denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden); }
        firstBody.ShouldBe(replayBody);
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(3);
        conflictBody.ShouldNotContain("Changed governed draft content", Case.Insensitive);
        conflictBody.ShouldNotContain("sender@example.test", Case.Insensitive);
        conflictBody.ShouldNotContain("Project Alpha", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAdmitApprovalRequestButDenyUnmappedApprovalAndSendAuthority()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = OutboundDraftGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            OutboundSendAuthorityClaims());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage approvalRequest = await client
            .SendAsync(OutboundApprovalSubmissionRequest(OutboundApprovalRequestCommand(), "01ARZ3NDEKTSV4RRFFQ69G5FAY"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approvalDecision = await client
            .SendAsync(OutboundApprovalSubmissionRequest(OutboundApprovalDecisionCommand(), "01ARZ3NDEKTSV4RRFFQ69G5FBY"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage send = await client
            .SendAsync(OutboundApprovalSubmissionRequest(OutboundSendCommand("send-001"), "01ARZ3NDEKTSV4RRFFQ69G5FCY"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage replay = await client
            .SendAsync(OutboundApprovalSubmissionRequest(OutboundSendCommand("send-002"), "01ARZ3NDEKTSV4RRFFQ69G5FDY"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        approvalRequest.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        foreach (HttpResponseMessage denied in new[] { approvalDecision, send, replay }) { denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden); }
        eventStore.Submitted.ShouldHaveSingleItem().CommandType.ShouldBe(nameof(RequestOutboundSendApproval));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(CoarseIdempotencyOperationClass.CommandExecution.Code);
        auditWriter.AuthorizationFailures.Count.ShouldBe(2);
        auditWriter.Envelopes.Count.ShouldBe(2);
        string publicArtifacts = JsonSerializer.Serialize(new { auditWriter.Envelopes, eventStore.Submitted }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        publicArtifacts.ShouldNotContain("provider payload", Case.Insensitive);
        publicArtifacts.ShouldNotContain("Graph", Case.Insensitive);
        publicArtifacts.ShouldNotContain("SMTP", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldDenyRepeatedUnmappedOutboundSendWithoutDurableSubmission()
    {
        RecordingEventStoreGatewayClient eventStore = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = OutboundDraftGatewayFactory(
            "tenant-alpha",
            eventStore,
            auditWriter,
            idempotencyStore,
            OutboundSendAuthorityClaims());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client
            .SendAsync(OutboundApprovalSubmissionRequest(OutboundSendCommand("send-001"), "01ARZ3NDEKTSV4RRFFQ69G5FCY"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage conflict = await client
            .SendAsync(
                OutboundApprovalSubmissionRequest(
                    OutboundSendCommand("send-002") with { ApprovalId = "approval-other" },
                    "01ARZ3NDEKTSV4RRFFQ69G5FDY"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        first.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        conflict.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        eventStore.Submitted.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(2);
        string body = await conflict.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("Governed draft content.", Case.Insensitive);
        body.ShouldNotContain("Approved governed content.", Case.Insensitive);
        body.ShouldNotContain("recipient:party-001", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldRecordMetadataOnlyDenialFactForSpineRefusalAcrossSurface()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new DenyAllSpineCommandAllowlist());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-alpha",
                    "restricted-project-sentinel-C:\\\\secret\\\\item-/tmp/raw-exception",
                    origin: "mcp"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();

        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("actor-alpha");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted);
        fact.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        fact.SurfaceOrigin.ShouldBe("mcp");

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.Escalate);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("restricted-project-sentinel", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptMailboxSourceDisableApprovalThroughUiSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "mailbox-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                MailboxSourceDisableSubmissionRequest(MailboxSourceDisableApprovalCommand()),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == typeof(ContractApproveMailboxSourceDisable).Name);
        foreach (AuditEnvelope envelope in auditWriter.Envelopes)
        {
            envelope.ActorType.ShouldBe("human");
            envelope.StateTransition.ShouldBe("Active->Disabled");
            envelope.SourceEvidenceRefs.ShouldContain("admin-operation:mailbox-source-disable-approve");
            envelope.SourceEvidenceRefs.ShouldContain("admin-scope:mailbox");
            envelope.SourceEvidenceRefs.ShouldContain("mailbox-source:controlled-mailbox-001");
            envelope.SourceEvidenceRefs.ShouldContain("reason:mailbox-source-unsafe-activity");
        }

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        root.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("controlled-mailbox-001", Case.Insensitive);
        body.ShouldNotContain("@", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptMailboxSourceQuarantineTwoPersonFlowThroughUiSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "mailbox-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage proposal = await client
            .SendAsync(
                MailboxSourceControlSubmissionRequest(
                    MailboxSourceQuarantineSubmitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approval = await client
            .SendAsync(
                MailboxSourceControlSubmissionRequest(
                    MailboxSourceQuarantineApprovalCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        proposal.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        approval.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(2);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
            ]);
        auditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractSubmitMailboxSourceQuarantine).Name);
        auditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractApproveMailboxSourceQuarantine).Name);
        auditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:mailbox-source-quarantine") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:mailbox") &&
            envelope.SourceEvidenceRefs.Contains("mailbox-source:controlled-mailbox-001") &&
            envelope.SourceEvidenceRefs.Contains("reason:mailbox-source-unsafe-activity"));
        auditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.StateTransition == "Active->Quarantined" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:mailbox-source-quarantine-approve") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:mailbox") &&
            envelope.SourceEvidenceRefs.Contains("mailbox-source:controlled-mailbox-001") &&
            envelope.SourceEvidenceRefs.Contains("reason:mailbox-source-unsafe-activity") &&
            envelope.SourceEvidenceRefs.Contains("admin-subject:admin-approver"));
        idempotencyStore.Records.Select(static record => record.OperationClass).ShouldBe(
            [CoarseIdempotencyOperationClass.CommandExecution.Code, CoarseIdempotencyOperationClass.CommandExecution.Code]);

        foreach (HttpResponseMessage response in new[] { proposal, approval })
        {
            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument accepted = JsonDocument.Parse(body);
            JsonElement root = accepted.RootElement;
            root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("controlled-mailbox-001", Case.Insensitive);
            body.ShouldNotContain("@", Case.Insensitive);
            body.ShouldNotContain("secret", Case.Insensitive);
        }
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptServiceClientDisableFlowThenFailClosedForDisabledServiceClient()
    {
        RecordingDispatcher adminDispatcher = new();
        RecordingAuditWriter adminAuditWriter = new();
        InMemoryCoarseIdempotencyStore adminIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> adminFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            adminDispatcher,
            adminAuditWriter,
            idempotencyStore: adminIdempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "tenant-admin"),
            ]);
        using HttpClient adminClient = adminFactory.CreateClient();

        using HttpResponseMessage proposal = await adminClient
            .SendAsync(
                ServiceClientControlSubmissionRequest(
                    ServiceClientDisableSubmitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approval = await adminClient
            .SendAsync(
                ServiceClientControlSubmissionRequest(
                    ServiceClientDisableApprovalCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        proposal.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        approval.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        adminDispatcher.DispatchCount.ShouldBe(2);
        adminAuditWriter.AuthorizationFailures.ShouldBeEmpty();
        adminAuditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
            ]);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractSubmitServiceClientDisable).Name);
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractApproveServiceClientDisable).Name);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:service-client-disable") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:tenant-admin") &&
            envelope.SourceEvidenceRefs.Contains("service-client:cli-automation-client") &&
            envelope.SourceEvidenceRefs.Contains("reason:service-client-unsafe-activity"));
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.StateTransition == "Active->Disabled" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:service-client-disable-approve") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:tenant-admin") &&
            envelope.SourceEvidenceRefs.Contains("service-client:cli-automation-client") &&
            envelope.SourceEvidenceRefs.Contains("reason:service-client-unsafe-activity") &&
            envelope.SourceEvidenceRefs.Contains("admin-subject:admin-approver"));
        adminIdempotencyStore.Records.Select(static record => record.OperationClass).ShouldBe(
            [CoarseIdempotencyOperationClass.CommandExecution.Code, CoarseIdempotencyOperationClass.CommandExecution.Code]);

        foreach (HttpResponseMessage response in new[] { proposal, approval })
        {
            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument accepted = JsonDocument.Parse(body);
            JsonElement root = accepted.RootElement;
            root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("cli-automation-client", Case.Insensitive);
            body.ShouldNotContain("@", Case.Insensitive);
            body.ShouldNotContain("oauth", Case.Insensitive);
            body.ShouldNotContain("secret", Case.Insensitive);
        }

        RecordingDispatcher disabledDispatcher = new();
        RecordingAuditWriter disabledAuditWriter = new();
        InMemoryCoarseIdempotencyStore disabledIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> disabledFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            disabledDispatcher,
            disabledAuditWriter,
            idempotencyStore: disabledIdempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            serviceClientControlStateProvider: new FixedServiceClientControlStateProvider(ContractServiceClientControlState.Disabled),
            principalSubject: "service-account-cli-automation-client",
            additionalClaims: ServiceClientGrantClaims("ui", "RecordGovernedNote"));
        using HttpClient disabledClient = disabledFactory.CreateClient();

        using HttpResponseMessage disabledResponse = await disabledClient
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-disabled-service-client", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        disabledResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        disabledDispatcher.DispatchCount.ShouldBe(0);
        disabledAuditWriter.Envelopes.ShouldBeEmpty();
        disabledIdempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = disabledAuditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientDisabled);

        string disabledBody = await disabledResponse.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(disabledBody);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.ServiceClientDisabled);
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        disabledBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        disabledBody.ShouldNotContain("cli-automation-client", Case.Insensitive);
        disabledBody.ShouldNotContain("payload-sentinel", Case.Insensitive);
        disabledBody.ShouldNotContain("oauth", Case.Insensitive);
        disabledBody.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptCommandCapabilityDisableFlowThenFailClosedForDisabledCapability()
    {
        RecordingDispatcher adminDispatcher = new();
        RecordingAuditWriter adminAuditWriter = new();
        InMemoryCoarseIdempotencyStore adminIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> adminFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            adminDispatcher,
            adminAuditWriter,
            idempotencyStore: adminIdempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin"),
            ]);
        using HttpClient adminClient = adminFactory.CreateClient();

        using HttpResponseMessage proposal = await adminClient
            .SendAsync(
                CommandCapabilityControlSubmissionRequest(
                    CommandCapabilityDisableSubmitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approval = await adminClient
            .SendAsync(
                CommandCapabilityControlSubmissionRequest(
                    CommandCapabilityDisableApprovalCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        proposal.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        approval.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        adminDispatcher.DispatchCount.ShouldBe(2);
        adminAuditWriter.AuthorizationFailures.ShouldBeEmpty();
        adminAuditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
            ]);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractSubmitCommandCapabilityDisable).Name);
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractApproveCommandCapabilityDisable).Name);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:command-capability-disable") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("command-capability:RecordGovernedNote") &&
            envelope.SourceEvidenceRefs.Contains("reason:command-capability-unsafe-execution"));
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.StateTransition == "Active->Disabled" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:command-capability-disable-approve") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("command-capability:RecordGovernedNote") &&
            envelope.SourceEvidenceRefs.Contains("reason:command-capability-unsafe-execution") &&
            envelope.SourceEvidenceRefs.Contains("admin-subject:admin-approver"));
        adminIdempotencyStore.Records.Select(static record => record.OperationClass).ShouldBe(
            [CoarseIdempotencyOperationClass.CommandExecution.Code, CoarseIdempotencyOperationClass.CommandExecution.Code]);

        foreach (HttpResponseMessage response in new[] { proposal, approval })
        {
            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument accepted = JsonDocument.Parse(body);
            JsonElement root = accepted.RootElement;
            root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("payload-sentinel", Case.Insensitive);
            body.ShouldNotContain("@", Case.Insensitive);
            body.ShouldNotContain("oauth", Case.Insensitive);
            body.ShouldNotContain("secret", Case.Insensitive);
        }

        RecordingDispatcher disabledDispatcher = new();
        RecordingAuditWriter disabledAuditWriter = new();
        InMemoryCoarseIdempotencyStore disabledIdempotencyStore = new(new SystemClock());
        FixedCommandCapabilityControlStateProvider disabledCapabilityProvider = new("tenant-alpha", "RecordGovernedNote");
        using WebApplicationFactory<Program> disabledFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            disabledDispatcher,
            disabledAuditWriter,
            idempotencyStore: disabledIdempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            commandCapabilityControlStateProvider: disabledCapabilityProvider);
        using HttpClient disabledClient = disabledFactory.CreateClient();

        using HttpResponseMessage disabledResponse = await disabledClient
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-disabled-command-capability", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        disabledResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        disabledDispatcher.DispatchCount.ShouldBe(0);
        disabledAuditWriter.Envelopes.ShouldBeEmpty();
        disabledIdempotencyStore.RecordCount.ShouldBe(0);
        disabledCapabilityProvider.Requests.ShouldBe([("tenant-alpha", "RecordGovernedNote")]);
        ChatBotAuthorizationFailureAuditFact fact = disabledAuditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("actor-alpha");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandCapabilityDisabled);
        fact.SurfaceOrigin.ShouldBe("ui");

        string disabledBody = await disabledResponse.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(disabledBody);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        disabledBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        disabledBody.ShouldNotContain("payload-sentinel", Case.Insensitive);
        disabledBody.ShouldNotContain("@", Case.Insensitive);
        disabledBody.ShouldNotContain("oauth", Case.Insensitive);
        disabledBody.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptCommandCapabilityRateLimitAsSinglePolicyAdminMutationThroughUiSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandCapabilityControlSubmissionRequest(
                    CommandCapabilityRateLimitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.CommandName == typeof(ContractSubmitCommandCapabilityRateLimit).Name &&
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:command-capability-rate-limit") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("command-capability:RecordGovernedNote") &&
            envelope.SourceEvidenceRefs.Contains("reason:command-capability-noisy-submissions") &&
            envelope.SourceEvidenceRefs.Contains("command-capability-rate-limit-old:0") &&
            envelope.SourceEvidenceRefs.Contains("command-capability-rate-limit-new:2") &&
            envelope.SourceEvidenceRefs.Contains("command-capability-rate-limit-window:rolling-hour") &&
            !envelope.SourceEvidenceRefs.Contains("command-capability-new-state:rate-limited"));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(CoarseIdempotencyOperationClass.CommandExecution.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("RecordGovernedNote", Case.Insensitive);
        body.ShouldNotContain("@", Case.Insensitive);
        body.ShouldNotContain("oauth", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptOutboundChannelRateLimitAsSinglePolicyAdminMutationThroughUiSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                OutboundChannelRateLimitSubmissionRequest(
                    OutboundChannelRateLimitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.CommandName == typeof(ContractSubmitOutboundChannelRateLimit).Name &&
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:outbound-channel-rate-limit") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("outbound-channel:adapter:mailbox-outbound") &&
            envelope.SourceEvidenceRefs.Contains("reason:outbound-channel-noisy-sends") &&
            envelope.SourceEvidenceRefs.Contains("outbound-channel-rate-limit-old:0") &&
            envelope.SourceEvidenceRefs.Contains("outbound-channel-rate-limit-new:200") &&
            envelope.SourceEvidenceRefs.Contains("outbound-channel-rate-limit-window:rolling-hour") &&
            envelope.SourceEvidenceRefs.Contains("outbound-channel-rate-limit-source-version:4") &&
            !envelope.SourceEvidenceRefs.Contains("outbound-channel-new-state:rate-limited"));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(CoarseIdempotencyOperationClass.CommandExecution.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("adapter:mailbox-outbound", Case.Insensitive);
        body.ShouldNotContain("@", Case.Insensitive);
        body.ShouldNotContain("oauth", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldReturnTypedRedactedRetryLaterResponseForRateLimitedCommandCapability()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            commandCapabilityRateLimitProvider: new FixedCommandCapabilityRateLimitProvider(
                "tenant-alpha",
                "RecordGovernedNote",
                new CommandCapabilityRateLimitState(2, CommandCapabilityRateLimitWindow.RollingHour)),
            commandCapabilityCommandHistory: new FixedCommandCapabilityCommandHistory(
            [
                DateTimeOffset.UtcNow.AddMinutes(-10),
                DateTimeOffset.UtcNow.AddMinutes(-20),
            ]),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "tenant-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-rate-limited-command-capability", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("actor-alpha");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandCapabilityRateLimited);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.CommandCapabilityDisabled);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.CommandCapabilityQuarantined);
        fact.SurfaceOrigin.ShouldBe("ui");

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CommandCapabilityRateLimited);
        problemRoot.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        problemRoot.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("RecordGovernedNote", Case.Insensitive);
        body.ShouldNotContain("payload-sentinel", Case.Insensitive);
        body.ShouldNotContain("oauth", Case.Insensitive);
        body.ShouldNotContain("fingerprint", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptServiceClientQuarantineFlowThenFailClosedForQuarantinedServiceClient()
    {
        RecordingDispatcher adminDispatcher = new();
        RecordingAuditWriter adminAuditWriter = new();
        InMemoryCoarseIdempotencyStore adminIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> adminFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            adminDispatcher,
            adminAuditWriter,
            idempotencyStore: adminIdempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "tenant-admin"),
            ]);
        using HttpClient adminClient = adminFactory.CreateClient();

        using HttpResponseMessage proposal = await adminClient
            .SendAsync(
                ServiceClientControlSubmissionRequest(
                    ServiceClientQuarantineSubmitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approval = await adminClient
            .SendAsync(
                ServiceClientControlSubmissionRequest(
                    ServiceClientQuarantineApprovalCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        proposal.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        approval.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        adminDispatcher.DispatchCount.ShouldBe(2);
        adminAuditWriter.AuthorizationFailures.ShouldBeEmpty();
        adminAuditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
            ]);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractSubmitServiceClientQuarantine).Name);
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractApproveServiceClientQuarantine).Name);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:service-client-quarantine") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:tenant-admin") &&
            envelope.SourceEvidenceRefs.Contains("service-client:cli-automation-client") &&
            envelope.SourceEvidenceRefs.Contains("reason:service-client-unsafe-activity"));
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.StateTransition == "Active->Quarantined" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:service-client-quarantine-approve") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:tenant-admin") &&
            envelope.SourceEvidenceRefs.Contains("service-client:cli-automation-client") &&
            envelope.SourceEvidenceRefs.Contains("reason:service-client-unsafe-activity") &&
            envelope.SourceEvidenceRefs.Contains("admin-subject:admin-approver"));
        adminIdempotencyStore.Records.Select(static record => record.OperationClass).ShouldBe(
            [CoarseIdempotencyOperationClass.CommandExecution.Code, CoarseIdempotencyOperationClass.CommandExecution.Code]);

        foreach (HttpResponseMessage response in new[] { proposal, approval })
        {
            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument accepted = JsonDocument.Parse(body);
            JsonElement root = accepted.RootElement;
            root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("cli-automation-client", Case.Insensitive);
            body.ShouldNotContain("@", Case.Insensitive);
            body.ShouldNotContain("oauth", Case.Insensitive);
            body.ShouldNotContain("secret", Case.Insensitive);
        }

        RecordingDispatcher quarantinedDispatcher = new();
        RecordingAuditWriter quarantinedAuditWriter = new();
        InMemoryCoarseIdempotencyStore quarantinedIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> quarantinedFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            quarantinedDispatcher,
            quarantinedAuditWriter,
            idempotencyStore: quarantinedIdempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            serviceClientControlStateProvider: new FixedServiceClientControlStateProvider(ContractServiceClientControlState.Quarantined),
            principalSubject: "service-account-cli-automation-client",
            additionalClaims: ServiceClientGrantClaims("ui", "RecordGovernedNote"));
        using HttpClient quarantinedClient = quarantinedFactory.CreateClient();

        using HttpResponseMessage quarantinedResponse = await quarantinedClient
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-quarantined-service-client", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        quarantinedResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        quarantinedDispatcher.DispatchCount.ShouldBe(0);
        quarantinedAuditWriter.Envelopes.ShouldBeEmpty();
        quarantinedIdempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = quarantinedAuditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientQuarantined);

        string quarantinedBody = await quarantinedResponse.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(quarantinedBody);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.ServiceClientQuarantined);
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        quarantinedBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        quarantinedBody.ShouldNotContain("cli-automation-client", Case.Insensitive);
        quarantinedBody.ShouldNotContain("payload-sentinel", Case.Insensitive);
        quarantinedBody.ShouldNotContain("oauth", Case.Insensitive);
        quarantinedBody.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptAiActorQuarantineFlowThenFailClosedForQuarantinedAiActor()
    {
        RecordingDispatcher adminDispatcher = new();
        RecordingAuditWriter adminAuditWriter = new();
        InMemoryCoarseIdempotencyStore adminIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> adminFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            adminDispatcher,
            adminAuditWriter,
            idempotencyStore: adminIdempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin"),
            ]);
        using HttpClient adminClient = adminFactory.CreateClient();

        using HttpResponseMessage proposal = await adminClient
            .SendAsync(
                AiActorControlSubmissionRequest(
                    AiActorQuarantineSubmitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpResponseMessage approval = await adminClient
            .SendAsync(
                AiActorControlSubmissionRequest(
                    AiActorQuarantineApprovalCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        proposal.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        approval.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        adminDispatcher.DispatchCount.ShouldBe(2);
        adminAuditWriter.AuthorizationFailures.ShouldBeEmpty();
        adminAuditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
                AuditCommitPhase.PreCommit,
                AuditCommitPhase.PostCommit,
            ]);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractSubmitAiActorQuarantine).Name);
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.CommandName == typeof(ContractApproveAiActorQuarantine).Name);
        adminAuditWriter.Envelopes.Take(2).ShouldAllBe(static envelope =>
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:ai-actor-quarantine") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor:gpt-mediation-actor") &&
            envelope.SourceEvidenceRefs.Contains("reason:ai-actor-unsafe-proposals"));
        adminAuditWriter.Envelopes.Skip(2).ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.StateTransition == "Active->Quarantined" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:ai-actor-quarantine-approve") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor:gpt-mediation-actor") &&
            envelope.SourceEvidenceRefs.Contains("reason:ai-actor-unsafe-proposals") &&
            envelope.SourceEvidenceRefs.Contains("admin-subject:admin-approver"));
        adminIdempotencyStore.Records.Select(static record => record.OperationClass).ShouldBe(
            [CoarseIdempotencyOperationClass.CommandExecution.Code, CoarseIdempotencyOperationClass.CommandExecution.Code]);

        foreach (HttpResponseMessage response in new[] { proposal, approval })
        {
            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument accepted = JsonDocument.Parse(body);
            JsonElement root = accepted.RootElement;
            root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("gpt-mediation-actor", Case.Insensitive);
            body.ShouldNotContain("@", Case.Insensitive);
            body.ShouldNotContain("oauth", Case.Insensitive);
            body.ShouldNotContain("secret", Case.Insensitive);
        }

        RecordingDispatcher quarantinedDispatcher = new();
        RecordingAuditWriter quarantinedAuditWriter = new();
        InMemoryCoarseIdempotencyStore quarantinedIdempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> quarantinedFactory = GatewayFactory(
            tenantId: "tenant-alpha",
            quarantinedDispatcher,
            quarantinedAuditWriter,
            idempotencyStore: quarantinedIdempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            aiActorControlStateProvider: new FixedAiActorControlStateProvider(ContractAiActorControlState.Quarantined),
            principalSubject: "ai-gpt-mediation-actor",
            additionalClaims: AiActorGrantClaims("ui", "RecordGovernedNote"));
        using HttpClient quarantinedClient = quarantinedFactory.CreateClient();

        using HttpResponseMessage quarantinedResponse = await quarantinedClient
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-quarantined-ai-actor", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        quarantinedResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        quarantinedDispatcher.DispatchCount.ShouldBe(0);
        quarantinedAuditWriter.Envelopes.ShouldBeEmpty();
        quarantinedIdempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = quarantinedAuditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AiActorQuarantined);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.AiActorDisabled);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.ServiceClientQuarantined);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantRevoked);

        string quarantinedBody = await quarantinedResponse.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(quarantinedBody);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AiActorQuarantined);
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        quarantinedBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        quarantinedBody.ShouldNotContain("gpt-mediation-actor", Case.Insensitive);
        quarantinedBody.ShouldNotContain("payload-sentinel", Case.Insensitive);
        quarantinedBody.ShouldNotContain("oauth", Case.Insensitive);
        quarantinedBody.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptAiActorRateLimitAsSinglePolicyAdminMutationThroughUiSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                AiActorRateLimitSubmissionRequest(
                    AiActorRateLimitCommand(),
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAX"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope =>
            envelope.ActorType == "human" &&
            envelope.CommandName == typeof(ContractSubmitAiActorRateLimit).Name &&
            envelope.StateTransition == "Received->Proposed" &&
            envelope.SourceEvidenceRefs.Contains("admin-operation:ai-actor-rate-limit") &&
            envelope.SourceEvidenceRefs.Contains("admin-scope:policy") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor:gpt-mediation-actor") &&
            envelope.SourceEvidenceRefs.Contains("reason:ai-actor-noisy-proposals") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor-rate-limit-old:0") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor-rate-limit-new:2") &&
            envelope.SourceEvidenceRefs.Contains("ai-actor-rate-limit-window:rolling-hour") &&
            !envelope.SourceEvidenceRefs.Contains("ai-actor-new-state:rate-limited"));
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(CoarseIdempotencyOperationClass.CommandExecution.Code);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("gpt-mediation-actor", Case.Insensitive);
        body.ShouldNotContain("@", Case.Insensitive);
        body.ShouldNotContain("oauth", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldReturnTypedRedactedRetryLaterResponseForRateLimitedAiActor()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new AllowAllSpineCommandAllowlist(),
            aiActorRateLimitProvider: new FixedAiActorRateLimitProvider(new AiActorRateLimitState(2, AiActorRateLimitWindow.RollingHour)),
            aiActorProposalHistory: new FixedAiActorProposalHistory(
            [
                DateTimeOffset.UtcNow.AddMinutes(-10),
                DateTimeOffset.UtcNow.AddMinutes(-20),
            ]),
            principalSubject: "ai-gpt-mediation-actor",
            additionalClaims: AiActorGrantClaims("ui", "RecordGovernedNote"));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "payload-sentinel-rate-limited-ai-actor", origin: "ui"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AiActorRateLimited);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.AiActorDisabled);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.AiActorQuarantined);
        fact.ReasonCode.ShouldNotBe(ChatBotAuthorizationReasonCodes.ServiceClientRateLimited);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement problemRoot = problem.RootElement;
        problemRoot.GetProperty("category").GetString().ShouldBe("authorization_denied");
        problemRoot.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AiActorRateLimited);
        problemRoot.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        problemRoot.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
        problemRoot.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("gpt-mediation-actor", Case.Insensitive);
        body.ShouldNotContain("payload-sentinel", Case.Insensitive);
        body.ShouldNotContain("oauth", Case.Insensitive);
        body.ShouldNotContain("fingerprint", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldDenyMailboxSourceDisableApprovalFromServiceActorWithTenantAdminClaim()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist(),
            additionalClaims:
            [
                new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.ServiceActorValue),
                new Claim(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, "synthetic-service"),
                new Claim(ParticipantAuthorizationStage.TenantRoleClaim, "tenant-admin"),
            ]);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                MailboxSourceDisableSubmissionRequest(MailboxSourceDisableApprovalCommand()),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.ActorId.ShouldBe("actor-alpha");
        fact.CommandType.ShouldBe(typeof(ContractApproveMailboxSourceDisable).Name);
        fact.ReasonCode.ShouldBeOneOf(
            ChatBotAuthorizationReasonCodes.ServiceClientGrantMissing,
            ChatBotAuthorizationReasonCodes.AuthorizationDenied);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBeOneOf(
            ChatBotMessageCodes.RefusalBlockedAction,
            ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("controlled-mailbox-001", Case.Insensitive);
        body.ShouldNotContain("@", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Theory]
    [InlineData(
        ParticipantAuthorizationStage.UnresolvedValue,
        ChatBotMessageCodes.AuthorizationDenied,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageNextActions.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.EmailOnlyValue,
        ChatBotMessageCodes.AuthorizationDenied,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageNextActions.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.UnauthorizedValue,
        ChatBotMessageCodes.AuthorizationDenied,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageNextActions.RequestAccess)]
    [InlineData(
        ParticipantAuthorizationStage.DirectoryDegradedValue,
        ChatBotMessageCodes.AuthorizationDenied,
        ChatBotAuthorizationReasonCodes.AuthorizationDenied,
        ChatBotMessageNextActions.RequestAccess)]
    public async Task CommandGatewayApi_ShouldBlockUnsafeParticipantAuthoritiesBeforeDispatch(
        string authority,
        string expectedMessageCode,
        string expectedAuditReason,
        string expectedClientAction)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            participantAuthority: authority);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "restricted-project-sentinel"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        auditWriter.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(expectedAuditReason);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(expectedMessageCode);
        root.GetProperty("clientAction").GetString().ShouldBe(expectedClientAction);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("restricted-project-sentinel", Case.Insensitive);
        body.ShouldNotContain("sender@example.test", Case.Insensitive);
        body.ShouldNotContain("party-alpha", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptTenantBoundSubmissionAfterAdmissionStages()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "allowed-resource"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.Select(static envelope => envelope.StateTransition).ShouldBe(
            ["Received->Proposed", "Received->Proposed"]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.Decision == "allow");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.TenantId == "tenant-alpha");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.ActorId == "actor-alpha");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.CommandName == "RecordGovernedNote");

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        root.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        root.GetProperty("lifecycleState").GetString().ShouldBe("Proposed");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("allowed-resource", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptServiceClientGrantThroughSharedCommandSpine()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            principalSubject: "service-account-cli-automation-client",
            additionalClaims: ServiceClientGrantClaims("cli", "RecordGovernedNote"));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-alpha",
                    "allowed-resource-service-client",
                    origin: "cli"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.Records.ShouldHaveSingleItem().OperationClass.ShouldBe(
            CoarseIdempotencyOperationClass.CommandExecution.Code);
        auditWriter.AuthorizationFailures.ShouldBeEmpty();
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.ActorId == "service-account-cli-automation-client");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.ActorType == "service");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SurfaceOrigin == "cli");
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SourceEvidenceRefs.Contains("service-client:cli-automation-client"));
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SourceEvidenceRefs.Contains("grant:01ARZ3NDEKTSV4RRFFQ69G5FAV"));
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SourceEvidenceRefs.Contains("grant-scope:notes.write"));
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SourceEvidenceRefs.Contains("delegated-user:actor-alpha"));
        auditWriter.Envelopes.ShouldAllBe(static envelope => envelope.SourceEvidenceRefs.Contains("oauth-evidence:oauth-proof-01ARZ3NDEKTSV4RRFFQ69G5FAV"));

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        root.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("allowed-resource-service-client", Case.Insensitive);
        body.ShouldNotContain("oauth-proof", Case.Insensitive);
        body.ShouldNotContain("bearer", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Theory]
    [InlineData("mcp", "cli", "RecordGovernedNote", ChatBotAuthorizationReasonCodes.ServiceClientWrongSurface)]
    [InlineData("cli", "cli", "CaptureMailboxMessageIntake", ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped)]
    public async Task CommandGatewayApi_ShouldFailClosedServiceClientGrantErrorsBeforeDurableWork(
        string requestOrigin,
        string grantSurface,
        string grantCommand,
        string expectedReason)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        RecordingAttemptSink attempts = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            principalSubject: "service-account-cli-automation-client",
            additionalClaims: ServiceClientGrantClaims(grantSurface, grantCommand))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-alpha",
                    "restricted-service-client-resource-C:\\\\secret\\\\item-/tmp/raw-exception",
                    origin: requestOrigin),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        idempotencyStore.RecordCount.ShouldBe(0);
        idempotencyStore.Records.ShouldBeEmpty();
        ChatBotAttemptRecord attempt = attempts.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.ServiceClientFailure);
        attempt.OperationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        attempt.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.ReasonCode.ShouldBe(expectedReason);
        attempt.Scope.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("service-account-cli-automation-client");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(expectedReason);
        fact.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        fact.SurfaceOrigin.ShouldBe(requestOrigin);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        root.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.RequestAccess);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("restricted-service-client-resource", Case.Insensitive);
        body.ShouldNotContain("oauth-proof", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
        body.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldReturnCatalogBackedRedactedProblemsForStory17States()
    {
        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: null,
                new RecordingDispatcher(),
                new RecordingAuditWriter()),
            CommandSubmissionRequest(
                "tenant-alpha",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.Unauthorized,
            "authentication_failure",
            ChatBotMessageCodes.AuthenticationDenied,
            expectedRetryable: false,
            ChatBotMessageNextActions.Authenticate);

        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: "tenant-alpha",
                new RecordingDispatcher(),
                new RecordingAuditWriter()),
            CommandSubmissionRequest(
                "tenant-beta",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.Forbidden,
            "authorization_denied",
            ChatBotMessageCodes.AuthorizationDenied,
            expectedRetryable: false,
            ChatBotMessageNextActions.RequestAccess);

        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: "tenant-alpha",
                new RecordingDispatcher(),
                new RecordingAuditWriter(),
                commandAllowlist: new DenyAllSpineCommandAllowlist()),
            CommandSubmissionRequest(
                "tenant-alpha",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.Forbidden,
            "authorization_denied",
            ChatBotMessageCodes.RefusalBlockedAction,
            expectedRetryable: false,
            ChatBotMessageNextActions.Escalate);

        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: "tenant-alpha",
                new RecordingDispatcher(),
                new RecordingAuditWriter(),
                idempotencyStore: new AlwaysConflictingIdempotencyStore()),
            CommandSubmissionRequest(
                "tenant-alpha",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.Conflict,
            "conflict",
            ChatBotMessageCodes.IdempotencyConflictCommandExecution,
            expectedRetryable: false,
            ChatBotMessageNextActions.None);

        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: "tenant-alpha",
                new RecordingDispatcher(),
                new RecordingAuditWriter(),
                lifecycleTransitionGuard: new FixedLifecycleTransitionGuard(
                    LifecycleTransitionValidation.Invalid(new LifecycleTransitionDefinition("Received", "Associated")))),
            CommandSubmissionRequest(
                "tenant-alpha",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.Conflict,
            "conflict",
            ChatBotMessageCodes.InvalidLifecycleTransition,
            expectedRetryable: false,
            ChatBotMessageNextActions.None);

        await AssertCatalogBackedProblemAsync(
            GatewayFactory(
                tenantId: "tenant-alpha",
                new RecordingDispatcher(),
                new RecordingAuditWriter { PreCommitResult = AuditWriteResult.Unavailable() }),
            CommandSubmissionRequest(
                "tenant-alpha",
                "payload-sentinel-restricted-project-C:\\\\secret\\\\item-/tmp/raw-exception"),
            HttpStatusCode.ServiceUnavailable,
            "internal_error",
            ChatBotMessageCodes.AuditUnavailable,
            expectedRetryable: true,
            ChatBotMessageNextActions.RetryLater);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldReplayEquivalentDuplicateWithoutRedispatchOrAudit()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        InMemoryOperationStatusStore operationStatusStore = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            replayQueue,
            alertSink,
            operationStatusStore,
            idempotencyStore);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "allowed-resource"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string firstBody = await first.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using HttpRequestMessage changedTaskReplay = CommandSubmissionRequest("tenant-alpha", "allowed-resource");
        changedTaskReplay.Headers.Remove("X-Hexalith-Task-Id");
        changedTaskReplay.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FBB");
        using HttpResponseMessage second = await client
            .SendAsync(changedTaskReplay, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string secondBody = await second.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        second.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        AssertReplayBody(firstBody, secondBody);
        using JsonDocument replayJson = JsonDocument.Parse(secondBody);
        string storedOperationId = replayJson.RootElement.GetProperty("operationId").GetString().ShouldNotBeNull();
        // The replayed identity is the submitted command, never either task identity, and it keys the persisted status.
        storedOperationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        storedOperationId.ShouldNotBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        storedOperationId.ShouldNotBe("01ARZ3NDEKTSV4RRFFQ69G5FBB");
        second.Headers.GetValues("X-Hexalith-Task-Id").Single().ShouldBe(replayJson.RootElement.GetProperty("taskId").GetString());
        second.Headers.GetValues("X-Correlation-Id").Single()
            .ShouldBe(replayJson.RootElement.GetProperty("correlationId").GetString());
        dispatcher.DispatchCount.ShouldBe(1);
        idempotencyStore.RecordCount.ShouldBe(1);
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();

        OperationStatusRecord? status = await operationStatusStore
            .TryGetAsync("tenant-alpha", storedOperationId, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        status.ShouldNotBeNull();
        status.OperationId.ShouldBe(storedOperationId);
        status.CommandId.ShouldBe(storedOperationId);
        status.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        secondBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        secondBody.ShouldNotContain("allowed-resource", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldSuppressDuplicateMailboxProviderDeliveryThroughMessageIntakeIdempotency()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotencyStore = new(new SystemClock());
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            idempotencyStore: idempotencyStore,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client
            .SendAsync(
                MailboxIntakeSubmissionRequest(
                    "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                    "01ARZ3NDEKTSV4RRFFQ69G5FAZ"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string firstBody = await first.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        using HttpResponseMessage duplicate = await client
            .SendAsync(
                MailboxIntakeSubmissionRequest(
                    "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                    "01ARZ3NDEKTSV4RRFFQ69G5FBB"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        string duplicateBody = await duplicate.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        AssertReplayBody(firstBody, duplicateBody);
        dispatcher.DispatchCount.ShouldBe(1);
        CoarseIdempotencyRecord record = idempotencyStore.Records.Single();
        record.OperationClass.ShouldBe(CoarseIdempotencyOperationClass.MessageIntake.Code);
        record.CommandType.ShouldBe(nameof(CaptureMailboxMessageIntake));
        auditWriter.Envelopes.ShouldContain(static envelope =>
            envelope.ReasonCode == "duplicate_provider_message" &&
            envelope.Outcome == "duplicate_suppressed" &&
            envelope.SurfaceOrigin == "mailbox");

        duplicateBody.ShouldNotContain("tenant-alpha", Case.Insensitive);
        duplicateBody.ShouldNotContain("controlled-mailbox-001", Case.Insensitive);
        duplicateBody.ShouldNotContain("graph-message-001", Case.Insensitive);
        duplicateBody.ShouldNotContain("sender@example.test", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldReturnMetadataOnlyConflictForDuplicateIdempotencyConflict()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            replayQueue,
            alertSink,
            idempotencyStore: new AlwaysConflictingIdempotencyStore());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-alpha",
                    "payload-sentinel-C:\\\\secret\\\\item-/tmp/raw-exception"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("conflict");
        root.GetProperty("code").GetString().ShouldBe("idempotency_conflict_command_execution");
        root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        root.GetProperty("clientAction").GetString().ShouldBe("none");
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("payload-sentinel", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldRejectUnauthenticatedSubmissionBeforeDispatch()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: null,
            dispatcher,
            auditWriter,
            idempotencyStore: idempotency)
            .WithWebHostBuilder(builder => builder.ConfigureServices(
                services => services.AddSingleton<IAuthorizationFailureCounter>(failureCounter)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "restricted-project-sentinel"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        failureCounter.Tenants.ShouldBe(["unavailable"]);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.Single();
        fact.TenantId.ShouldBe("unavailable");
        fact.ActorId.ShouldBe("anonymous");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        fact.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        fact.SurfaceOrigin.ShouldBe("api");

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authentication_failure");
        root.GetProperty("code").GetString().ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        response.Headers.GetValues("X-Correlation-Id").Single().ShouldBe(fact.CorrelationId);
        response.Headers.GetValues("X-Hexalith-Task-Id").Single().ShouldBe(fact.TaskId);
        root.GetProperty("correlationId").GetString().ShouldBe(fact.CorrelationId);
        root.GetProperty("taskId").GetString().ShouldBe(fact.TaskId);
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("restricted-project-sentinel", Case.Insensitive);
    }

    [Theory]
    [InlineData("malformed", null)]
    [InlineData("missing", "invalid")]
    [InlineData("unsafe", "invalid")]
    [InlineData("duplicate", null)]
    [InlineData("large", null)]
    [InlineData("normal", null)]
    [InlineData("normal", "invalid-signature")]
    [InlineData("normal", "workload")]
    public async Task CommandGatewayApi_ShouldAuditBoundaryDenialWithoutPayloadAuthorityOrValidationDisclosure(string metadata, string? credential)
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(null, dispatcher, auditWriter, idempotencyStore: idempotency)
            .WithWebHostBuilder(builder =>
            {
                ChatBotSignedBearerFixture.Configure(builder);
                builder.ConfigureServices(services => services.AddSingleton<IAuthorizationFailureCounter>(failureCounter));
            });
        using HttpClient client = factory.CreateClient();
        string json = metadata switch
        {
            "malformed" => "{\"commandType\":\"RecordGovernedNote\",\"command\":",
            "missing" => "{\"command\":{\"tenantId\":\"payload-tenant\",\"actorId\":\"payload-actor\"}}",
            "unsafe" => "{\"commandType\":\"/tmp/raw-secret.txt\",\"actorType\":\"system\",\"origin\":\"worker\"}",
            "duplicate" => "{\"commandType\":\"RecordGovernedNote\",\"CommandType\":\"payload-secret\"}",
            "large" => "{\"commandType\":\"RecordGovernedNote\",\"command\":\"" + new string('x', 20 * 1024) + "\"}",
            "normal" => "{\"commandType\":\"RecordGovernedNote\",\"command\":{\"tenantId\":\"payload-tenant\",\"actorId\":\"payload-actor\",\"resourceId\":\"restricted-project-sentinel\"}}",
            _ => throw new ArgumentOutOfRangeException(nameof(metadata), metadata, null),
        };
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Correlation-Id", "unsafe-secret-header");
        request.Headers.Add("X-Hexalith-Task-Id", "unsafe-secret-task");
        if (credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential switch
            {
                "invalid-signature" => ChatBotSignedBearerFixture.CreateToken("credential-tenant", invalidSignature: true),
                "workload" => ChatBotSignedBearerFixture.CreateToken("credential-tenant", workload: true),
                "invalid" => "invalid-bearer-token",
                _ => throw new ArgumentOutOfRangeException(nameof(credential), credential, null),
            });
        }

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        bool forbidden = credential == "workload";
        response.StatusCode.ShouldBe(forbidden ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.ReasonCode.ShouldBe(forbidden ? ChatBotAuthorizationReasonCodes.AuthorizationDenied : ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        // EventStore's HumanClaimsNormalization intentionally strips human authority claims (including
        // eventstore:tenant) from workload-marked tokens on human bearer schemes while retaining sub and
        // the workload marker so the human policy returns 403 without ever projecting human tenant authority.
        fact.TenantId.ShouldBe("unavailable");
        fact.ActorId.ShouldBe(forbidden ? "actor-credential-tenant" : "anonymous");
        fact.CommandType.ShouldBe(metadata == "normal" ? "RecordGovernedNote" : AuditMetadata.UnknownCommandName);
        fact.TaskId.ShouldBeNull();
        fact.SurfaceOrigin.ShouldBe("api");
        response.Headers.Contains("X-Hexalith-Task-Id").ShouldBeFalse();
        response.Headers.GetValues("X-Correlation-Id").Single().ShouldBe(fact.CorrelationId);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("type").GetString().ShouldBe(ChatBotProblemTypes.AuthorizationDenied);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(fact.ReasonCode);
        problem.RootElement.GetProperty("category").GetString().ShouldBe(forbidden ? "authorization_denied" : "authentication_failure");
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.RootElement.GetProperty("clientAction").GetString().ShouldBe(forbidden ? "request-access" : "authenticate");
        problem.RootElement.GetProperty("correlationId").GetString().ShouldBe(fact.CorrelationId);
        problem.RootElement.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        string safeOutput = body + JsonSerializer.Serialize(fact);
        foreach (string sentinel in new[] { "payload-tenant", "payload-actor", "restricted-project-sentinel", "raw-secret", "unsafe-secret", "invalid-bearer-token", "payload-secret" })
        {
            safeOutput.ShouldNotContain(sentinel);
        }
        // The fact names the signed workload subject without projecting stripped human tenant authority;
        // the public denial discloses neither.
        body.ShouldNotContain("credential-tenant");
        body.ShouldNotContain("actor-credential-tenant");
        if (forbidden)
        {
            response.Headers.WwwAuthenticate.ShouldBeEmpty();
        }
        else
        {
            response.Headers.WwwAuthenticate.ShouldHaveSingleItem().Scheme.ShouldBe("Bearer");
        }
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        failureCounter.Tenants.ShouldBe([fact.TenantId]);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAnswerTypedDependencyUnavailableWhenBoundaryDenialAuditFails()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { AuthorizationFailureException = new InvalidOperationException("restricted-audit-backend") };
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(null, dispatcher, auditWriter, idempotencyStore: idempotency)
            .WithWebHostBuilder(builder => builder.ConfigureServices(
                services => services.AddSingleton<IAuthorizationFailureCounter>(failureCounter)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "restricted-project-sentinel"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        // An audit outage keeps the denial fail-closed but answers the gateway's typed, retryable outcome, never an
        // untyped host failure. The fact was attempted once; nothing is counted, reserved or dispatched.
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.RootElement.GetProperty("category").GetString().ShouldBe("internal_error");
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        problem.RootElement.GetProperty("correlationId").GetString().ShouldBe(fact.CorrelationId);
        response.Headers.GetValues("X-Correlation-Id").Single().ShouldBe(fact.CorrelationId);
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        response.Headers.GetValues("X-Hexalith-Task-Id").Single().ShouldBe(fact.TaskId);
        problem.RootElement.GetProperty("taskId").GetString().ShouldBe(fact.TaskId);
        body.ShouldNotContain("restricted-audit-backend");
        body.ShouldNotContain("restricted-project-sentinel");
        failureCounter.Tenants.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldBindSignedHumanBeforeOrdinaryDomainAuthorityDenial()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new SystemClock());
        IAuthenticationStage authentication = TrustedAuthorityBoundaryProxy.Create<IAuthenticationStage>(new ClaimsAuthenticationStage(), static _ => { });
        using WebApplicationFactory<Program> factory = GatewayFactory(null, dispatcher, auditWriter,
            idempotencyStore: idempotency, commandAllowlist: new ChatBotSpineCommandAllowlist())
            .WithWebHostBuilder(builder =>
            {
                ChatBotSignedBearerFixture.Configure(builder);
                builder.ConfigureServices(services => services.AddSingleton(authentication));
            });
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = CommandSubmissionRequest("signed-control-tenant", "restricted-project-sentinel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ChatBotSignedBearerFixture.CreateToken("signed-control-tenant"));

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // The actual bearer handler and human policy admit this credential to the real domain authentication stage.
        // No owner persona or successful authority grant is supplied, so ordinary domain admission remains closed.
        ((TrustedAuthorityBoundaryProxy)(object)authentication).Calls.ShouldBe([nameof(IAuthenticationStage.AuthenticateAsync)]);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.ShouldHaveSingleItem();
        fact.TenantId.ShouldBe("signed-control-tenant");
        fact.ActorId.ShouldBe("actor-signed-control-tenant");
        fact.CommandType.ShouldBe(nameof(RecordGovernedNote));
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        fact.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        body.ShouldNotContain("signed-control-tenant");
        body.ShouldNotContain("restricted-project-sentinel");
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldRejectCrossTenantTargetBeforeDispatchAndRecordMetadataOnlyAuditFact()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-beta",
                    "restricted-project-sentinel-C:\\\\secret\\\\item-/tmp/raw-exception"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        auditWriter.AuthorizationFailures.Count.ShouldBe(1);
        ChatBotAuthorizationFailureAuditFact fact = auditWriter.AuthorizationFailures.Single();
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("actor-alpha");
        fact.CommandType.ShouldBe("RecordGovernedNote");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.TenantMismatch);
        fact.CorrelationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        fact.TaskId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("authorization_denied");
        root.GetProperty("code").GetString().ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("tenant-beta", Case.Insensitive);
        body.ShouldNotContain("restricted-project-sentinel", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldRefuseInvalidTransitionWhenAttemptRecordingIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        RecordingAttemptSink attempts = new(available: false);
        InMemoryCoarseIdempotencyStore identities = new(new SystemClock());
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            replayQueue,
            alertSink,
            idempotencyStore: identities,
            lifecycleTransitionGuard: new FixedLifecycleTransitionGuard(
                LifecycleTransitionValidation.Invalid(new LifecycleTransitionDefinition("Received", "Associated"))))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest(
                    "tenant-alpha",
                    "payload-sentinel-C:\\\\secret\\\\item-/tmp/raw-exception"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.ShouldBeEmpty();
        replayQueue.Intents.ShouldBeEmpty();
        alertSink.Alerts.ShouldBeEmpty();
        identities.Records.ShouldBeEmpty();
        attempts.Records.ShouldBeEmpty();

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("conflict");
        root.GetProperty("code").GetString().ShouldBe(LifecycleTransitionReasonCodes.InvalidTransition);
        root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("protected-attempt-backend-sentinel");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("payload-sentinel", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldFailClosedWhenPreCommitAuditIsUnavailable()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PreCommitResult = AuditWriteResult.Unavailable() };
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            replayQueue,
            alertSink);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(
                CommandSubmissionRequest("tenant-alpha", "allowed-resource-C:\\\\secret\\\\item-/tmp/raw-exception"),
                TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        dispatcher.DispatchCount.ShouldBe(0);
        auditWriter.Envelopes.Count.ShouldBe(1);
        auditWriter.Envelopes[0].Phase.ShouldBe(AuditCommitPhase.PreCommit);
        replayQueue.Intents.Count.ShouldBe(1);
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        replayQueue.Intents[0].ReasonCode.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        alertSink.Alerts.Count.ShouldBe(1);
        alertSink.Alerts[0].Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument problem = JsonDocument.Parse(body);
        JsonElement root = problem.RootElement;
        root.GetProperty("category").GetString().ShouldBe("internal_error");
        root.GetProperty("code").GetString().ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
        root.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        root.GetProperty("clientAction").GetString().ShouldBe("retry-later");
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("allowed-resource", Case.Insensitive);
        body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
        body.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public async Task CommandGatewayApi_ShouldAcceptAndQueueReconciliationWhenPostCommitAuditFails()
    {
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter auditWriter = new() { PostCommitResult = AuditWriteResult.Unavailable("post_commit_sink_unavailable") };
        InMemoryAuditReplayIntentQueue replayQueue = new();
        InMemoryOperatorAlertSink alertSink = new();
        InMemoryOperationStatusStore operationStatusStore = new();
        using WebApplicationFactory<Program> factory = GatewayFactory(
            tenantId: "tenant-alpha",
            dispatcher,
            auditWriter,
            replayQueue,
            alertSink,
            operationStatusStore);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .SendAsync(CommandSubmissionRequest("tenant-alpha", "allowed-resource"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        dispatcher.DispatchCount.ShouldBe(1);
        auditWriter.Envelopes.Select(static envelope => envelope.Phase).ShouldBe(
            [AuditCommitPhase.PreCommit, AuditCommitPhase.PostCommit]);
        replayQueue.Intents.Count.ShouldBe(1);
        replayQueue.Intents[0].Kind.ShouldBe(AuditReplayIntentKind.PostCommitAuditReconciliation);
        replayQueue.Intents[0].ReasonCode.ShouldBe("post_commit_sink_unavailable");
        alertSink.Alerts.Count.ShouldBe(1);
        alertSink.Alerts[0].Kind.ShouldBe(OperatorAlertKind.PostCommitAuditReconciliationRequired);
        alertSink.Alerts[0].ReasonCode.ShouldBe("post_commit_sink_unavailable");

        OperationStatusRecord? status = await operationStatusStore
            .TryGetAsync("tenant-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAY", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        status.ShouldNotBeNull();
        status.AuditStatus.ShouldBe(OperationStatusRecord.AuditReconciling);

        string body = await response.Content
            .ReadAsStringAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        using JsonDocument accepted = JsonDocument.Parse(body);
        JsonElement root = accepted.RootElement;
        root.GetProperty("commandId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        root.GetProperty("correlationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        root.GetProperty("taskId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        body.ShouldNotContain("tenant-alpha", Case.Insensitive);
        body.ShouldNotContain("allowed-resource", Case.Insensitive);
    }

    private static WebApplicationFactory<Program> GatewayFactory(
        string? tenantId,
        RecordingDispatcher dispatcher,
        RecordingAuditWriter auditWriter,
        InMemoryAuditReplayIntentQueue? replayQueue = null,
        InMemoryOperatorAlertSink? alertSink = null,
        InMemoryOperationStatusStore? operationStatusStore = null,
        IIdempotencyStore? idempotencyStore = null,
        ILifecycleTransitionGuard? lifecycleTransitionGuard = null,
        ISpineCommandAllowlist? commandAllowlist = null,
        string? participantAuthority = null,
        IReadOnlyCollection<string>? projectOwners = null,
        AssociationCorrectionDependencyReadinessStatus? correctionDependencyReadiness = null,
        IServiceClientControlStateProvider? serviceClientControlStateProvider = null,
        IAiActorControlStateProvider? aiActorControlStateProvider = null,
        ICommandCapabilityControlStateProvider? commandCapabilityControlStateProvider = null,
        IAiActorRateLimitProvider? aiActorRateLimitProvider = null,
        IAiActorProposalHistory? aiActorProposalHistory = null,
        ICommandCapabilityRateLimitProvider? commandCapabilityRateLimitProvider = null,
        ICommandCapabilityCommandHistory? commandCapabilityCommandHistory = null,
        string? principalSubject = null,
        IReadOnlyCollection<Claim>? additionalClaims = null,
        Hexalith.ChatBot.Server.Gateway.Admission.IChatBotAdmissionEvidenceValidator? admissionEvidence = null)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        if (admissionEvidence is not null)
                        {
                            services.AddSingleton(admissionEvidence);
                        }
                        if (tenantId is not null)
                        {
                            services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                                new TestPrincipalStartupFilter(
                                    tenantId,
                                    participantAuthority,
                                    projectOwners,
                                    principalSubject,
                                    additionalClaims));
                        }

                        services.AddSingleton<ICommandDispatcher>(dispatcher);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        if (replayQueue is not null)
                        {
                            services.AddSingleton<IAuditReplayIntentQueue>(replayQueue);
                        }

                        if (alertSink is not null)
                        {
                            services.AddSingleton<IOperatorAlertSink>(alertSink);
                        }

                        if (operationStatusStore is not null)
                        {
                            services.AddSingleton<IOperationStatusStore>(operationStatusStore);
                        }

                        services.AddSingleton<IIdempotencyStore>(
                            idempotencyStore ?? new InMemoryCoarseIdempotencyStore(new SystemClock()));
                        if (lifecycleTransitionGuard is not null)
                        {
                            services.AddSingleton(lifecycleTransitionGuard);
                        }

                        services.AddSingleton<ISpineCommandAllowlist>(_ => commandAllowlist ?? new AllowAllSpineCommandAllowlist());
                        if (correctionDependencyReadiness is not null)
                        {
                            services.AddSingleton<IAssociationCorrectionDependencyReadiness>(
                                new FixedAssociationCorrectionDependencyReadiness(correctionDependencyReadiness));
                        }

                        if (serviceClientControlStateProvider is not null)
                        {
                            services.AddSingleton(serviceClientControlStateProvider);
                        }

                        if (aiActorControlStateProvider is not null)
                        {
                            services.AddSingleton(aiActorControlStateProvider);
                        }

                        if (commandCapabilityControlStateProvider is not null)
                        {
                            services.AddSingleton(commandCapabilityControlStateProvider);
                        }

                        if (aiActorRateLimitProvider is not null)
                        {
                            services.AddSingleton(aiActorRateLimitProvider);
                        }

                        if (aiActorProposalHistory is not null)
                        {
                            services.AddSingleton(aiActorProposalHistory);
                        }

                        if (commandCapabilityRateLimitProvider is not null)
                        {
                            services.AddSingleton(commandCapabilityRateLimitProvider);
                        }

                        if (commandCapabilityCommandHistory is not null)
                        {
                            services.AddSingleton(commandCapabilityCommandHistory);
                        }
                    }));

    private static WebApplicationFactory<Program> ParticipantResolutionGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        RecordingParticipantDirectory directory,
        IIdempotencyStore idempotencyStore)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TestPrincipalStartupFilter(tenantId));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IParticipantDirectory>(directory);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static WebApplicationFactory<Program> AssociationScoringGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        RecordingProjectDirectory directory,
        IIdempotencyStore idempotencyStore,
        IAiAssistanceProvider? ai = null,
        IAssociationProjectionStore? projections = null,
        IChatBotOwnerAuthorityProvider? owner = null,
        AssociationPolicyResolution? associationPolicy = null,
        string? workerOperation = null)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        services.AddSingleton<IChatBotAdmissionEvidenceValidator>(new SyntheticAssociationAdmissionValidator(
                            () => eventStore.AssociationEvents.Count));
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(workerOperation is null
                            ? new TestPrincipalStartupFilter(tenantId, additionalClaims: [new("eventstore:surface", "ui")])
                            : new TestPrincipalStartupFilter(tenantId, principalSubject: "service-account-cli-automation-client",
                                additionalClaims: ServiceClientGrantClaims("worker", workerOperation)));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IProjectDirectory>(directory);
                        services.AddSingleton<IAssociationPolicySource>(new TestAssociationPolicySource(
                            associationPolicy ?? AssociationPolicyResolution.Missing));
                        MailboxAssociationProjectionTestSource.RegisterCurrent(services);
                        if (projections is not null)
                        {
                            services.AddSingleton(projections);
                        }

                        if (owner is not null)
                        {
                            services.AddSingleton(owner);
                        }

                        if (ai is not null)
                        {
                            services.AddSingleton(ai);
                        }

                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static WebApplicationFactory<Program> AssociationCorrectionGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        IIdempotencyStore idempotencyStore,
        AssociationCorrectionDependencyReadinessStatus readiness,
        RecordingWorkflowRuntime? workflowRuntime = null,
        bool withInventory = true)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        var clock = new SystemClock();
                        var fixture = new AssociationCorrectionTestFixture(
                            clock,
                            tenantId,
                            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                            "01ARZ3NDEKTSV4RRFFQ69G5FBZ",
                            "project-alpha",
                            "project-beta",
                            "evidence:subject-match:sha256",
                            currentSourceVersion: 9);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        services.AddSingleton(fixture);
                        services.AddSingleton<IChatBotAdmissionEvidenceValidator>(fixture.AdmissionEvidence);
                        services.AddSingleton<IProjectDirectory>(new RecordingProjectDirectory(request =>
                            new(true, [.. request.Signals.Select(signal => new ProjectAssociationCandidateEvidence(
                                signal.ProjectId, signal.ProjectId, [signal]))], [])));
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                            new TestPrincipalStartupFilter(
                                tenantId,
                                projectOwners: ["project-alpha", "project-beta"],
                                additionalClaims: [new Claim("eventstore:surface", "ui")]));
                        services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(
                            MailboxAssociationSourceReader.ReaderKey,
                            fixture.StreamReader);
                        services.AddSingleton<IAssociationPolicySource>(
                            new TestAssociationPolicySource(AssociationPolicyResolution.Missing));
                        services.AddSingleton<ISystemClock>(clock);
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                        if (withInventory)
                        {
                            services.AddSingleton<ICorrectionImpactInventory>(new TestCorrectionImpactInventory(includesVector: true));
                        }
                        services.AddSingleton<ICorrectionPropagationWorkflowRuntime>(workflowRuntime ?? new RecordingWorkflowRuntime());
                        services.AddSingleton<IAssociationCorrectionDependencyReadiness>(
                            new FixedAssociationCorrectionDependencyReadiness(readiness));
                    }));

    private static WebApplicationFactory<Program> AiActionProposalGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        IIdempotencyStore idempotencyStore)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                            new TestPrincipalStartupFilter(tenantId, projectOwners: ["project-001"]));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static WebApplicationFactory<Program> LowRiskAiExecutionGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        IIdempotencyStore idempotencyStore,
        RecordingAiAssistanceProvider provider,
        bool lowRiskAllowed)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                            new TestPrincipalStartupFilter(tenantId, projectOwners: ["project-001"]));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ITenantAiPolicySnapshotProvider>(
                            new FixedTenantAiPolicySnapshotProvider(lowRiskAllowed));
                        services.AddSingleton<IAiAssistanceProvider>(provider);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static WebApplicationFactory<Program> ApprovedAiExecutionGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        IIdempotencyStore idempotencyStore,
        RecordingConversationWriter conversationWriter)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                            new TestPrincipalStartupFilter(tenantId, projectOwners: ["project-001"]));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<IConversationWriter>(conversationWriter);
                        services.AddSingleton<IRiskClassifier, Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticLegacyRiskClassifier>();
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static WebApplicationFactory<Program> OutboundDraftGatewayFactory(
        string tenantId,
        RecordingEventStoreGatewayClient eventStore,
        RecordingAuditWriter auditWriter,
        IIdempotencyStore idempotencyStore,
        IReadOnlyCollection<Claim> authorityClaims)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(
                builder => builder.ConfigureServices(
                    services =>
                    {
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                        Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                        services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(
                            new TestPrincipalStartupFilter(
                                tenantId,
                                projectOwners: ["project-alpha"],
                                additionalClaims: authorityClaims));
                        services.AddSingleton<IEventStoreGatewayClient>(eventStore);
                        services.AddSingleton<IAuditWriter>(auditWriter);
                        services.AddSingleton<IIdempotencyStore>(idempotencyStore);
                        services.AddSingleton<ISpineCommandAllowlist>(new ChatBotSpineCommandAllowlist());
                    }));

    private static async Task AssertCatalogBackedProblemAsync(
        WebApplicationFactory<Program> factory,
        HttpRequestMessage request,
        HttpStatusCode expectedStatus,
        string expectedCategory,
        string expectedCode,
        bool expectedRetryable,
        string expectedClientAction)
    {
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(expectedCode);

        using (factory)
        using (request)
        using (HttpClient client = factory.CreateClient())
        using (HttpResponseMessage response = await client
            .SendAsync(request, TestContext.Current.CancellationToken)
            .ConfigureAwait(true))
        {
            response.StatusCode.ShouldBe(expectedStatus);

            string body = await response.Content
                .ReadAsStringAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            using JsonDocument problem = JsonDocument.Parse(body);
            JsonElement root = problem.RootElement;
            root.GetProperty("title").GetString().ShouldBe(entry.Headline);
            root.GetProperty("message").GetString().ShouldBe(entry.Reason);
            root.GetProperty("category").GetString().ShouldBe(expectedCategory);
            root.GetProperty("code").GetString().ShouldBe(entry.Code);
            root.GetProperty("retryable").GetBoolean().ShouldBe(expectedRetryable);
            root.GetProperty("clientAction").GetString().ShouldBe(expectedClientAction);
            root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe(ChatBotDetailVisibility.MetadataOnly);

            body.ShouldNotContain("tenant-alpha", Case.Insensitive);
            body.ShouldNotContain("tenant-beta", Case.Insensitive);
            body.ShouldNotContain("payload-sentinel", Case.Insensitive);
            body.ShouldNotContain("restricted-project", Case.Insensitive);
            body.ShouldNotContain("/tmp/raw-exception", Case.Insensitive);
            body.ShouldNotContain("C:\\", Case.Insensitive);
        }
    }

    private static HttpRequestMessage CommandSubmissionRequest(string tenantId, string resourceName, string? origin = null)
    {
        string originProperty = string.IsNullOrWhiteSpace(origin)
            ? string.Empty
            : $"              \"origin\": {JsonSerializer.Serialize(origin)},\n";
        string payload =
            $$"""
            {
              "commandId": "01ARZ3NDEKTSV4RRFFQ69G5FAY",
              "commandType": "RecordGovernedNote",
              {{originProperty}}"command": {
                "tenantId": "{{tenantId}}",
                "noteId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "resourceName": "{{resourceName}}"
              },
              "requestSchemaVersion": "v1"
            }
            """;

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        return request;
    }

    private static HttpRequestMessage OutboundDraftSubmissionRequest(
        Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft? command = null,
        string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY")
    {
        object payload = new
        {
            commandId,
            commandType = nameof(Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft),
            origin = "ui",
            command = command ?? OutboundDraftCommand(),
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft OutboundDraftCommand()
        => new(
            "draft-001",
            "project-001",
            "actor-alpha",
            "actor-alpha",
            "conversation:conv-001",
            "source-message:msg-001",
            "item-001",
            ["recipient:party-001"],
            ["conversation:conv-001", "source-message:msg-001", "file:file-001"],
            "policy-snap-001",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            new Hexalith.ChatBot.Contracts.Commands.OutboundDraftContent(
                "Status update",
                "Governed draft content.",
                "text/plain"));

    private static HttpRequestMessage OutboundApprovalSubmissionRequest<TCommand>(
        TCommand command,
        string commandId)
        where TCommand : IChatBotCommand
    {
        object payload = new
        {
            commandId,
            commandType = command.GetType().Name,
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static HttpRequestMessage MailboxSourceDisableSubmissionRequest<TCommand>(TCommand command)
        where TCommand : IChatBotCommand
        => MailboxSourceControlSubmissionRequest(command, "01ARZ3NDEKTSV4RRFFQ69G5FAY", "01ARZ3NDEKTSV4RRFFQ69G5FAX");

    private static HttpRequestMessage MailboxSourceControlSubmissionRequest<TCommand>(
        TCommand command,
        string commandId,
        string taskId)
        where TCommand : IChatBotCommand
    {
        object payload = new
        {
            commandId,
            commandType = command.GetType().Name,
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static ContractApproveMailboxSourceDisable MailboxSourceDisableApprovalCommand()
        => new(
            "mailbox-disable-001",
            "controlled-mailbox-001",
            "mailbox-source-unsafe-activity",
            "policy-snapshot-mailbox-v1",
            ContractMailboxSourceControlState.Active,
            ContractMailboxSourceControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            MailboxSourceControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractSubmitMailboxSourceQuarantine MailboxSourceQuarantineSubmitCommand()
        => new(
            "mailbox-quarantine-001",
            "controlled-mailbox-001",
            "mailbox-source-unsafe-activity",
            "policy-snapshot-mailbox-v1",
            ContractMailboxSourceControlState.Active,
            ContractMailboxSourceControlState.Quarantined,
            4,
            "admin-requester",
            MailboxSourceControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractApproveMailboxSourceQuarantine MailboxSourceQuarantineApprovalCommand()
        => new(
            "mailbox-quarantine-001",
            "controlled-mailbox-001",
            "mailbox-source-unsafe-activity",
            "policy-snapshot-mailbox-v1",
            ContractMailboxSourceControlState.Active,
            ContractMailboxSourceControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            MailboxSourceControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static HttpRequestMessage ServiceClientControlSubmissionRequest<TCommand>(
        TCommand command,
        string commandId,
        string taskId)
        where TCommand : IChatBotCommand
    {
        object payload = new
        {
            commandId,
            commandType = command.GetType().Name,
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static ContractSubmitServiceClientDisable ServiceClientDisableSubmitCommand()
        => new(
            "service-client-disable-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-service-client-v1",
            ContractServiceClientControlState.Active,
            ContractServiceClientControlState.Disabled,
            4,
            "admin-requester",
            ServiceClientControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractApproveServiceClientDisable ServiceClientDisableApprovalCommand()
        => new(
            "service-client-disable-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-service-client-v1",
            ContractServiceClientControlState.Active,
            ContractServiceClientControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            ServiceClientControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractSubmitServiceClientQuarantine ServiceClientQuarantineSubmitCommand()
        => new(
            "service-client-quarantine-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-service-client-v1",
            ContractServiceClientControlState.Active,
            ContractServiceClientControlState.Quarantined,
            4,
            "admin-requester",
            ServiceClientControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractApproveServiceClientQuarantine ServiceClientQuarantineApprovalCommand()
        => new(
            "service-client-quarantine-001",
            "cli-automation-client",
            "service-client-unsafe-activity",
            "policy-snapshot-service-client-v1",
            ContractServiceClientControlState.Active,
            ContractServiceClientControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            ServiceClientControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static HttpRequestMessage CommandCapabilityControlSubmissionRequest<TCommand>(
        TCommand command,
        string commandId,
        string taskId)
        where TCommand : IChatBotCommand
    {
        object payload = new
        {
            commandId,
            commandType = command.GetType().Name,
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static ContractSubmitCommandCapabilityDisable CommandCapabilityDisableSubmitCommand()
        => new(
            "command-capability-disable-001",
            "RecordGovernedNote",
            "command-capability-unsafe-execution",
            "policy-snapshot-policy-admin-v1",
            ContractCommandCapabilityControlState.Active,
            ContractCommandCapabilityControlState.Disabled,
            4,
            "admin-requester",
            CommandCapabilityControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractApproveCommandCapabilityDisable CommandCapabilityDisableApprovalCommand()
        => new(
            "command-capability-disable-001",
            "RecordGovernedNote",
            "command-capability-unsafe-execution",
            "policy-snapshot-policy-admin-v1",
            ContractCommandCapabilityControlState.Active,
            ContractCommandCapabilityControlState.Disabled,
            5,
            "admin-requester",
            "admin-approver",
            CommandCapabilityControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractSubmitCommandCapabilityRateLimit CommandCapabilityRateLimitCommand()
        => new(
            "command-capability-rate-limit-001",
            "RecordGovernedNote",
            "command-capability-noisy-submissions",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 2,
            CommandCapabilityRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            CommandCapabilityRateLimitSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static HttpRequestMessage OutboundChannelRateLimitSubmissionRequest(
        ContractSubmitOutboundChannelRateLimit command,
        string commandId,
        string taskId)
        => CommandCapabilityControlSubmissionRequest(command, commandId, taskId);

    private static ContractSubmitOutboundChannelRateLimit OutboundChannelRateLimitCommand()
        => new(
            "outbound-channel-rate-limit-001",
            "adapter:mailbox-outbound",
            "outbound-channel-noisy-sends",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 200,
            OutboundChannelRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            OutboundChannelRateLimitSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static HttpRequestMessage AiActorControlSubmissionRequest<TCommand>(
        TCommand command,
        string commandId,
        string taskId)
        where TCommand : IChatBotCommand
    {
        object payload = new
        {
            commandId,
            commandType = command.GetType().Name,
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static HttpRequestMessage AiActorRateLimitSubmissionRequest(
        ContractSubmitAiActorRateLimit command,
        string commandId,
        string taskId)
        => AiActorControlSubmissionRequest(command, commandId, taskId);

    private static ContractSubmitAiActorRateLimit AiActorRateLimitCommand()
        => new(
            "ai-actor-rate-limit-001",
            "gpt-mediation-actor",
            "ai-actor-noisy-proposals",
            "policy-snapshot-policy-admin-v1",
            OldBudget: 0,
            NewBudget: 2,
            AiActorRateLimitWindow.RollingHour,
            4,
            "admin-requester",
            AiActorRateLimitSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractSubmitAiActorQuarantine AiActorQuarantineSubmitCommand()
        => new(
            "ai-actor-quarantine-001",
            "gpt-mediation-actor",
            "ai-actor-unsafe-proposals",
            "policy-snapshot-policy-admin-v1",
            ContractAiActorControlState.Active,
            ContractAiActorControlState.Quarantined,
            4,
            "admin-requester",
            AiActorControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static ContractApproveAiActorQuarantine AiActorQuarantineApprovalCommand()
        => new(
            "ai-actor-quarantine-001",
            "gpt-mediation-actor",
            "ai-actor-unsafe-proposals",
            "policy-snapshot-policy-admin-v1",
            ContractAiActorControlState.Active,
            ContractAiActorControlState.Quarantined,
            5,
            "admin-requester",
            "admin-approver",
            AiActorControlSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static RequestOutboundSendApproval OutboundApprovalRequestCommand()
        => new(
            "approval-001",
            "draft-001",
            "project-001",
            "actor-alpha",
            "conversation:conv-001",
            "source-message:msg-001",
            "item-001",
            ["recipient:party-001"],
            ["conversation:conv-001", "source-message:msg-001", "file:file-001"],
            "policy-snap-001",
            "metadata_only",
            nameof(ExecuteApprovedOutboundDraft),
            "chatbot-spine.v1",
            "outbound-send-approved-pending-adapter",
            new OutboundApprovalContentSnapshot(
                new OutboundDraftContent("Status update", "Governed draft content.", "text/plain"),
                null,
                "metadata_only",
                null),
            SenderAuthorityClass.AuthenticatedUserSend,
            ApprovalEvidenceFreshness.Fresh,
            1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    private static DecideOutboundApproval OutboundApprovalDecisionCommand()
        => new(
            "approval-001",
            "draft-001",
            "project-001",
            ApprovalDecisionKind.Approve,
            "decision-001",
            2,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            new OutboundDraftContent("Status update", "Approved governed content.", "text/plain"));

    private static ExecuteApprovedOutboundDraft OutboundSendCommand(string sendId)
        => new(
            sendId,
            "approval-001",
            "draft-001",
            "project-001",
            "actor-alpha",
            "actor-alpha",
            "conversation:conv-001",
            "source-message:msg-001",
            "item-001",
            ["recipient:party-001"],
            ["conversation:conv-001", "source-message:msg-001", "file:file-001"],
            "policy-snap-001",
            nameof(ExecuteApprovedOutboundDraft),
            "chatbot-spine.v1",
            SenderAuthorityClass.AuthenticatedUserSend,
            ApprovalEvidenceFreshness.Fresh,
            3,
            1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW");

    [Fact]
    public async Task CorrectionUsesCurrentOptInAndCommittedReceiptRequiresBothProjectsForReplayAndCompetition()
    {
        const string tenant = "tenant-alpha";
        const string retry = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
        var token = TestContext.Current.CancellationToken;
        var store = new RecordingEventStoreGatewayClient();
        var attempts = new RecordingAttemptSink();
        var values = new TenantPolicyChangeSet([.. TenantPolicySchema.DefaultM0Values.Where(value =>
            value.KnobId != TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled),
            new TenantPolicyValue(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, BoolValue: true)]);
        var current = new TestAssociationPolicySource(AssociationPolicyFixture.Create(tenant, "policy-current",
            DateTimeOffset.UtcNow.AddMinutes(-1), values, evaluationRunReference: "evaluation-current"));
        using var factory = AssociationCorrectionGatewayFactory(tenant, store, new RecordingAuditWriter(),
            new InMemoryCoarseIdempotencyStore(new SystemClock()), AssociationCorrectionDependencyReadinessStatus.Ready)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotAttemptSink>(attempts).AddSingleton<IAssociationPolicySource>(current)));
        using HttpClient client = factory.CreateClient();
        using var response = await client.SendAsync(AssociationCorrectionSubmissionRequest(), token);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(token));
        var admitted = factory.Services.GetRequiredService<AssociationCorrectionTestFixture>().Admitted.ShouldNotBeNull();
        var scope = admitted.Actor.Principal.ShouldBeOfType<ChatBotAuthorityPrincipal>().ScoringReceiptScope.ShouldNotBeNull();
        var proof = store.Submitted.ShouldHaveSingleItem().Payload.GetProperty("DecisionAudit")
            .Deserialize<AssociationDecisionAudit>().ShouldNotBeNull();
        proof.CorrectionEvidenceEnabled.ShouldBeTrue();
        proof.CorrectionPolicyVersion.ShouldBe("policy-current");
        proof.NoteReference.ShouldBe($"correction-rationale:{proof.EnvelopeId}");
        var receipt = new ChatBotCommittedReceipt(tenant, proof.ActorId, nameof(CorrectEmailProjectAssociation),
            scope, ChatBotReceiptFingerprint.Create(admitted), proof.ExpectedRevision + 1, new()
            {
                CommandId = proof.EnvelopeId, OperationId = proof.EnvelopeId, CorrelationId = proof.CorrelationId,
                AcceptedAt = proof.CheckedAt, LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Correcting,
                ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted,
            }, proof.AuthorityDigest, proof.DecisionSlotId);

        await VerifyReceiptAsync(receipt, HttpStatusCode.Accepted, HttpStatusCode.Conflict);
        var single = scope.Where(item => item.ResourceId != "project-alpha").ToArray();
        await VerifyReceiptAsync(receipt with { AuthorityScope = single, ScoringScopeDigest = AssociationRoutingAudit.Digest(single) },
            HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        store.Submitted.Count.ShouldBe(1);

        async Task VerifyReceiptAsync(ChatBotCommittedReceipt stored, HttpStatusCode replayStatus, HttpStatusCode conflictStatus)
        {
            var reader = new SyntheticCommittedReceiptReader(stored);
            using var bound = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotCommittedReceiptReader>(reader)));
            using var retryClient = bound.CreateClient();
            using var duplicate = await retryClient.SendAsync(AssociationCorrectionSubmissionRequest(
                commandId: retry, rationale: "Safe  metadata-only correction rationale."), token).ConfigureAwait(false);
            string body = await duplicate.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            duplicate.StatusCode.ShouldBe(replayStatus, body);
            reader.Reads.ShouldHaveSingleItem().Operation.ShouldBe(proof.DecisionSlotId);
            if (replayStatus == HttpStatusCode.Accepted)
            {
                using var replayed = JsonDocument.Parse(body);
                replayed.RootElement.GetProperty("commandId").GetString().ShouldBe(proof.EnvelopeId);
            }

            using var competition = await retryClient.SendAsync(AssociationCorrectionSubmissionRequest(
                commandId: retry, rationale: "Different rationale."), token).ConfigureAwait(false);
            competition.StatusCode.ShouldBe(conflictStatus, await competition.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            if (conflictStatus == HttpStatusCode.Conflict)
            {
                attempts.Records.Last().EvidenceReferences.ShouldContain($"original:{proof.EnvelopeId}");
            }
        }
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("stale-revision")]
    [InlineData("policy-changed")]
    [InlineData("project-alpha")]
    [InlineData("project-beta")]
    public async Task CorrectionChecksCurrentDirectoryCaptureAndPermissionsBeforeReservation(string scenario)
    {
        var store = new RecordingEventStoreGatewayClient();
        var audit = new RecordingAuditWriter();
        var reservations = new AlwaysConflictingIdempotencyStore();
        var owner = new SyntheticOwnerAuthorityProvider(new SystemClock());
        var policy = new TestAssociationPolicySource(AssociationPolicyResolution.Missing);
        var directory = new RecordingProjectDirectory(request =>
        {
            owner.Allows = grant => grant.Owner != "Projects" || grant.ResourceId != scenario;
            if (scenario == "policy-changed")
            {
                policy.Resolution = AssociationPolicyFixture.Create("tenant-alpha", "other-policy",
                    DateTimeOffset.UtcNow.AddMinutes(-1), new TenantPolicyChangeSet(TenantPolicySchema.DefaultM0Values));
            }
            return scenario == "archived" ? new(true, [], []) : new(true, [.. request.Signals.Select(signal =>
                new ProjectAssociationCandidateEvidence(signal.ProjectId, signal.ProjectId, [signal]))], []);
        });
        using var factory = AssociationCorrectionGatewayFactory("tenant-alpha", store, audit, reservations,
            AssociationCorrectionDependencyReadinessStatus.Ready)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(owner).AddSingleton<IProjectDirectory>(directory)
                    .AddSingleton<IAssociationPolicySource>(policy).AddSingleton<IChatBotAttemptSink>(new RecordingAttemptSink())));
        using HttpClient client = factory.CreateClient();
        using var request = AssociationCorrectionSubmissionRequest(revision: scenario == "stale-revision" ? 8 : 9);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(scenario is "project-alpha" or "project-beta"
            ? HttpStatusCode.Forbidden : HttpStatusCode.Conflict, body);
        if (scenario != "stale-revision") { directory.Request.ShouldNotBeNull(); }
        body.ShouldNotContain("project-beta");
        reservations.Admissions.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        store.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task CurrentCorrectionWithWrongFingerprintNeverReservesAnOperation()
    {
        var store = new RecordingEventStoreGatewayClient();
        var audit = new RecordingAuditWriter();
        var attempts = new RecordingAttemptSink();
        var reservations = new AlwaysConflictingIdempotencyStore();
        using var factory = AssociationCorrectionGatewayFactory("tenant-alpha", store, audit, reservations,
            AssociationCorrectionDependencyReadinessStatus.Ready)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotAttemptSink>(attempts)));
        using HttpClient client = factory.CreateClient();
        using var request = AssociationCorrectionSubmissionRequest("wrong-fingerprint");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, body);
        body.ShouldContain(ChatBotMessageCodes.AssociationStaleEvidence);
        body.ShouldNotContain("wrong-fingerprint");
        reservations.Admissions.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        store.Submitted.ShouldBeEmpty();
        attempts.Records.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationStaleEvidence);
    }

    private static HttpRequestMessage AssociationCorrectionSubmissionRequest(string fingerprint = "evidence:subject-match:sha256",
        string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", string rationale = "Safe metadata-only correction rationale.",
        long revision = 9)
    {
        CorrectEmailProjectAssociation command = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FBZ",
            "project-alpha",
            "project-beta",
            AssociationCorrectionKind.ProjectReassignment,
            rationale,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            fingerprint,
            revision,
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", revision),
            ExpectedRevision = revision,
        };
        object payload = new
        {
            commandId,
            commandType = nameof(CorrectEmailProjectAssociation),
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static HttpRequestMessage MailboxIntakeSubmissionRequest(string commandId, string intakeId)
    {
        string payload =
            $$"""
            {
              "commandId": "{{commandId}}",
              "commandType": "CaptureMailboxMessageIntake",
              "origin": "mailbox",
              "command": {
                "intakeId": "{{intakeId}}",
                "source": {
                  "providerMessageId": "graph-message-001",
                  "internetMessageId": "<message-001@example.test>",
                  "conversationId": "graph-conversation-001",
                  "threadId": "graph-thread-001",
                  "mailboxId": "controlled-mailbox-001",
                  "sender": {
                    "address": "sender@example.test",
                    "displayName": "Sender"
                  },
                  "receivedAt": "2026-05-30T10:15:00+00:00",
                  "sentAt": "2026-05-30T10:10:00+00:00",
                  "createdAt": "2026-05-30T10:05:00+00:00",
                  "sourceTimezone": "UTC",
                  "sourceContext": "graph-message-v1",
                  "sourceSchemaVersion": 1
                },
                "recipients": [
                  {
                    "address": "project@example.test",
                    "displayName": "Project",
                    "kind": "to"
                  }
                ],
                "attachments": [
                  {
                    "providerAttachmentId": "attachment-001",
                    "name": "evidence.pdf",
                    "contentType": "application/pdf",
                    "sizeInBytes": 1024
                  }
                ],
                "consentBasis": {
                  "subjectKinds": [
                    "external-participant",
                    "retained-content",
                    "attachment"
                  ],
                  "basis": "legitimate-interests",
                  "purpose": "mailbox-intake-preservation",
                  "policyVersion": "consent-policy-v1",
                  "retentionClass": "source-email-metadata",
                  "evidenceReference": "sha256:consentbasisref001",
                  "recordStatus": "active",
                  "consentRecordRef": "consent-record-001"
                },
                "dataClassContract": {
                  "contractVersion": "a6-mailbox-source-contract.v1",
                  "inventoryVersion": "data-class-inventory-v1",
                  "approvalStatus": "approved-current",
                  "approvalRef": "a6-approval-ref-001",
                  "sourceEmailDataClassId": "source-email-metadata",
                  "attachmentDataClassId": "attachments",
                  "retentionClassId": "source-email-metadata",
                  "retentionWindowDays": 365,
                  "legalHoldActive": false,
                  "redactionSensitivity": "restricted",
                  "deletionBehavior": "key-shred",
                  "exportEligibility": "redacted-export",
                  "survivingMetadataPolicyRef": "surviving-metadata:audit-tombstone-v1",
                  "tenantPartitionPolicyRef": "tenant-partition:server-bound-v1"
                }
              },
              "requestSchemaVersion": "v1"
            }
            """;

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        return request;
    }

    private static HttpRequestMessage AiActionProposalSubmissionRequest()
    {
        ProposeAIAction command = new(
            "project-001",
            "task-intent-001",
            "graph-message-001",
            "requester-001",
            "Project.AppendConversationMessage",
            "project-conversation",
            8,
            ["message:offset:001"],
            ["project:project-001"],
            [],
            "policy-snapshot-4-3",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "transition-001",
            SourceConversationItemId: "conversation-item-001",
            ProposedActionClasses:
            [
                AiActionRiskActionClass.InvokesTools,
                AiActionRiskActionClass.ExposesFiles,
                AiActionRiskActionClass.ModifiesState,
                AiActionRiskActionClass.ActsOnBehalf,
                AiActionRiskActionClass.CreatesTasks,
                AiActionRiskActionClass.SendsExternal,
            ]);
        object payload = new
        {
            commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            commandType = nameof(ProposeAIAction),
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static ExecuteLowRiskAIAssistance LowRiskAiExecutionCommand()
        => new(
            "project-001",
            "ai-proposal-001",
            "task-intent-001",
            "graph-message-001",
            "party-001",
            LowRiskAiAssistanceKind.SummarizeVisibleContext,
            "context-package-001",
            "v1",
            "metadata_only",
            "collaboration_input",
            "disabled",
            ["evidence-message-001", "evidence-attachment-001"],
            ["evidence-message-001", "evidence-attachment-001"],
            ["redacted", "policy-denied"],
            8,
            "policy-snap-001",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "ai-execution-001",
            "transition-001",
            SourceConversationItemId: "conversation-item-001");

    private static HttpRequestMessage LowRiskAiExecutionSubmissionRequest()
    {
        object payload = new
        {
            commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            commandType = nameof(ExecuteLowRiskAIAssistance),
            origin = "ui",
            command = LowRiskAiExecutionCommand(),
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static HttpRequestMessage ApprovedAiExecutionSubmissionRequest(
        string commandName = "Project.AppendConversationMessage",
        string commandAllowlistVersion = "ai-action-command-allowlist.m0")
    {
        ExecuteApprovedAIAction command = new(
            "project-001",
            "ai-proposal-001",
            "approval:ai-proposal-001",
            "task-intent-001",
            "graph-message-001",
            "party-001",
            commandName,
            commandAllowlistVersion,
            10,
            9,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "ai-approved-execution-001",
            "approved-execution-transition-001",
            ["evidence-message-001"],
            ["project:project-001"],
            ["party-001"],
            SourceConversationItemId: "conversation-item-001",
            PolicySnapshotId: "policy-snap-001");
        object payload = new
        {
            commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            commandType = nameof(ExecuteApprovedAIAction),
            origin = "ui",
            command,
            requestSchemaVersion = "v1",
        };

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static HttpRequestMessage ParticipantResolutionSubmissionRequest(string intakeId = "01ARZ3NDEKTSV4RRFFQ69G5FBZ")
    {
        string payload =
            $$"""
            {
              "commandId": "01ARZ3NDEKTSV4RRFFQ69G5FAY",
              "commandType": "ResolveMailboxMessageParticipants",
              "origin": "mailbox",
              "command": {
                "resolutionId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "intakeId": {{JsonSerializer.Serialize(intakeId)}},
                "sourceMailboxId": "controlled-mailbox-001",
                "sourceParticipants": [
                  {
                    "sourceParticipantId": "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    "role": "sender",
                    "evidenceReference": "mailbox:intake:sender",
                    "evidenceFingerprint": "evidence-sha256-sender",
                    "addressEvidence": "sender@example.test",
                    "displayNameEvidence": "Sender Raw"
                  },
                  {
                    "sourceParticipantId": "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                    "role": "to",
                    "evidenceReference": "mailbox:intake:recipient:0",
                    "evidenceFingerprint": "evidence-sha256-recipient",
                    "addressEvidence": "unresolved@example.test",
                    "displayNameEvidence": "Unresolved Raw"
                  }
                ],
                "resolvedParticipants": [],
                "unresolvedParticipants": [],
                "resolutionKernelVersion": "participant-resolution.kernel.v1"
              },
              "requestSchemaVersion": "v1"
            }
            """;

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        return request;
    }

    private static HttpRequestMessage AssociationScoringSubmissionRequest(AssociationDeterministicSignal? signal,
        bool forgeResult = false, string? pendingOperationId = null, long? initialRevision = null, AssociationDeterministicSignal? alternative = null)
    {
        ScoreMailboxMessageAssociation command = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAB",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            signal is null ? [] : alternative is null ? [signal] : [signal, alternative],
            null,
            [],
            [],
            null,
            DeterministicAssociationScorer.LegacyKernelVersion,
            ExternalSender: null,
            StrictnessPolicy: new MailboxAuthenticityStrictnessPolicySnapshot(
                MailboxAuthenticityStrictness.Permissive,
                "mailbox-authenticity-strictness.m0.v1",
                "tenant-policy"),
            Authenticity: null);
        if (forgeResult)
        {
            command = command with
            {
                Result = new AssociationScoringResult(
                    1.0, AssociationThresholdBand.Auto, AssociationScoringOutcome.AutoAssociated, [AssociationReasonCode.RequiredEvidencePresent],
                    "caller-kernel", new DateTimeOffset(2026, 5, 31, 8, 0, 0, TimeSpan.Zero),
                    command.SourceMailboxId, command.IntakeId, command.SourceConversationId, command.SourceThreadId,
                    "01ARZ3NDEKTSV4RRFFQ69G5FAW", "metadata_only", "collaboration_input", "chatbot.association-scoring-result.v1",
                    RoutingReason: "forged-routing"),
            };
        }

        command = command with { PendingOperationId = pendingOperationId, ExpectedRevision = pendingOperationId is null ? initialRevision : 1 };

        var payload = new
        {
            commandId = pendingOperationId is null ? "01ARZ3NDEKTSV4RRFFQ69G5FAY" : "01ARZ3NDEKTSV4RRFFQ69G5FAD",
            commandType = nameof(ScoreMailboxMessageAssociation),
            origin = "mailbox",
            command = JsonSerializer.SerializeToNode(command, JsonSerializerOptions.Web)!.AsObject(),
            requestSchemaVersion = "v1",
        };

        if (forgeResult)
        {
            var result = payload.command["result"]!.AsObject();
            result["unsupportedOwnerReferences"] = new JsonObject
            {
                ["projectId"] = "forged-project",
                ["affectedResourceReferences"] = new JsonArray("project:forged-affected"),
                ["partyId"] = "forged-party",
            };
        }

        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        request.Headers.Add("X-Hexalith-Task-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8,
            "application/json");

        return request;
    }

    private static IReadOnlyList<Claim> ServiceClientGrantClaims(string surface, string allowedCommand)
        =>
        [
            new Claim("preferred_username", "service-account-cli-automation-client"),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.ServiceActorValue),
            new Claim(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, "cli-automation-client"),
            new Claim(ClaimsServiceClientGrantResolver.ServiceClientClassClaim, "cli-automation"),
            new Claim(ClaimsServiceClientGrantResolver.GrantIdClaim, "01ARZ3NDEKTSV4RRFFQ69G5FAV"),
            new Claim(ClaimsServiceClientGrantResolver.GrantTenantClaim, "tenant-alpha"),
            new Claim(ClaimsServiceClientGrantResolver.GrantExpiryClaim, "2099-06-01T13:00:00Z"),
            new Claim(ClaimsServiceClientGrantResolver.GrantScopeClaim, "notes.write"),
            new Claim(ClaimsServiceClientGrantResolver.GrantSurfaceClaim, surface),
            new Claim(ClaimsServiceClientGrantResolver.GrantCommandClaim, allowedCommand),
            new Claim(ClaimsServiceClientGrantResolver.CommandSetVersionClaim, "command-set-v1"),
            new Claim(ClaimsServiceClientGrantResolver.DelegatedUserIdClaim, "actor-alpha"),
            new Claim(ClaimsServiceClientGrantResolver.OAuthGrantEvidenceFingerprintClaim, "oauth-proof-01ARZ3NDEKTSV4RRFFQ69G5FAV"),
        ];

    private static IReadOnlyList<Claim> AiActorGrantClaims(string surface, string allowedCommand)
        =>
        [
            new Claim("preferred_username", "ai-gpt-mediation-actor"),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.AiActorValue),
            new Claim(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, "gpt-mediation-actor"),
            new Claim(ClaimsServiceClientGrantResolver.ServiceClientClassClaim, "ai-action-execution"),
            new Claim(ClaimsServiceClientGrantResolver.GrantIdClaim, "01ARZ3NDEKTSV4RRFFQ69G5FAV"),
            new Claim(ClaimsServiceClientGrantResolver.GrantTenantClaim, "tenant-alpha"),
            new Claim(ClaimsServiceClientGrantResolver.GrantExpiryClaim, "2099-06-01T13:00:00Z"),
            new Claim(ClaimsServiceClientGrantResolver.GrantScopeClaim, "notes.write"),
            new Claim(ClaimsServiceClientGrantResolver.GrantSurfaceClaim, surface),
            new Claim(ClaimsServiceClientGrantResolver.GrantCommandClaim, allowedCommand),
            new Claim(ClaimsServiceClientGrantResolver.CommandSetVersionClaim, "command-set-v1"),
            new Claim(ClaimsServiceClientGrantResolver.DelegatedUserIdClaim, "actor-alpha"),
            new Claim(ClaimsServiceClientGrantResolver.OAuthGrantEvidenceFingerprintClaim, "oauth-proof-01ARZ3NDEKTSV4RRFFQ69G5FAV"),
        ];

    private static IReadOnlyList<Claim> OutboundDraftAuthorityClaims(
        bool includeProjectAuthority = true,
        bool includeOutboundDraftScope = true,
        bool includeTenantPolicy = true)
    {
        List<Claim> claims = [];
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

        return claims;
    }

    private static IReadOnlyList<Claim> OutboundSendAuthorityClaims()
        =>
        [
            new Claim("requester_authority_class", "project-approver"),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
            new Claim(OutboundDraftAuthorityEvaluator.ProjectScopeClaim, "project-001:outbound-send"),
            new Claim(OutboundDraftAuthorityEvaluator.TenantOutboundPolicyClaim, "authenticated-user-send"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxIdClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.MailboxOwnerClaim, "mailbox-001"),
            new Claim(OutboundSendAuthorityEvaluator.OwnMailboxMailSendClaim, "true"),
        ];

    private static AssociationDeterministicSignal AssociationSignal(
        string projectId,
        double weight,
        AssociationSignalClass signalClass = AssociationSignalClass.ConversationThreadIdentifier)
        => new(
            signalClass,
            projectId,
            "mailbox:project-id",
            "hash-project",
            weight,
            RequiredForAutoAssociation: true);

    private sealed class TestPrincipalStartupFilter(
        string tenantId,
        string? participantAuthority = null,
        IReadOnlyCollection<string>? projectOwners = null,
        string? principalSubject = null,
        IReadOnlyCollection<Claim>? additionalClaims = null) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(
                    async (context, continuation) =>
                    {
                        List<Claim> claims =
                        [
                            new Claim("sub", string.IsNullOrWhiteSpace(principalSubject) ? "actor-alpha" : principalSubject),
                            new Claim("eventstore:tenant", tenantId),
                            new Claim("party", "party-alpha"),
                            new Claim("email", "sender@example.test"),
                        ];
                        if (additionalClaims?.Any(static claim =>
                            string.Equals(claim.Type, "requester_authority_class", StringComparison.Ordinal)) != true)
                        {
                            claims.Add(new Claim("requester_authority_class", "project-contributor"));
                        }

                        if (additionalClaims?.Any(static claim =>
                            string.Equals(claim.Type, ParticipantAuthorizationStage.ActorTypeClaim, StringComparison.Ordinal)) != true)
                        {
                            claims.Add(new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue));
                        }

                        foreach (string projectOwner in projectOwners is { Count: > 0 } ? projectOwners : ["project-alpha", "project-001", "project-002"])
                        {
                            claims.Add(new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, projectOwner));
                        }

                        if (!string.IsNullOrWhiteSpace(participantAuthority))
                        {
                            claims.Add(new Claim(ParticipantAuthorizationStage.ParticipantAuthorityClaim, participantAuthority));
                        }

                        if (additionalClaims is { Count: > 0 })
                        {
                            claims.AddRange(additionalClaims);
                        }

                        context.User = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
                        await continuation().ConfigureAwait(false);
                    });
                next(app);
            };
    }

    private sealed class FixedAssociationCorrectionDependencyReadiness(AssociationCorrectionDependencyReadinessStatus status)
        : IAssociationCorrectionDependencyReadiness
    {
        public AssociationCorrectionDependencyReadinessStatus Status { get; } = status;

        public bool IsProjectionInvalidationReady => Status.IsProjectionInvalidationReady;
    }

    private sealed class RecordingWorkflowRuntime : ICorrectionPropagationWorkflowRuntime
    {
        public List<CorrectionPropagationRequest> Scheduled { get; } = [];

        public bool IsAvailable => true;

        public ValueTask ScheduleAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
        {
            Scheduled.Add(request);
            return ValueTask.CompletedTask;
        }

        public ValueTask<CorrectionPropagationWorkflowRuntimeStatus> CheckAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(new CorrectionPropagationWorkflowRuntimeStatus(
                true,
                "available",
                CorrectionPropagationWorkflowFailureCodes.None,
                DateTimeOffset.UtcNow));
    }

    private sealed class RecordingParticipantDirectory : IParticipantDirectory
    {
        private readonly List<ParticipantDirectoryLookup> _lookups = [];

        public Exception? Failure { get; init; }

        public IReadOnlyList<ParticipantDirectoryLookup> Lookups => _lookups;

        public ValueTask<ParticipantDirectoryResolution> ResolveEmailEvidenceAsync(
            ParticipantDirectoryLookup lookup,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _lookups.Add(lookup);
            if (Failure is not null)
            {
                throw Failure;
            }

            if (string.Equals(lookup.SourceParticipantId, "01ARZ3NDEKTSV4RRFFQ69G5FAZ", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(ParticipantDirectoryResolution.FromResolved(
                    new ResolvedMailboxParticipantReference(
                        lookup.SourceParticipantId,
                        "tenant-alpha:parties:party-001",
                        "tenant-alpha",
                        lookup.EvidenceReference,
                        lookup.EvidenceFingerprint,
                        ParticipantResolutionStatus.Resolved)));
            }

            return ValueTask.FromResult(ParticipantDirectoryResolution.FromUnresolved(
                lookup,
                ParticipantResolutionBlockedReason.NotFound));
        }
    }

    private sealed class RecordingProjectDirectory(Func<ProjectDirectoryAssociationRequest, ProjectDirectoryAssociationResult> resolve, bool delay = false, bool delayRefresh = false) : IProjectDirectory
    {
        private int _lookups;

        internal RecordingProjectDirectory(ProjectDirectoryAssociationResult result, bool delay = false, bool delayRefresh = false) : this(_ => result, delay, delayRefresh) { }

        public ProjectDirectoryAssociationRequest? Request { get; private set; }

        public CancellationToken LookupToken { get; private set; }

        public async ValueTask<ProjectDirectoryAssociationResult> FindAuthorizedCandidatesAsync(
            ProjectDirectoryAssociationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            LookupToken = cancellationToken;
            if (delay)
            {
                if (Interlocked.Increment(ref _lookups) != (delayRefresh ? 2 : 1))
                {
                    return new(true, [new("project-001", "Roadmap", request.Signals)], []);
                }
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }

            return resolve(request);
        }
    }

    private sealed class TestAssociationPolicySource(AssociationPolicyResolution resolution) : IAssociationPolicySource
    {
        internal AssociationPolicyResolution Resolution { get; set; } = resolution;

        public ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Resolution);
        }
    }

    private sealed class FixedTenantAiPolicySnapshotProvider(bool lowRiskAllowed) : ITenantAiPolicySnapshotProvider
    {
        /// <summary>Counts policy reads so admission-order assertions observe the actual dependency call.</summary>
        public int CallCount { get; private set; }

        public ValueTask<TenantAiPolicySnapshot?> TryGetAsync(
            string tenantId,
            string projectId,
            string? requestedPolicySnapshotId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            ArgumentException.ThrowIfNullOrWhiteSpace(requestedPolicySnapshotId);
            TenantAiPolicySnapshot snapshot = new(
                tenantId,
                1,
                requestedPolicySnapshotId,
                lowRiskAllowed,
                "read-only",
                ["summarize-visible-context", "explain-visible-evidence"],
                IsFresh: true,
                IsValid: true);
            return ValueTask.FromResult<TenantAiPolicySnapshot?>(snapshot);
        }
    }

    private sealed class RecordingAiAssistanceProvider : IAiAssistanceProvider
    {
        public int ExecuteCount { get; private set; }

        public AiAssistanceProviderRequest? LastRequest { get; private set; }

        public ValueTask<LowRiskAiAssistanceExecutionRecord> ExecuteAsync(
            AiAssistanceProviderRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExecuteCount++;
            LastRequest = request;
            return ValueTask.FromResult(new LowRiskAiAssistanceExecutionRecord(
                request.ExecutionId,
                request.ProposalId,
                request.AssistanceKind,
                "success",
                "deterministic-test",
                "deterministic-test.v1",
                new DateTimeOffset(2026, 6, 1, 8, 20, 40, TimeSpan.Zero),
                request.SourceEvidenceReferences,
                request.ContextPackageId,
                request.ContextPackageVersion,
                request.ContextRedactionState,
                request.PolicySnapshotId,
                request.PolicyReasonCode,
                request.AuditOperationId,
                "available",
                request.CorrelationId,
                "metadata_only",
                "summary_available",
                "none"));
        }
    }

    private sealed class RecordingConversationWriter : IConversationWriter
    {
        public int PrepareCount { get; private set; }

        public ApprovedAiConversationAppendRequest? LastRequest { get; private set; }

        public ValueTask<ConversationAppendResult> PrepareAppendConversationMessageAsync(
            ApprovedAiConversationAppendRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PrepareCount++;
            LastRequest = request;
            return ValueTask.FromResult(new ConversationAppendResult(
                "success",
                "available",
                "metadata_only",
                "none"));
        }
    }

    private static object ReduceAssociation(SubmitCommandRequest request, GovernedOperationState? state = null)
    {
        var command = request.Payload.Deserialize<ScoreMailboxMessageAssociation>().ShouldNotBeNull();
        var envelope = new CommandEnvelope(request.MessageId, request.Tenant, request.Domain, request.AggregateId,
            request.CommandType, JsonSerializer.SerializeToUtf8Bytes(request.Payload), request.CorrelationId!,
            null, request.Extensions!["actorId"], request.Extensions);
        return GovernedOperationAggregate.Handle(command, state, envelope).Events.ShouldHaveSingleItem();
    }

    private sealed class RecordingEventStoreGatewayClient(bool persistAssociation = false) : IEventStoreGatewayClient
    {
        private readonly List<SubmitCommandRequest> _submitted = [];

        public IReadOnlyList<SubmitCommandRequest> Submitted => _submitted;

        private readonly Dictionary<string, GovernedOperationState> _states = new(StringComparer.Ordinal);
        private GovernedOperationState StateFor(string aggregateId)
        {
            if (!_states.TryGetValue(aggregateId, out GovernedOperationState? aggregateState))
            {
                aggregateState = new GovernedOperationState();
                _states[aggregateId] = aggregateState;
            }

            return aggregateState;
        }

        internal void ReplayHistoricalScore(ProjectionEventDto record)
        {
            var scored = JsonSerializer.Deserialize<MailboxAssociationCandidatesGenerated>(record.Payload).ShouldNotBeNull();
            scored.Thresholds.ShouldBeNull();
            GovernedOperationState reset = new();
            reset.Apply(scored);
            _states[scored.AssociationId] = reset;
            Stream[0] = record;
            AssociationEvents[0] = scored;
        }

        public List<object> AssociationEvents { get; } = [];
        internal List<ProjectionEventDto> Stream { get; } = [];
        internal Dictionary<string, List<ProjectionEventDto>> StreamsByAggregate { get; } = new(StringComparer.Ordinal);
        internal Action<SubmitCommandRequest>? OnAccepted { get; init; }

        public Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            _submitted.Add(request);
            if (persistAssociation && (request.CommandType == nameof(ScoreMailboxMessageAssociation) ||
                request.CommandType == nameof(ReprocessEmailAssociation) ||
                request.CommandType == nameof(RetryMailboxIntake) ||
                AssociationDecisionInput.Supports(request.CommandType)))
            {
                GovernedOperationState aggregateState = StateFor(request.AggregateId);
                var envelope = new CommandEnvelope(request.MessageId, request.Tenant, request.Domain, request.AggregateId, request.CommandType,
                    JsonSerializer.SerializeToUtf8Bytes(request.Payload), request.CorrelationId!, null, request.Extensions!["actorId"], request.Extensions);
                var result = request.CommandType switch
                {
                    nameof(ScoreMailboxMessageAssociation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<ScoreMailboxMessageAssociation>()!, aggregateState, envelope),
                    nameof(AssociateEmailToProject) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<AssociateEmailToProject>()!, aggregateState, envelope),
                    nameof(RejectEmailProjectAssociation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<RejectEmailProjectAssociation>()!, aggregateState, envelope),
                    nameof(DeferEmailProjectAssociation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<DeferEmailProjectAssociation>()!, aggregateState, envelope),
                    nameof(ResumeEmailAssociationReview) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<ResumeEmailAssociationReview>()!, aggregateState, envelope),
                    nameof(SkipEmailAssociation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<SkipEmailAssociation>()!, aggregateState, envelope),
                    nameof(MarkEmailAssociationNeedsReview) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<MarkEmailAssociationNeedsReview>()!, aggregateState, envelope),
                    nameof(MarkEmailAssociationFailed) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<MarkEmailAssociationFailed>()!, aggregateState, envelope),
                    nameof(ReprocessEmailAssociation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<ReprocessEmailAssociation>()!, aggregateState, envelope),
                    nameof(RetryMailboxIntake) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<RetryMailboxIntake>()!, aggregateState, envelope),
                    nameof(AddWorkflowResolutionAnnotation) => GovernedOperationAggregate.Handle(request.Payload.Deserialize<AddWorkflowResolutionAnnotation>()!, aggregateState, envelope),
                    _ => throw new InvalidOperationException(),
                };
                if (!StreamsByAggregate.TryGetValue(request.AggregateId, out List<ProjectionEventDto>? aggregateStream))
                {
                    aggregateStream = [];
                    StreamsByAggregate[request.AggregateId] = aggregateStream;
                }
                foreach (var item in result.Events)
                {
                    byte[] bytes = JsonSerializer.SerializeToUtf8Bytes((object)item);
                    object committed = JsonSerializer.Deserialize(bytes, item.GetType()).ShouldNotBeNull();
                    switch (committed)
                    {
                        case MailboxAssociationScoringFailedClosed failed: aggregateState.Apply(failed); break;
                        case MailboxEmailAssociatedToProject associated: aggregateState.Apply(associated); break;
                        case MailboxAssociationCandidatesGenerated candidates: aggregateState.Apply(candidates); break;
                        case MailboxEmailAssociationConfirmed confirmed: aggregateState.Apply(confirmed); break;
                        case MailboxEmailAssociationRejected rejected: aggregateState.Apply(rejected); break;
                        case MailboxEmailAssociationDeferred deferred: aggregateState.Apply(deferred); break;
                        case MailboxEmailAssociationResumed resumed: aggregateState.Apply(resumed); break;
                        case MailboxEmailAssociationMarkedNeedsReview marked: aggregateState.Apply(marked); break;
                        case MailboxEmailAssociationSkipped skipped: aggregateState.Apply(skipped); break;
                        case MailboxEmailAssociationFailed assocFailed: aggregateState.Apply(assocFailed); break;
                        case MailboxEmailAssociationReprocessed reprocessed: aggregateState.Apply(reprocessed); break;
                        case MailboxIntakeRetryStarted retryStarted: aggregateState.Apply(retryStarted); break;
                        case MailboxAssociationAnnotated note: aggregateState.Apply(note); break;
                        default: throw new InvalidOperationException($"Unexpected association event {committed}.");
                    }
                    AssociationEvents.Add(committed);
                    ProjectionEventDto dto = new(item.GetType().FullName!, bytes, "json", aggregateStream.Count + 1,
                        DateTimeOffset.UtcNow, request.CorrelationId!, request.MessageId);
                    aggregateStream.Add(dto);
                    Stream.Add(dto);
                }
                OnAccepted?.Invoke(request);
            }

            return Task.FromResult(new SubmitCommandResponse(request.CorrelationId ?? request.MessageId));
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingDispatcher : ICommandDispatcher
    {
        public int DispatchCount { get; private set; }

        public ValueTask<ChatBotDispatchResult> DispatchAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DispatchCount++;
            return ValueTask.FromResult(new ChatBotDispatchResult(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero)));
        }
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        private readonly List<ChatBotAuthorizationFailureAuditFact> _authorizationFailures = [];
        private readonly List<AuditEnvelope> _envelopes = [];

        public IReadOnlyList<ChatBotAuthorizationFailureAuditFact> AuthorizationFailures => _authorizationFailures;

        public IReadOnlyList<AuditEnvelope> Envelopes => _envelopes;

        public AuditWriteResult PreCommitResult { get; init; } = AuditWriteResult.Success;

        public AuditWriteResult PostCommitResult { get; init; } = AuditWriteResult.Success;

        public Exception? AuthorizationFailureException { get; init; }

        public ValueTask RecordAuthorizationFailureAsync(ChatBotAuthorizationFailureAuditFact fact, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _authorizationFailures.Add(fact);
            return AuthorizationFailureException is null
                ? ValueTask.CompletedTask
                : ValueTask.FromException(AuthorizationFailureException);
        }

        public ValueTask<AuditWriteResult> RecordPreCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _envelopes.Add(envelope);
            return ValueTask.FromResult(PreCommitResult);
        }

        public ValueTask<AuditWriteResult> RecordPostCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _envelopes.Add(envelope);
            return ValueTask.FromResult(PostCommitResult);
        }
    }

    private sealed class AllowAllSpineCommandAllowlist : ISpineCommandAllowlist
    {
        public bool IsAllowed(string? commandType) => true;
    }

    private sealed class DenyAllSpineCommandAllowlist : ISpineCommandAllowlist
    {
        public bool IsAllowed(string? commandType) => false;
    }

    private sealed class FixedLifecycleTransitionGuard(LifecycleTransitionValidation result) : ILifecycleTransitionGuard
    {
        public LifecycleTransitionValidation ValidateCommandSubmission(ChatBotGatewayContext context)
            => result;

        public LifecycleTransitionValidation ResolveSkipTransition(LifecycleSkipTrigger trigger)
            => LifecycleTransitionValidation.Valid(new LifecycleTransitionDefinition("Received", "Skipped"));
    }

    private sealed class FixedServiceClientControlStateProvider(ContractServiceClientControlState state)
        : IServiceClientControlStateProvider
    {
        public ValueTask<ContractServiceClientControlState> GetControlStateAsync(
            string tenantId,
            string serviceClientId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(state);
        }
    }

    private sealed class FixedAiActorControlStateProvider(ContractAiActorControlState state)
        : IAiActorControlStateProvider
    {
        public ValueTask<ContractAiActorControlState> GetControlStateAsync(
            string tenantId,
            string aiActorRef,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(state);
        }
    }

    private sealed class FixedCommandCapabilityControlStateProvider(
        string disabledTenantId,
        string disabledCommandCapabilityRef) : ICommandCapabilityControlStateProvider
    {
        private readonly List<(string TenantId, string CommandCapabilityRef)> _requests = [];

        public IReadOnlyList<(string TenantId, string CommandCapabilityRef)> Requests => _requests;

        public ValueTask<ContractCommandCapabilityControlState> GetControlStateAsync(
            string tenantId,
            string commandCapabilityRef,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _requests.Add((tenantId, commandCapabilityRef));
            ContractCommandCapabilityControlState state =
                string.Equals(tenantId, disabledTenantId, StringComparison.Ordinal) &&
                string.Equals(commandCapabilityRef, disabledCommandCapabilityRef, StringComparison.Ordinal)
                    ? ContractCommandCapabilityControlState.Disabled
                    : ContractCommandCapabilityControlState.Active;
            return ValueTask.FromResult(state);
        }
    }

    private sealed class FixedAiActorRateLimitProvider(AiActorRateLimitState state) : IAiActorRateLimitProvider
    {
        public ValueTask<AiActorRateLimitState?> GetRateLimitAsync(
            string tenantId,
            string aiActorId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<AiActorRateLimitState?>(state);
        }
    }

    private sealed class FixedAiActorProposalHistory(IReadOnlyList<DateTimeOffset> recentAdmitted)
        : IAiActorProposalHistory
    {
        public ValueTask<IReadOnlyList<DateTimeOffset>> GetRecentAdmittedAsync(
            string tenantId,
            string aiActorId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(recentAdmitted);
        }
    }

    private sealed class FixedCommandCapabilityRateLimitProvider(
        string configuredTenantId,
        string configuredCommandCapabilityRef,
        CommandCapabilityRateLimitState state) : ICommandCapabilityRateLimitProvider
    {
        public ValueTask<CommandCapabilityRateLimitState?> GetRateLimitAsync(
            string tenantId,
            string commandCapabilityRef,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommandCapabilityRateLimitState? configured =
                string.Equals(tenantId, configuredTenantId, StringComparison.Ordinal) &&
                string.Equals(commandCapabilityRef, configuredCommandCapabilityRef, StringComparison.Ordinal)
                    ? state
                    : null;
            return ValueTask.FromResult(configured);
        }
    }

    private sealed class FixedCommandCapabilityCommandHistory(IReadOnlyList<DateTimeOffset> recentAdmitted)
        : ICommandCapabilityCommandHistory
    {
        public ValueTask<IReadOnlyList<DateTimeOffset>> GetRecentAdmittedAsync(
            string tenantId,
            string commandCapabilityRef,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(recentAdmitted);
        }
    }

    private sealed class AlwaysConflictingIdempotencyStore : IIdempotencyStore
    {
        public int Admissions { get; private set; }

        private static readonly DateTimeOffset ExpiresAt = new(2026, 6, 1, 8, 1, 0, TimeSpan.Zero);

        public ValueTask<CoarseIdempotencyDecision> RecordAdmissionAsync(
            ChatBotGatewayContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Admissions++;
            CoarseIdempotencyMetadata metadata = new(
                CoarseIdempotencyOperationClass.CommandExecution.Code,
                new string('a', 64),
                new string('b', 64),
                ExpiresAt);
            context.SetIdempotency(metadata);
            return ValueTask.FromResult(CoarseIdempotencyDecision.Conflict(metadata));
        }

        public ValueTask RecordOutcomeAsync(
            CoarseIdempotencyMetadata metadata,
            Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse outcome,
            CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        public ValueTask AbortAdmissionAsync(CoarseIdempotencyMetadata metadata, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
