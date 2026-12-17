using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Acceptance;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.TrustedAuthority;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using CommandOperationConcurrency = Hexalith.ChatBot.Client.Generated.CommandOperationConcurrency;
using ContractApproveTenantPolicyChange = Hexalith.ChatBot.Contracts.Commands.ApproveTenantPolicyChange;
using ContractSetAssociationConfidenceThresholds = Hexalith.ChatBot.Contracts.Commands.SetAssociationConfidenceThresholds;
using ContractSubmitTenantPolicyChange = Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange;
using ProblemDetails = Hexalith.ChatBot.Client.Generated.ProblemDetails;
using ProblemDetailsClientAction = Hexalith.ChatBot.Client.Generated.ProblemDetailsClientAction;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

// Shares the existing synthetic gateway fixture. No native persisted-end-state or A6 acceptance is claimed.
public sealed partial class CommandGatewayTests
{
    [Theory]
    [InlineData("submit", false)]
    [InlineData("submit", true)]
    [InlineData("approval", false)]
    [InlineData("approval", true)]
    [InlineData("thresholds", false)]
    [InlineData("thresholds", true)]
    [InlineData("escalation", false)]
    [InlineData("escalation", true)]
    [InlineData("notification-routing", false)]
    [InlineData("notification-routing", true)]
    [InlineData("mailbox-configuration", false)]
    [InlineData("mailbox-configuration", true)]
    [InlineData("retention-configuration", false)]
    [InlineData("retention-configuration", true)]
    [InlineData("data-class-inventory", false)]
    [InlineData("data-class-inventory", true)]
    public async Task SyntheticPolicyWritesMustDenyBothLegacyAndCanonicalAdmissionBeforeReservation(string commandKind, bool canonical)
    {
        object command = SyntheticPolicyCommand(commandKind);
        ChatBotCommandSubmission submission = Submission(SyntheticPolicyPrincipal(commandKind), command);
        if (canonical)
        {
            submission.Request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0, DecisionSlotId = "synthetic-policy-slot" };
        }
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        InMemoryOperationStatusStore status = new();
        RecordingAuthorizationFailureCounter counter = new();
        ChatBotGatewayResult result = await Gateway(dispatcher, authorizationStage: new ParticipantAuthorizationStage(clock: clock),
                auditWriter: audit, clock: clock, idempotencyStore: reservations, operationStatusStore: status,
                commandAllowlist: new ChatBotSpineCommandAllowlist(), authorizationFailureCounter: counter)
            .SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.Status.ShouldBe((int)HttpStatusCode.ServiceUnavailable);
        problem.Retryable.ShouldBeTrue();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
        dispatcher.DispatchCount.ShouldBe(0);
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        AssertSyntheticPolicyAudit(audit, command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, BoundTenant, ActorId, TaskId, "api");
        counter.RecordedTenants.ShouldBeEmpty();
        await AssertNoSyntheticPolicyStatusAsync(status, submission.Request.CommandId);
        AssertSyntheticPolicyRedaction(JsonSerializer.Serialize(result), command, BoundTenant);
    }

    [Theory]
    [InlineData("submit", false, false)]
    [InlineData("submit", true, false)]
    [InlineData("approval", false, false)]
    [InlineData("approval", true, false)]
    [InlineData("thresholds", false, false)]
    [InlineData("thresholds", true, false)]
    [InlineData("submit", false, true)]
    [InlineData("submit", true, true)]
    [InlineData("approval", false, true)]
    [InlineData("approval", true, true)]
    [InlineData("thresholds", false, true)]
    [InlineData("thresholds", true, true)]
    [InlineData("escalation", false, false)]
    [InlineData("escalation", true, false)]
    [InlineData("escalation", false, true)]
    [InlineData("escalation", true, true)]
    [InlineData("notification-routing", false, false)]
    [InlineData("notification-routing", true, false)]
    [InlineData("notification-routing", false, true)]
    [InlineData("notification-routing", true, true)]
    [InlineData("mailbox-configuration", false, false)]
    [InlineData("mailbox-configuration", true, false)]
    [InlineData("mailbox-configuration", false, true)]
    [InlineData("mailbox-configuration", true, true)]
    [InlineData("retention-configuration", false, false)]
    [InlineData("retention-configuration", true, false)]
    [InlineData("retention-configuration", false, true)]
    [InlineData("retention-configuration", true, true)]
    [InlineData("data-class-inventory", false, false)]
    [InlineData("data-class-inventory", true, false)]
    [InlineData("data-class-inventory", false, true)]
    [InlineData("data-class-inventory", true, true)]
    [InlineData("submit", false, true, true)]
    [InlineData("submit", false, true, true, "serviceClientId")]
    [InlineData("submit", false, true, true, "surfaceOrigin")]
    [InlineData("submit", false, true, true, "actorType")]
    [InlineData("submit", false, true, true, null, true)]
    public async Task SyntheticSdkPolicyWritesMustDenyEvenAnAuthenticSignedMarker(string commandKind, bool signed,
        bool workload, bool serviceRelay = false, string? wrongCaseServiceExtension = null, bool conflictingServiceClientId = false)
    {
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        RecordingAuthorizationFailureCounter counter = new();
        ClaimsPrincipal principal = workload
            ? SyntheticEventStoreWorkloadPrincipal()
            : SyntheticPolicyPrincipal(commandKind);
        DataProtectionChatBotAdmissionMarker marker = new(new EphemeralDataProtectionProvider());
        object command = SyntheticPolicyCommand(commandKind);
        string commandType = command.GetType().Name;
        string aggregateId = SyntheticPolicyAggregateId(command);
        JsonElement payload = JsonSerializer.SerializeToElement(command);
        const string serviceClient = "synthetic-policy-relay";
        const string conflictingClient = "synthetic-conflicting-relay";
        string actor = serviceRelay ? "service-account-" + serviceClient : workload ? "synthetic-actor" : ActorId;
        string origin = serviceRelay ? "worker" : "api";
        Dictionary<string, string> extensions = new() { ["actorId"] = actor, ["surfaceOrigin"] = origin, ["taskId"] = TaskId };
        if (serviceRelay)
        {
            // The authenticated EventStore relay can bind a service account without a ChatBot marker.
            extensions["actorType"] = "service";
            extensions["serviceClientId"] = serviceClient;
            if (conflictingServiceClientId)
            {
                extensions.Add("SERVICECLIENTID", conflictingClient);
            }
            else if (wrongCaseServiceExtension is not null)
            {
                extensions.Add(wrongCaseServiceExtension.ToUpperInvariant(), extensions[wrongCaseServiceExtension]);
                extensions.Remove(wrongCaseServiceExtension);
            }
        }
        else if (workload)
        {
            extensions["actorType"] = "human";
            extensions[EventStoreGatewayVerifiedOrigin.ExtensionKey] = "chatbot";
            extensions[EventStoreGatewayVerifiedOrigin.ActorExtensionKey] = actor;
        }

        string? signedMarker = null;
        if (signed)
        {
            signedMarker = marker.Create("01ARZ3NDEKTSV4RRFFQ69G5FAY", BoundTenant, aggregateId, commandType,
                payload, CorrelationId, actor, origin, TaskId);
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = signedMarker;
        }

        CommandEnvelope envelope = new("01ARZ3NDEKTSV4RRFFQ69G5FAY", BoundTenant, "chatbot", aggregateId, commandType,
            JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, actor, extensions);
        marker.IsValid(envelope).ShouldBe(signed);
        bool unbound = workload && !signed && (!serviceRelay || wrongCaseServiceExtension is not null || conflictingServiceClientId);
        string reason = unbound
            ? ChatBotAuthorizationReasonCodes.AuthenticationDenied
            : ChatBotRefusalReasonCodes.PolicySnapshotUnavailable;

        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher, marker, counter);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/process", new DomainServiceRequest(envelope, null), TestContext.Current.CancellationToken);

        await AssertSyntheticSdkPolicyRejectionAsync(response, envelope, command, reason, signedMarker,
            serviceRelay ? actor : null, serviceRelay ? serviceClient : null, conflictingServiceClientId ? conflictingClient : null);
        if (unbound)
        {
            counter.RecordedTenants.ShouldBe(["unavailable"]);
        }
        else
        {
            counter.RecordedTenants.ShouldBeEmpty();
        }

        AssertSyntheticPolicyAudit(audit, command, reason, unbound ? "unavailable" : BoundTenant,
            unbound ? "anonymous" : actor, TaskId, unbound ? "api" : origin, signedMarker, conflictingServiceClientId ? conflictingClient : null);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        await AssertNoSyntheticPolicyStatusAsync(factory, envelope.MessageId);
    }

    [Theory]
    [InlineData("submit")]
    [InlineData("approval")]
    [InlineData("thresholds")]
    public async Task AssociationPolicySignedEnvelopeMustStopAtSdkAdmissionBeforeAnyWrite(string commandKind)
    {
        const string messageId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string actor = "synthetic-actor";
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        ClaimsPrincipal principal = SyntheticEventStoreWorkloadPrincipal();
        DataProtectionChatBotAdmissionMarker marker = new(new EphemeralDataProtectionProvider());
        object command = SyntheticPolicyCommand(commandKind);
        string commandType = command.GetType().Name;
        string aggregateId = SyntheticPolicyAggregateId(command);
        JsonElement payload = JsonSerializer.SerializeToElement(command);
        string signature = marker.Create(messageId, BoundTenant, aggregateId, commandType, payload,
            CorrelationId, actor, "api", TaskId);
        CommandEnvelope envelope = new(messageId, BoundTenant, "chatbot", aggregateId, commandType,
            JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, actor, new()
            {
                ["actorId"] = actor,
                ["actorType"] = "human",
                ["surfaceOrigin"] = "api",
                ["taskId"] = TaskId,
                [EventStoreGatewayVerifiedOrigin.ExtensionKey] = "chatbot",
                [EventStoreGatewayVerifiedOrigin.ActorExtensionKey] = actor,
                [DataProtectionChatBotAdmissionMarker.ExtensionKey] = signature,
            });
        marker.IsValid(envelope).ShouldBeTrue();

        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher, marker);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IHttpContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        HttpContext? previous = accessor.HttpContext;
        accessor.HttpContext = new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
        try
        {
            var stage = scope.ServiceProvider.GetRequiredService<ChatBotDomainServiceAdmissionStage>();
            DomainServiceAdmissionResult result = await stage.EvaluateAsync(new DomainServiceAdmissionContext(new DomainServiceRequest(envelope, null)),
                TestContext.Current.CancellationToken);

            result.IsRejected.ShouldBeTrue();
            result.RejectionEvents.ShouldHaveSingleItem().ShouldBeOfType<ChatBotDomainServiceAdmissionRejected>()
                .ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
            AssertSyntheticPolicyAudit(audit, command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, BoundTenant, actor, TaskId, "api", signature);
            audit.Envelopes.ShouldBeEmpty();
            reservations.MutationCalls.ShouldBe(0);
            reservations.RecordCount.ShouldBe(0);
            dispatcher.DispatchCount.ShouldBe(0);
            await AssertNoSyntheticPolicyStatusAsync(factory, messageId);
        }
        finally
        {
            accessor.HttpContext = previous;
        }
    }

    /// <summary>Pins the SDK policy gate before payload parsing with synthetic malformed input.</summary>
    /// <param name="commandKind">The gated policy command fixture.</param>
    [Theory]
    [InlineData("submit")]
    [InlineData("approval")]
    [InlineData("thresholds")]
    [InlineData("escalation")]
    [InlineData("notification-routing")]
    [InlineData("mailbox-configuration")]
    [InlineData("retention-configuration")]
    [InlineData("data-class-inventory")]
    public async Task SyntheticSdkMalformedPolicyPayloadMustRetainDependencyDenialBeforeParsing(string commandKind)
    {
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        RecordingDispatcher dispatcher = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        object command = SyntheticPolicyCommand(commandKind);
        string commandType = command.GetType().Name;
        CommandEnvelope envelope = new("01ARZ3NDEKTSV4RRFFQ69G5FAY", BoundTenant, "chatbot", SyntheticPolicyAggregateId(command), commandType,
            "{ \"policySnapshotId\": \"restricted/policy-secret\" "u8.ToArray(), CorrelationId, null, ActorId,
            new Dictionary<string, string> { ["actorId"] = ActorId, ["surfaceOrigin"] = "api" });
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(SyntheticPolicyPrincipal(commandKind), clock, audit, reservations, dispatcher,
            authorizationFailureCounter: counter);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync("/process", new DomainServiceRequest(envelope, null), TestContext.Current.CancellationToken);

        await AssertSyntheticSdkPolicyRejectionAsync(response, envelope, command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, "restricted/policy-secret");
        counter.RecordedTenants.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        await AssertNoSyntheticPolicyStatusAsync(factory, envelope.MessageId);
        AssertSyntheticPolicyAudit(audit, command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, BoundTenant, ActorId,
            null, "api", "restricted/policy-secret");
    }

    [Theory]
    [InlineData("submit", false)]
    [InlineData("submit", true)]
    [InlineData("approval", false)]
    [InlineData("approval", true)]
    [InlineData("thresholds", false)]
    [InlineData("thresholds", true)]
    [InlineData("escalation", false)]
    [InlineData("escalation", true)]
    [InlineData("notification-routing", false)]
    [InlineData("notification-routing", true)]
    [InlineData("mailbox-configuration", false)]
    [InlineData("mailbox-configuration", true)]
    [InlineData("retention-configuration", false)]
    [InlineData("retention-configuration", true)]
    [InlineData("data-class-inventory", false)]
    [InlineData("data-class-inventory", true)]
    public async Task SyntheticHttpPolicyTransportsMustReturnSafeDependencyDenial(string commandKind, bool canonical)
    {
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        object command = SyntheticPolicyCommand(commandKind);
        SyntheticCommittedReceiptReader receipts = new(null);
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(SyntheticPolicyPrincipal(commandKind), clock, audit, reservations, dispatcher,
            authorizationFailureCounter: counter)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IChatBotCommittedReceiptReader>(receipts)));
        using HttpClient client = CreateSyntheticPolicyClient(factory);

        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/commands", SyntheticPolicyHttpRequest(command, canonical), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        ProblemDetails problem = Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull();
        problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.Status.ShouldBe((int)HttpStatusCode.ServiceUnavailable);
        problem.CorrelationId.ShouldBe(CorrelationId);
        problem.TaskId.ShouldBe(TaskId);
        problem.Retryable.ShouldBeTrue();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
        AssertSyntheticPolicyResponseRedaction(response, body, command, BoundTenant);
        receipts.Reads.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        AssertSyntheticPolicyAudit(audit, command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, BoundTenant, ActorId, TaskId, "api");
        counter.RecordedTenants.ShouldBeEmpty();
        await AssertNoSyntheticPolicyStatusAsync(factory, "01ARZ3NDEKTSV4RRFFQ69G5FAY");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SyntheticPolicyDenialMustPreserveAuthenticationPrecedence(bool http, bool canonical)
    {
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        InMemoryOperationStatusStore status = new();
        ClaimsPrincipal anonymous = new();
        object command = SyntheticPolicyCommand("submit");
        ChatBotCommandSubmission submission = Submission(anonymous, command);
        if (canonical)
        {
            submission.Request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0, DecisionSlotId = "synthetic-policy-slot" };
        }

        if (http)
        {
            using WebApplicationFactory<Program> factory = SyntheticPolicyHost(anonymous, clock, audit, reservations, dispatcher,
                authorizationFailureCounter: counter);
            using HttpClient client = CreateSyntheticPolicyClient(factory);
            using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/commands", SyntheticPolicyHttpRequest(command, canonical),
                TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            AssertAuthenticationDenied(Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull());
            AssertSyntheticPolicyResponseRedaction(response, body, command, BoundTenant);
            await AssertNoSyntheticPolicyStatusAsync(factory, "01ARZ3NDEKTSV4RRFFQ69G5FAY");
        }
        else
        {
            ChatBotGatewayResult result = await Gateway(dispatcher, authorizationStage: new ParticipantAuthorizationStage(clock: clock),
                auditWriter: audit, clock: clock, idempotencyStore: reservations, operationStatusStore: status,
                commandAllowlist: new ChatBotSpineCommandAllowlist(), authorizationFailureCounter: counter)
                .SubmitAsync(submission, TestContext.Current.CancellationToken);

            result.IsAccepted.ShouldBeFalse();
            AssertAuthenticationDenied(result.Problem.ShouldNotBeNull());
            AssertSyntheticPolicyRedaction(JsonSerializer.Serialize(result), command, BoundTenant);
            await AssertNoSyntheticPolicyStatusAsync(status, submission.Request.CommandId);
        }

        AssertSyntheticPolicyAudit(audit, command, ChatBotAuthorizationReasonCodes.AuthenticationDenied, "unavailable",
            "anonymous", TaskId, "api");
        counter.RecordedTenants.ShouldBe(["unavailable"]);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);

        static void AssertAuthenticationDenied(ProblemDetails problem)
        {
            problem.Code.ShouldBe(ChatBotMessageCodes.AuthenticationDenied);
            problem.Status.ShouldBe((int)HttpStatusCode.Unauthorized);
            problem.Retryable.ShouldBeFalse();
            problem.ClientAction.ShouldBe(ProblemDetailsClientAction.Authenticate);
        }
    }

    /// <summary>Preserves real admin-scope authorization denials before the unavailable policy-persistence guard.</summary>
    [Theory]
    [InlineData("submit", false, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("submit", true, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("approval", false, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("approval", true, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("thresholds", false, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("thresholds", true, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, ChatBotMessageCodes.UnauthorizedThresholdUpdate)]
    [InlineData("escalation", false, ChatBotAuthorizationReasonCodes.EscalationPolicyUnauthorized, ChatBotMessageCodes.EscalationPolicyUnauthorized)]
    [InlineData("escalation", true, ChatBotAuthorizationReasonCodes.EscalationPolicyUnauthorized, ChatBotMessageCodes.EscalationPolicyUnauthorized)]
    [InlineData("notification-routing", false, ChatBotAuthorizationReasonCodes.NotificationRoutingUnauthorized, ChatBotMessageCodes.NotificationRoutingUnauthorized)]
    [InlineData("notification-routing", true, ChatBotAuthorizationReasonCodes.NotificationRoutingUnauthorized, ChatBotMessageCodes.NotificationRoutingUnauthorized)]
    [InlineData("mailbox-configuration", false, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    [InlineData("mailbox-configuration", true, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    [InlineData("retention-configuration", false, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    [InlineData("retention-configuration", true, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    [InlineData("data-class-inventory", false, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    [InlineData("data-class-inventory", true, ChatBotAuthorizationReasonCodes.AuthorizationDenied, ChatBotMessageCodes.AuthorizationDenied)]
    public async Task SyntheticPolicyDenialMustPreserveAuthorizationPrecedence(string commandKind, bool canonical, string reason, string code)
    {
        FixedClock clock = new();
        ClaimsPrincipal principal = AdminPrincipal("operations-admin");
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        // A submitted scope token must be distinguishable from the fixed "policy" wording
        // in these public authorization-denial messages.
        object command = SyntheticPolicyCommand(commandKind) switch
        {
            SubmitEscalationPolicyChange value => value with
            {
                ChangeSet = new([.. value.ChangeSet.Entries.Select(static entry =>
                    entry.Scope == AdminScope.Policy ? entry with { Scope = AdminScope.AuditObligation } : entry)]),
            },
            SubmitNotificationRoutingChange value => value with
            {
                ChangeSet = new([.. value.ChangeSet.Entries.Select(static entry =>
                    entry.Scope == AdminScope.Policy ? entry with { Scope = AdminScope.AuditObligation } : entry)]),
            },
            object value => value,
        };
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher,
            authorizationFailureCounter: counter)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IChatBotOwnerAuthorityProvider>(new RegressionOwnerAuthorityProvider(clock, principal))));
        using HttpClient client = CreateSyntheticPolicyClient(factory);

        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/commands", SyntheticPolicyHttpRequest(command, canonical),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull().Code.ShouldBe(code);
        AssertSyntheticPolicyResponseRedaction(response, body, command, BoundTenant);
        AssertSyntheticPolicyAudit(audit, command, reason, BoundTenant, ActorId, TaskId, "api");
        counter.RecordedTenants.ShouldBe([BoundTenant]);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        await AssertNoSyntheticPolicyStatusAsync(factory, "01ARZ3NDEKTSV4RRFFQ69G5FAY");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SyntheticPolicyApprovalMustPassParticipantAuthorizationBeforeThePersistenceGate(bool canonical)
    {
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        ContractApproveTenantPolicyChange valid = (ContractApproveTenantPolicyChange)SyntheticPolicyCommand("approval");
        ContractApproveTenantPolicyChange selfApproval = valid with { ApproverRef = valid.RequesterRef };
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(SyntheticPolicyPrincipal("approval"), clock, audit, reservations,
            dispatcher, authorizationFailureCounter: counter);
        using HttpClient client = CreateSyntheticPolicyClient(factory);

        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/commands", SyntheticPolicyHttpRequest(selfApproval, canonical),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.UnauthorizedThresholdUpdate);
        AssertSyntheticPolicyResponseRedaction(response, body, selfApproval, BoundTenant);
        AssertSyntheticPolicyAudit(audit, selfApproval, ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized, BoundTenant, ActorId, TaskId, "api");
        counter.RecordedTenants.ShouldBe([BoundTenant]);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        await AssertNoSyntheticPolicyStatusAsync(factory, "01ARZ3NDEKTSV4RRFFQ69G5FAY");
    }

    /// <summary>Exercises real policy evaluation through admission with synthetic unresolved evidence.</summary>
    [Theory]
    [InlineData("missing", false)]
    [InlineData("missing", true)]
    [InlineData("stale", false)]
    [InlineData("stale", true)]
    [InlineData("foreign", false)]
    [InlineData("foreign", true)]
    [InlineData("invalid", false)]
    [InlineData("invalid", true)]
    [InlineData("non-positive-version", false)]
    [InlineData("non-positive-version", true)]
    [InlineData("mismatched-id", false)]
    [InlineData("mismatched-id", true)]
    [InlineData("throwing-provider", false)]
    [InlineData("throwing-provider", true)]
    public async Task SyntheticUnresolvedPolicyMustBlockAdmissionBeforeReservationOrDispatch(string evidenceState, bool canonical)
    {
        const string providerDetail = "restricted-provider-failure";
        const string foreignTenant = "synthetic-foreign-tenant";
        const string mismatchedId = "synthetic-mismatched-policy";
        TenantAiPolicySnapshot? snapshot = evidenceState is "missing" or "throwing-provider" ? null : new(
            evidenceState == "foreign" ? foreignTenant : BoundTenant,
            evidenceState == "non-positive-version" ? 0 : 7,
            evidenceState == "mismatched-id" ? mismatchedId : "policy-snap-001",
            LowRiskAllowed: true, "read-only", ["summarize-visible-context"],
            IsFresh: evidenceState != "stale", IsValid: evidenceState != "invalid");
        SyntheticAdmissionPolicySnapshotProvider provider = new(snapshot,
            evidenceState == "throwing-provider" ? new IOException(providerDetail) : null);
        FixedClock clock = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingAttemptSink sink = new();
        RecordingAuthorizationFailureCounter counter = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        InMemoryOperationStatusStore status = new();
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), LowRiskExecutionCommand());
        if (canonical)
        {
            submission.Request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0, DecisionSlotId = "synthetic-ai-policy-slot" };
        }

        ChatBotGatewayResult result = await Gateway(dispatcher, auditWriter: audit, idempotencyStore: reservations, operationStatusStore: status,
            riskClassifier: new SyntheticLowRiskPolicyRiskClassifier(),
            approvalGate: new AiActionApprovalGate(new DefaultAiActionPolicyEvaluator(provider)),
            clock: clock, authorizationFailureCounter: counter, attempts: new ChatBotAttemptRecorder(clock, sink))
            .SubmitAsync(submission, TestContext.Current.CancellationToken);

        provider.ReadCount.ShouldBe(1);
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.RefusalBlockedAction);
        result.Problem.Status.ShouldBe(StatusCodes.Status403Forbidden);
        result.Problem.Retryable.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(0);
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        counter.RecordedTenants.ShouldBeEmpty();
        await AssertNoSyntheticPolicyStatusAsync(status, submission.Request.CommandId);

        ChatBotAttemptRecord attempt = sink.Records.ShouldHaveSingleItem();
        attempt.Decision.ShouldBe(ChatBotAttemptKind.BlockedAi);
        attempt.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
        attempt.Redaction.ShouldBe("metadata_only");
        attempt.Outcome.ShouldBe("denied");
        attempt.PolicyReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.TenantId.ShouldBe(BoundTenant);
        string safe = JsonSerializer.Serialize(new { result, Attempt = attempt with { TenantId = ChatBotAttemptRecorder.Unavailable } });
        foreach (string token in new[] { BoundTenant, foreignTenant, mismatchedId, providerDetail, "policy-snap-001", "context-package-001", "synthetic-ai-policy-slot" })
        {
            safe.ShouldNotContain(token, Case.Insensitive);
        }
    }

    [Theory]
    [InlineData("missing-tenant", false, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("missing-tenant", true, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("conflicting-tenant", false, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("conflicting-tenant", true, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("mismatched-tenant", false, ChatBotAuthorizationReasonCodes.TenantMismatch)]
    [InlineData("mismatched-tenant", true, ChatBotAuthorizationReasonCodes.TenantMismatch)]
    [InlineData("missing-subject", false, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("missing-subject", true, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("conflicting-subject", false, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("conflicting-subject", true, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("mismatched-user", false, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("mismatched-user", true, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    public async Task SyntheticSdkPolicyBindingFailuresMustRetainSafeReasonsWithoutEffects(string binding, bool signed, string reason)
    {
        const string foreignTenant = "synthetic-foreign";
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        RecordingDispatcher dispatcher = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        List<Claim> claims = [new("sub", "synthetic-actor"), new("eventstore:tenant", BoundTenant)];
        switch (binding)
        {
            case "missing-tenant":
                claims.RemoveAll(static claim => claim.Type == "eventstore:tenant");
                break;
            case "conflicting-tenant":
                claims.Add(new("eventstore:tenant", foreignTenant));
                break;
            case "missing-subject":
                claims.RemoveAll(static claim => claim.Type == "sub");
                break;
            case "conflicting-subject":
                claims.Add(new("sub", "synthetic-other"));
                break;
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(claims, "synthetic-authenticated"));
        object command = SyntheticPolicyCommand("approval");
        JsonElement payload = JsonSerializer.SerializeToElement(command);
        string tenant = binding == "mismatched-tenant" ? foreignTenant : BoundTenant;
        string user = binding == "mismatched-user" ? "synthetic-other" : "synthetic-actor";
        DataProtectionChatBotAdmissionMarker marker = new(new EphemeralDataProtectionProvider());
        Dictionary<string, string> extensions = new() { ["actorId"] = user, ["surfaceOrigin"] = "api" };
        string? signedMarker = null;
        if (signed)
        {
            signedMarker = marker.Create("01ARZ3NDEKTSV4RRFFQ69G5FAY", tenant,
                "policy-change-001", command.GetType().Name, payload, CorrelationId, user, "api", null);
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = signedMarker;
        }

        CommandEnvelope envelope = new("01ARZ3NDEKTSV4RRFFQ69G5FAY", tenant, "chatbot", "policy-change-001", command.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, user, extensions);
        marker.IsValid(envelope).ShouldBe(signed);
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher, marker, counter);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/process", new DomainServiceRequest(envelope, null), TestContext.Current.CancellationToken);

        await AssertSyntheticSdkPolicyRejectionAsync(response, envelope, command, reason, signedMarker, foreignTenant, "synthetic-other");
        string auditTenant = binding is "mismatched-tenant" or "mismatched-user" ? BoundTenant : "unavailable";
        AssertSyntheticPolicyAudit(audit, command, reason, auditTenant,
            auditTenant == BoundTenant ? "synthetic-actor" : "anonymous", null, "api", signedMarker, foreignTenant, "synthetic-other");
        counter.RecordedTenants.ShouldBe([auditTenant]);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        await AssertNoSyntheticPolicyStatusAsync(factory, envelope.MessageId, foreignTenant);
    }

    /// <summary>Denies untrusted signed-workload fallback metadata before any policy admission effect.</summary>
    [Theory]
    [InlineData("tampered-marker", false)]
    [InlineData("missing-marker", false)]
    [InlineData("missing-gateway-origin", true)]
    [InlineData("conflicting-gateway-origin", true)]
    [InlineData("mismatched-gateway-origin", true)]
    [InlineData("missing-bound-actor", true)]
    [InlineData("conflicting-bound-actor", true)]
    [InlineData("mismatched-bound-actor", true)]
    [InlineData("missing-actor-id", false)]
    [InlineData("conflicting-actor-id", true)]
    [InlineData("mismatched-actor-id", true)]
    [InlineData("missing-actor-type", true)]
    [InlineData("conflicting-actor-type", true)]
    [InlineData("mismatched-actor-type", true)]
    [InlineData("mismatched-service-client-id", true)]
    [InlineData("wrong-case-service-client-id", true)]
    [InlineData("wrong-case-gateway-origin", true)]
    [InlineData("wrong-case-bound-actor", true)]
    [InlineData("wrong-case-actor-id", false)]
    [InlineData("wrong-case-actor-type", true)]
    [InlineData("wrong-case-surface-origin", false)]
    [InlineData("missing-surface-origin", false)]
    [InlineData("conflicting-surface-origin", true)]
    [InlineData("mismatched-surface-origin", true)]
    public async Task SyntheticSignedWorkloadPolicyFallbackMustRejectTamperingAndAmbiguousBindings(string failure, bool validMarker)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failure);
        const string protectedInput = "restricted-policy-input";
        const string protectedTask = "restricted/policy-secret";
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        RecordingAuthorizationFailureCounter counter = new();
        RecordingDispatcher dispatcher = new();
        SyntheticPolicyReservationRecorder reservations = new(clock);
        ClaimsPrincipal principal = SyntheticEventStoreWorkloadPrincipal();
        object command = SyntheticPolicyCommand("approval");
        JsonElement payload = JsonSerializer.SerializeToElement(command);
        DataProtectionChatBotAdmissionMarker marker = new(new EphemeralDataProtectionProvider());
        Dictionary<string, string> extensions = new()
        {
            ["actorId"] = "synthetic-actor",
            ["actorType"] = "human",
            ["surfaceOrigin"] = "api",
            [EventStoreGatewayVerifiedOrigin.ExtensionKey] = "chatbot",
            [EventStoreGatewayVerifiedOrigin.ActorExtensionKey] = "synthetic-actor",
            ["taskId"] = protectedTask,
        };
        if (failure is not ("tampered-marker" or "missing-marker"))
        {
            bool wrongCase = failure.StartsWith("wrong-case-", StringComparison.Ordinal);
            string key = (wrongCase ? failure["wrong-case-".Length..] : failure[(failure.IndexOf('-') + 1)..]) switch
            {
                "gateway-origin" => EventStoreGatewayVerifiedOrigin.ExtensionKey,
                "bound-actor" => EventStoreGatewayVerifiedOrigin.ActorExtensionKey,
                "actor-id" => "actorId",
                "actor-type" => "actorType",
                "service-client-id" => "serviceClientId",
                "surface-origin" => "surfaceOrigin",
                _ => throw new ArgumentOutOfRangeException(nameof(failure)),
            };
            if (wrongCase)
            {
                string value = extensions.Remove(key, out string? original) ? original : protectedInput;
                extensions.Add(key.ToUpperInvariant(), value);
            }
            else if (failure.StartsWith("missing-", StringComparison.Ordinal))
            {
                extensions.Remove(key);
            }
            else if (failure.StartsWith("mismatched-", StringComparison.Ordinal))
            {
                extensions[key] = protectedInput;
            }
            else
            {
                extensions.Add(key.ToUpperInvariant(), protectedInput);
            }
        }

        // Bind the mismatch itself when actorId or surfaceOrigin participates in the signature.
        // This distinguishes a valid marker from valid workload authority.
        string signedActor = failure == "mismatched-actor-id" ? protectedInput : "synthetic-actor";
        string signedOrigin = failure == "mismatched-surface-origin" ? protectedInput : "api";
        string signedMarker = marker.Create("01ARZ3NDEKTSV4RRFFQ69G5FAY", BoundTenant, "policy-change-001", command.GetType().Name,
            payload, CorrelationId, signedActor, signedOrigin, null);
        if (failure != "missing-marker")
        {
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = failure == "tampered-marker" ? "invalid-" + signedMarker : signedMarker;
        }

        CommandEnvelope envelope = new("01ARZ3NDEKTSV4RRFFQ69G5FAY", BoundTenant, "chatbot", "policy-change-001", command.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(payload), CorrelationId, null, "synthetic-actor", extensions);
        marker.IsValid(envelope).ShouldBe(validMarker);
        using WebApplicationFactory<Program> factory = SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher, marker, counter);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/process", new DomainServiceRequest(envelope, null), TestContext.Current.CancellationToken);

        await AssertSyntheticSdkPolicyRejectionAsync(response, envelope, command, ChatBotAuthorizationReasonCodes.AuthenticationDenied,
            signedMarker, protectedInput, protectedTask);
        AssertSyntheticPolicyAudit(audit, command, ChatBotAuthorizationReasonCodes.AuthenticationDenied, "unavailable",
            "anonymous", null, "api", signedMarker, protectedInput, protectedTask);
        counter.RecordedTenants.ShouldBe(["unavailable"]);
        audit.Envelopes.ShouldBeEmpty();
        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.DispatchCount.ShouldBe(0);
        await AssertNoSyntheticPolicyStatusAsync(factory, envelope.MessageId);
    }

    /// <summary>Checks the real host keeps production policy unavailable and synthetic models unregistered.</summary>
    [Fact]
    public async Task SyntheticPolicyModelsMustRemainUnregisteredAndProductionProviderUnavailableWhenAcceptanceIsDisabled()
    {
        IsSyntheticPolicyModel(typeof(ImmutableTenantPolicySnapshot[])).ShouldBeTrue();
        IsSyntheticPolicyModel(typeof(List<ImmutableTenantPolicySnapshot>)).ShouldBeTrue();
        // The modeled types are sealed or static, so use framework types to pin both traversal edges.
        HasRelatedType(typeof(MemoryStream), static type => type == typeof(Stream)).ShouldBeTrue();
        HasRelatedType(typeof(MemoryStream), static type => type == typeof(IDisposable)).ShouldBeTrue();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(Story132AcceptanceServiceCollectionExtensions.EnabledConfigurationKey, "false");
            builder.ConfigureServices(services =>
            {
                services.Where(static descriptor => IsSyntheticPolicyModel(descriptor.ServiceType) ||
                    (descriptor.IsKeyedService
                        ? IsSyntheticPolicyModel(descriptor.KeyedImplementationType) || IsSyntheticPolicyModel(descriptor.KeyedImplementationInstance?.GetType()) ||
                            IsSyntheticPolicyModel(descriptor.KeyedImplementationFactory?.Method.ReturnType)
                        : IsSyntheticPolicyModel(descriptor.ImplementationType) || IsSyntheticPolicyModel(descriptor.ImplementationInstance?.GetType()) ||
                            IsSyntheticPolicyModel(descriptor.ImplementationFactory?.Method.ReturnType)))
                    .ShouldBeEmpty();
                foreach (ServiceDescriptor service in services.Where(static service => service.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)).ToArray())
                {
                    services.Remove(service);
                }
            });
        });
        factory.Services.GetRequiredService<IConfiguration>().GetValue<bool>(Story132AcceptanceServiceCollectionExtensions.EnabledConfigurationKey).ShouldBeFalse();
        ITenantAiPolicySnapshotProvider provider = factory.Services.GetServices<ITenantAiPolicySnapshotProvider>().ShouldHaveSingleItem();
        provider.ShouldBeOfType<UnavailableTenantAiPolicySnapshotProvider>();
        (await provider.TryGetAsync(BoundTenant, "project-001", "synthetic-policy", TestContext.Current.CancellationToken)).ShouldBeNull();
        factory.Services.GetService<ImmutableTenantPolicySnapshot>().ShouldBeNull();
        factory.Services.GetService<TenantPolicySnapshotHistory>().ShouldBeNull();
        factory.Services.GetService(typeof(TenantPolicySnapshotResolver)).ShouldBeNull();
    }

    /// <summary>Starts the real HTTP gateway with synthetic owner authority and test collaborators.</summary>
    internal static WebApplicationFactory<Program> SyntheticPolicyHost(ClaimsPrincipal principal, ISystemClock clock, IAuditWriter audit,
        IIdempotencyStore reservations, ICommandDispatcher dispatcher, IChatBotAdmissionMarker? marker = null,
        IAuthorizationFailureCounter? authorizationFailureCounter = null, Func<ClaimsPrincipal>? selectPrincipal = null)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureFiniteReceiver().ConfigureServices(services =>
        {
            SdkRouteFixtureAuthorization.AllowCanonicalRouteHandlers(services);
            services.AddSingleton(clock);
            services.AddSingleton<IChatBotOwnerAuthorityProvider>(new Hexalith.ChatBot.Tests.TrustedAuthority.SyntheticOwnerAuthorityProvider(clock));
            services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TrustedAuthorityPrincipalStartupFilter(_ => selectPrincipal?.Invoke() ?? principal));
            services.AddSingleton(dispatcher);
            services.AddSingleton(audit);
            services.AddSingleton(reservations);
            services.AddSingleton<IOperationStatusStore>(new InMemoryOperationStatusStore());
            if (marker is not null)
            {
                services.AddSingleton(marker);
            }

            if (authorizationFailureCounter is not null)
            {
                services.AddSingleton(authorizationFailureCounter);
            }

            foreach (ServiceDescriptor service in services.Where(static service => service.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)).ToArray())
            {
                services.Remove(service);
            }
        }));

    private static bool IsSyntheticPolicyModel(Type? type)
        => HasRelatedType(type, static candidate => candidate == typeof(ImmutableTenantPolicySnapshot) ||
            candidate == typeof(TenantPolicySnapshotHistory) || candidate == typeof(TenantPolicySnapshotResolver));

    private static bool HasRelatedType(Type? type, Func<Type, bool> matches)
    {
        HashSet<Type> seen = [];
        return Visit(type);

        // A type can appear in its own interface's generic arguments, as in IComparable<string>.
        bool Visit(Type? candidate)
            => candidate is not null && seen.Add(candidate) &&
                (matches(candidate) ||
                    (candidate.IsArray && Visit(candidate.GetElementType())) ||
                    (candidate.IsGenericType && candidate.GetGenericArguments().Any(Visit)) ||
                    Visit(candidate.BaseType) ||
                    candidate.GetInterfaces().Any(Visit));
    }

    private static HttpClient CreateSyntheticPolicyClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", CorrelationId);
        client.DefaultRequestHeaders.Add("X-Hexalith-Task-Id", TaskId);
        return client;
    }

    /// <summary>Constructs the legacy or canonical HTTP request shape for a fixture command.</summary>
    internal static Dictionary<string, object> SyntheticPolicyHttpRequest(object command, bool canonical)
    {
        Dictionary<string, object> request = new()
        {
            ["commandId"] = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            ["commandType"] = command.GetType().Name,
            ["command"] = command,
            ["requestSchemaVersion"] = "v1",
        };
        if (canonical)
        {
            request["concurrency"] = new { expectedRevision = 0, decisionSlotId = "synthetic-policy-slot" };
        }

        return request;
    }

    private static async Task AssertSyntheticSdkPolicyRejectionAsync(HttpResponseMessage response, CommandEnvelope commandEnvelope, object command,
        string reason, params string?[] sensitive)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(body, Program.QueryJsonOptions).ShouldNotBeNull();
        wire.IsRejection.ShouldBeTrue();
        wire.ResultPayload.ShouldBeNull();
        wire.PostCommandStateJson.ShouldBeNull();
        DomainServiceWireEvent rejected = wire.Events.ShouldHaveSingleItem();
        rejected.EventTypeName.ShouldBe(typeof(ChatBotDomainServiceAdmissionRejected).FullName);
        byte[] payload = rejected.Payload.ShouldNotBeNull();
        using JsonDocument metadata = JsonDocument.Parse(payload);
        metadata.RootElement.EnumerateObject().Select(static property => property.Name).ShouldBe(
            [nameof(ChatBotDomainServiceAdmissionRejected.CommandId), nameof(ChatBotDomainServiceAdmissionRejected.CommandType),
                nameof(ChatBotDomainServiceAdmissionRejected.ReasonCode), nameof(ChatBotDomainServiceAdmissionRejected.CorrelationId)],
            ignoreOrder: true);
        JsonSerializer.Deserialize<ChatBotDomainServiceAdmissionRejected>(payload).ShouldNotBeNull().ShouldBe(
            new ChatBotDomainServiceAdmissionRejected(commandEnvelope.MessageId, commandEnvelope.CommandType, reason, commandEnvelope.CorrelationId));
        AssertSyntheticPolicyResponseRedaction(response, body, command, [BoundTenant, .. sensitive]);
        AssertSyntheticPolicyRedaction(Encoding.UTF8.GetString(payload), command, [BoundTenant, .. sensitive]);
    }

    private static void AssertSyntheticPolicyResponseRedaction(HttpResponseMessage response, string body, object command,
        params string?[] sensitive)
    {
        AssertSyntheticPolicyRedaction(body, command, sensitive);
        // A valid Content-Length describes HTTP framing, not application policy data.
        string headers = JsonSerializer.Serialize(response.Headers.Concat(response.Content.Headers.Where(static header =>
            !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) || header.Value.Count() != 1 ||
            !long.TryParse(header.Value.Single(), NumberStyles.None, CultureInfo.InvariantCulture, out _))));
        AssertSyntheticPolicyRedaction(headers, command, sensitive);
    }

    private static Task AssertNoSyntheticPolicyStatusAsync(WebApplicationFactory<Program> factory, string operationId, string? otherTenant = null)
        => AssertNoSyntheticPolicyStatusAsync(factory.Services.GetRequiredService<IOperationStatusStore>(), operationId, otherTenant);

    private static async Task AssertNoSyntheticPolicyStatusAsync(IOperationStatusStore status, string operationId, string? otherTenant = null)
    {
        (await status.TryGetAsync(BoundTenant, operationId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        (await status.TryGetAsync("unavailable", operationId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        if (otherTenant is not null)
        {
            (await status.TryGetAsync(otherTenant, operationId, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeNull();
        }
    }

    private static void AssertSyntheticPolicyAudit(RecordingAuditWriter audit, object command, string reason, string tenant,
        string actor, string? taskId, string surfaceOrigin, params string?[] sensitive)
    {
        ChatBotAuthorizationFailureAuditFact fact = audit.AuthorizationFailures.ShouldHaveSingleItem();
        fact.ShouldBe(new ChatBotAuthorizationFailureAuditFact(tenant, actor, command.GetType().Name, reason, CorrelationId, taskId, surfaceOrigin));
        // A bound audit fact keeps its trusted tenant, but never copies it into free-form fields.
        AssertSyntheticPolicyRedaction(JsonSerializer.Serialize(fact with { TenantId = "redacted" }), command, [BoundTenant, .. sensitive]);
    }

    [Fact]
    public void SyntheticPolicyRedactionMustRejectReflectedJsonKeys()
    {
        Should.Throw<ShouldAssertException>(() =>
            AssertSyntheticPolicyRedaction("""{"context":[{"\u0065mail":false}]}""", SyntheticPolicyCommand("escalation")));
        Should.Throw<ShouldAssertException>(() =>
            AssertSyntheticPolicyRedaction("""{"context":{"\u0061geThresholdSeconds":null}}""", SyntheticPolicyCommand("escalation")));
        Should.Throw<ShouldAssertException>(() =>
            AssertSyntheticPolicyRedaction("""{"context":{"restricted\/policy-secret":null}}""", SyntheticPolicyCommand("escalation"), "restricted/policy-secret"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SyntheticPolicyResponseRedactionMustDistinguishApplicationHeadersFromFraming(bool contentHeader)
    {
        const int retentionDays = 365;
        string body = """{"detail":"unavailable"}""".PadRight(retentionDays);
        using HttpResponseMessage response = new(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        response.Content.Headers.ContentLength.ShouldBe(retentionDays);
        object command = SyntheticPolicyCommand("retention-configuration");
        HttpHeaders headers = contentHeader ? response.Content.Headers : response.Headers;
        headers.Add("X-Synthetic-Window", "window ref365days");
        AssertSyntheticPolicyResponseRedaction(response, body, command);

        headers.Add("X-Synthetic-Window", "window 365days");
        Should.Throw<ShouldAssertException>(() => AssertSyntheticPolicyResponseRedaction(response, body, command));
    }

    [Theory]
    [InlineData("escalation", """{"detail":"threshold 86400s"}""", """{"detail":"threshold 186400s"}""")]
    [InlineData("escalation", """{"detail":"threshold 86400s"}""", """{"detail":"queue-86400s"}""")]
    [InlineData("escalation", """{"detail":"threshold 86400sec"}""", """{"detail":"threshold 86400section"}""")]
    [InlineData("escalation", """{"detail":{"86400secs":null}}""", """{"detail":{"186400secs":null}}""")]
    [InlineData("retention-configuration", """{"detail":"window 365days"}""", """{"detail":"window ref365days"}""")]
    [InlineData("thresholds", """{"detail":{"0.90":false}}""", """{"detail":{"0.901":false}}""")]
    [InlineData("thresholds", """{"detail":"threshold .60"}""", """{"detail":"threshold 1.60"}""")]
    public void SyntheticPolicyRedactionMustDistinguishWholeNumericTokensWithUnits(string commandKind, string leaked, string unrelated)
    {
        object command = SyntheticPolicyCommand(commandKind);
        AssertSyntheticPolicyRedaction(unrelated, command);
        Should.Throw<ShouldAssertException>(() => AssertSyntheticPolicyRedaction(leaked, command));
    }

    private static void AssertSyntheticPolicyRedaction(string serialized, object command, params string?[] additionalTokens)
    {
        string?[] tokens = command switch
        {
            ContractSubmitTenantPolicyChange value => [value.PolicyChangeId, value.SourcePolicySnapshotId, value.ProposedPolicySnapshotId,
                value.OldValueFingerprint, value.NewValueFingerprint, value.ReasonCode, value.RequesterRef, .. value.ChangedKnobIds],
            ContractApproveTenantPolicyChange value => [value.PolicyChangeId, value.PendingPolicySnapshotId, value.ActivatedPolicySnapshotId,
                value.RequesterRef, value.ApproverRef, value.ReasonCode, .. value.ChangedKnobIds],
            ContractSetAssociationConfidenceThresholds value => [value.PolicyId, value.PolicyVersion, value.EvaluationRunReference],
            SubmitEscalationPolicyChange value => [value.EscalationPolicyChangeId, value.SourceEscalationSnapshotId, value.ProposedEscalationSnapshotId,
                value.OldEscalationFingerprint, value.NewEscalationFingerprint, value.ReasonCode, value.RequesterRef,
                nameof(EscalationPolicyEntry.AgeThresholdSeconds), nameof(EscalationPolicyEntry.SeverityThreshold),
                nameof(EscalationPolicyEntry.EscalationTargetRole), nameof(EscalationPolicyEntry.EscalationChannel)],
            SubmitNotificationRoutingChange value => [value.RoutingChangeId, value.SourceRoutingSnapshotId, value.ProposedRoutingSnapshotId,
                value.OldRoutingFingerprint, value.NewRoutingFingerprint, value.ReasonCode, value.RequesterRef],
            SubmitMailboxConfigurationChange value => [value.ConfigurationChangeId, value.SourceConfigurationSnapshotId, value.ProposedConfigurationSnapshotId,
                value.OldConfigurationFingerprint, value.NewConfigurationFingerprint, value.ReasonCode, value.RequesterRef,
                .. value.ChangeSet.MonitoredPatterns.SelectMany(static pattern => new[] { pattern.MailboxId, pattern.SourceContext, pattern.ProviderConnectionRef, pattern.PatternRef }),
                .. value.ChangeSet.RoutingRules.SelectMany(static rule => new[] { rule.RoutingRuleId, rule.SourceContext, rule.TargetRef, rule.ReasonCode }),
                .. value.ChangeSet.ProviderConnections.SelectMany(static connection => new[] { connection.ProviderConnectionRef, connection.CredentialFingerprint, connection.PermissionEvidenceRef }),
                .. value.ChangeSet.PermissionStatuses.SelectMany(static status => new[] { status.PermissionStatusRef, status.Permission, status.PermissionEvidenceRef, status.ReasonCode })],
            SubmitRetentionConfigurationChange value => [value.RetentionChangeId, value.SourceRetentionSnapshotId, value.ProposedRetentionSnapshotId,
                value.OldRetentionSnapshotFingerprint, value.NewRetentionSnapshotFingerprint, value.PolicySnapshotId, value.ReasonCode, value.RequesterRef,
                .. value.ChangeSet.Windows.SelectMany(static window => new[] { window.RetentionClassId, window.RetentionWindowRef })],
            SubmitDataClassInventoryChange value => [value.InventoryChangeId, value.SourceInventorySnapshotId, value.ProposedInventorySnapshotId,
                value.OldInventorySnapshotFingerprint, value.NewInventorySnapshotFingerprint, value.PolicySnapshotId, value.ReasonCode, value.RequesterRef],
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };
        using JsonDocument document = JsonDocument.Parse(serialized);
        string[] outputStrings = SyntheticPolicyJsonStrings(document.RootElement, includePropertyNames: true).ToArray();
        foreach (string token in tokens.Concat(additionalTokens).OfType<string>())
        {
            serialized.ShouldNotContain(token, Case.Insensitive);
            outputStrings.ShouldNotContain(value => value.Contains(token, StringComparison.OrdinalIgnoreCase),
                $"Denied response or audit must not expose submitted token '{token}'");
        }

        IEnumerable<string> entryTokens = command switch
        {
            SubmitEscalationPolicyChange value => SyntheticPolicyJsonStrings(JsonSerializer.SerializeToElement(value.ChangeSet.Entries)),
            SubmitNotificationRoutingChange value => SyntheticPolicyJsonStrings(JsonSerializer.SerializeToElement(value.ChangeSet.Entries)),
            SubmitDataClassInventoryChange value => SyntheticPolicyJsonStrings(JsonSerializer.SerializeToElement(value.ChangeSet.Classifications)),
            _ => [],
        };
        // Closed tokens such as "policy" and "failure" are not leaks when they form part of unrelated identifiers.
        foreach (string token in entryTokens.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            outputStrings.ShouldNotContain(value => Regex.IsMatch(value, $@"(?<![\w-]){Regex.Escape(token)}(?![\w-])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), $"Denied response or audit must not expose submitted token '{token}'");
        }

        // Match whole numeric tokens, including those embedded in a diagnostic string.
        double[] numericTokens = command switch
        {
            ContractSubmitTenantPolicyChange value => [.. value.ChangeSet.Values.Select(static value => value.NumberValue).OfType<double>()],
            ContractSetAssociationConfidenceThresholds value => [value.THigh, value.TLow],
            SubmitEscalationPolicyChange value => [.. value.ChangeSet.Entries.Select(static entry => (double)entry.AgeThresholdSeconds)],
            SubmitRetentionConfigurationChange value => [.. value.ChangeSet.Windows.Select(static window => (double)window.WindowDays)],
            _ => [],
        };
        if (numericTokens.Length > 0)
        {
            foreach (double number in SyntheticPolicyJsonNumbers(document.RootElement))
            {
                numericTokens.ShouldNotContain(number);
            }
        }
    }

    private static IEnumerable<double> SyntheticPolicyJsonNumbers(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Number => [element.GetDouble()],
            JsonValueKind.String => SyntheticPolicyNumbersInText(element.GetString()!),
            JsonValueKind.Object => element.EnumerateObject().SelectMany(static property =>
                SyntheticPolicyNumbersInText(property.Name).Concat(SyntheticPolicyJsonNumbers(property.Value))),
            JsonValueKind.Array => element.EnumerateArray().SelectMany(SyntheticPolicyJsonNumbers),
            _ => [],
        };

    private static IEnumerable<double> SyntheticPolicyNumbersInText(string value)
        => Regex.Matches(value, @"(?<![\w.+-])(?<number>[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)(?:e[+-]?[0-9]+)?)(?:s|secs?|seconds?|d|days?)?(?!\w|\.[0-9])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(static match => double.Parse(match.Groups["number"].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture));

    private static IEnumerable<string> SyntheticPolicyJsonStrings(JsonElement element, bool includePropertyNames = false)
        => element.ValueKind switch
        {
            JsonValueKind.String => [element.GetString()!],
            JsonValueKind.Object => element.EnumerateObject().SelectMany(property => includePropertyNames
                ? SyntheticPolicyJsonStrings(property.Value, includePropertyNames).Prepend(property.Name)
                : SyntheticPolicyJsonStrings(property.Value)),
            JsonValueKind.Array => element.EnumerateArray().SelectMany(item => SyntheticPolicyJsonStrings(item, includePropertyNames)),
            _ => [],
        };

    private static string SyntheticPolicyAggregateId(object command)
        => command switch
        {
            ContractSubmitTenantPolicyChange value => value.PolicyChangeId,
            ContractApproveTenantPolicyChange value => value.PolicyChangeId,
            ContractSetAssociationConfidenceThresholds value => value.PolicyId,
            SubmitEscalationPolicyChange value => value.EscalationPolicyChangeId,
            SubmitNotificationRoutingChange value => value.RoutingChangeId,
            SubmitMailboxConfigurationChange value => value.ConfigurationChangeId,
            SubmitRetentionConfigurationChange value => value.RetentionChangeId,
            SubmitDataClassInventoryChange value => value.InventoryChangeId,
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };

    private static ClaimsPrincipal SyntheticEventStoreWorkloadPrincipal()
        => new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "workload:eventstore"), new("eventstore:workload", "eventstore"),
            new("eventstore:operation", "domain-service:process"), new("eventstore:surface", "service")], "EventStoreWorkload"));

    private static ClaimsPrincipal SyntheticPolicyPrincipal(string commandKind)
        => AdminPrincipal(commandKind switch
        {
            "mailbox-configuration" => "mailbox-admin",
            "retention-configuration" or "data-class-inventory" => "compliance-admin",
            _ => "policy-admin",
        });

    /// <summary>Creates a synthetic policy command without any protected values.</summary>
    internal static object SyntheticPolicyCommand(string commandKind)
        => commandKind switch
        {
            "submit" => TenantPolicyChangeCommand(),
            "approval" => new ContractApproveTenantPolicyChange("policy-change-001", "policy-snapshot-current", "policy-snapshot-proposed", 8,
                [TenantPolicyKnobIds.AssociationTHigh], "synthetic-approval-reason", "admin-requester", "admin-approver", TenantPolicySchemaVersions.M0, CorrelationId),
            "thresholds" => new ContractSetAssociationConfidenceThresholds("policy-change-001", 0.90, 0.60,
                "synthetic-v1", "synthetic-evaluation", FixedClock.FixedUtcNow),
            "escalation" => EscalationPolicyChangeCommand(),
            "notification-routing" => NotificationRoutingChangeCommand(),
            "mailbox-configuration" => MailboxConfigurationChangeCommand(),
            "retention-configuration" => RetentionConfigurationChangeCommand(),
            "data-class-inventory" => DataClassInventoryChangeCommand(),
            _ => throw new ArgumentOutOfRangeException(nameof(commandKind)),
        };

}
