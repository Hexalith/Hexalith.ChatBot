using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Tests.Observability;

using Shouldly;

using GeneratedCommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using GeneratedRequestSchemaVersion = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequestRequestSchemaVersion;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Stages;

public sealed class AiActionApprovalGateMetricsTests
{
    private const string Tenant = "tenant-alpha";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";

    [Fact]
    public async Task EvaluateAsyncShouldRecordApprovalLatencyOnceForTheBoundTenant()
    {
        RecordingChatBotMetrics metrics = new();
        AiActionApprovalGate gate = new(new UnusedPolicyEvaluator(), metrics);

        ChatBotApprovalResult result = await gate.EvaluateAsync(Context(), TestContext.Current.CancellationToken);

        result.ShouldBe(ChatBotApprovalResult.Approved);
        (string operationClass, string tenantId, double milliseconds) = metrics.Latencies.ShouldHaveSingleItem();
        operationClass.ShouldBe(ChatBotOperationClasses.Approval);
        tenantId.ShouldBe(Tenant);
        milliseconds.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task EvaluateAsyncShouldRecordApprovalLatencyEvenWhenTheDecisionThrows()
    {
        // AC2/AC5: the latency is recorded on every completion path via `finally`, so a throwing core evaluation
        // (here a failing policy evaluator for a low-risk execution) still records approval latency for the bound
        // tenant while the exception propagates unchanged — emission never alters the operation's control flow or result.
        RecordingChatBotMetrics metrics = new();
        AiActionApprovalGate gate = new(new UnusedPolicyEvaluator(), metrics);
        ChatBotGatewayContext context = ChatBotAdmissionEvidenceValidatorTests.ReadContext();
        context.SetRiskClassification(ChatBotRiskClassification.Classified(context.RiskClassification!.Record! with
        {
            RiskClass = AiActionRiskClass.LowRisk,
            RiskActionClasses = [],
        }));

        await Should.ThrowAsync<InvalidOperationException>(
            () => gate.EvaluateAsync(context, TestContext.Current.CancellationToken).AsTask());

        (string operationClass, string tenantId, double milliseconds) = metrics.Latencies.ShouldHaveSingleItem();
        operationClass.ShouldBe(ChatBotOperationClasses.Approval);
        tenantId.ShouldBe(context.TenantBinding.TenantId);
        milliseconds.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Theory]
    [InlineData(nameof(DecideAiActionApproval), "[]")]
    [InlineData(nameof(DecideAiActionApproval), "null")]
    [InlineData(nameof(DecideAiActionApproval), "{\"decision\":{}}")]
    [InlineData(nameof(DecideOutboundApproval), "[]")]
    [InlineData(nameof(DecideOutboundApproval), "null")]
    [InlineData(nameof(DecideOutboundApproval), "{\"decision\":{}}")]
    public async Task MalformedDecisionPayloadShouldBlockAsContractInvalidAndStillRecordLatency(string commandType, string payload)
    {
        // A decision payload that cannot bind is a typed contract failure, never an unhandled gate exception.
        RecordingChatBotMetrics metrics = new();
        AiActionApprovalGate gate = new(new UnusedPolicyEvaluator(), metrics);

        ChatBotApprovalResult result = await gate.EvaluateAsync(Context(commandType, payload), TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(ChatBotApprovalResultKind.Blocked);
        result.ReasonCode.ShouldBe(Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.CommandContractInvalid);
        (string operationClass, string tenantId, _) = metrics.Latencies.ShouldHaveSingleItem();
        operationClass.ShouldBe(ChatBotOperationClasses.Approval);
        tenantId.ShouldBe(Tenant);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"assistanceKind\":{}}")]
    public async Task MalformedLowRiskExecutionPayloadShouldBlockAsClassifierIndeterminateAndStillRecordLatency(string payload)
    {
        // An execution payload that cannot bind is terminal, never a retryable outage or an unhandled gate exception.
        RecordingChatBotMetrics metrics = new();
        AiActionApprovalGate gate = new(new UnusedPolicyEvaluator(), metrics);

        ChatBotGatewayContext context = Context(nameof(ExecuteLowRiskAIAssistance), payload);
        context.SetRiskClassification(ChatBotRiskClassification.Classified(
            ChatBotAdmissionEvidenceValidatorTests.ReadContext().RiskClassification!.Record! with
            {
                RiskClass = AiActionRiskClass.LowRisk,
                RiskActionClasses = [],
            }));

        ChatBotApprovalResult result = await gate.EvaluateAsync(context, TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(ChatBotApprovalResultKind.Blocked);
        result.ReasonCode.ShouldBe(Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.ClassifierIndeterminate);
        (string operationClass, string tenantId, _) = metrics.Latencies.ShouldHaveSingleItem();
        operationClass.ShouldBe(ChatBotOperationClasses.Approval);
        tenantId.ShouldBe(Tenant);
    }

    private static ChatBotGatewayContext Context()
        => Context(nameof(RecordGovernedNote), "{}");

    private static ChatBotGatewayContext Context(string commandType, string commandJson)
    {
        ClaimsPrincipal principal = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "actor-alpha")], "test")), bindTenant: true);
        ChatBotCommandSubmission submission = new(
            principal,
            new GeneratedCommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                CommandType = commandType,
                Command = JsonDocument.Parse(commandJson).RootElement.Clone(),
                RequestSchemaVersion = GeneratedRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            ChatBotSurfaceOrigin.Ui);

        return new ChatBotGatewayContext(
            submission,
            new ChatBotAuthenticatedActor("actor-alpha", principal),
            new ChatBotTenantBinding(Tenant));
    }

    // A non-AI command resolves to Approved without consulting the policy evaluator, so this stub must never run; the
    // latency test uses its failure as the throwing core path.
    private sealed class UnusedPolicyEvaluator : IAiActionPolicyEvaluator
    {
        public ValueTask<AiActionPolicyDecision> EvaluateAsync(AiActionPolicyEvaluationRequest request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The policy evaluator must not be invoked for a non-AI command.");
    }
}
