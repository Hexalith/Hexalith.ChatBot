using System.Diagnostics;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Observability;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

internal sealed class AiActionApprovalGate(
    IAiActionPolicyEvaluator policyEvaluator,
    IChatBotMetrics? metrics = null,
    ICorrectedContextReadinessPolicy? correctedContextReadiness = null) : IApprovalGate
{
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);
    private readonly IAiActionPolicyEvaluator _policyEvaluator = policyEvaluator ?? throw new ArgumentNullException(nameof(policyEvaluator));
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    public async ValueTask<ChatBotApprovalResult> EvaluateAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        // Story 8.2: approval-decision latency (operation-class `approval`). Recorded on every completion path via
        // finally so it captures the full decision duration regardless of which branch resolves the result.
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            return await EvaluateCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _metrics.RecordApprovalLatency(context.TenantBinding.TenantId, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
        }
    }

    private async ValueTask<ChatBotApprovalResult> EvaluateCoreAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        if (string.Equals(context.Submission.Request.CommandType, nameof(DecideAiActionApproval), StringComparison.Ordinal))
        {
            DecideAiActionApproval decision;
            try
            {
                decision = ReadDecisionCommand(context);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                // An unreadable decision payload is a contract failure, never an unhandled gate exception.
                return ChatBotApprovalResult.Blocked(ChatBotMessageCodes.CommandContractInvalid);
            }

            string authority = context.Actor.Principal.Claims
                .FirstOrDefault(static claim => string.Equals(claim.Type, "requester_authority_class", StringComparison.Ordinal))?
                .Value ?? "undeclared";
            bool allowed = decision.Decision is ApprovalDecisionKind.Approve
                ? HasApprovalAuthority(authority)
                : HasReviewAuthority(authority);
            if (!allowed)
            {
                return ChatBotApprovalResult.Blocked("insufficient-authority");
            }

            if (decision.Decision is ApprovalDecisionKind.Approve &&
                correctedContextReadiness is not null &&
                !string.IsNullOrWhiteSpace(decision.ProjectId))
            {
                CorrectedContextReadiness readiness = await correctedContextReadiness
                    .EvaluateProjectAsync(context.TenantBinding.TenantId, decision.ProjectId, cancellationToken)
                    .ConfigureAwait(false);
                if (!readiness.IsUsable)
                {
                    return ChatBotApprovalResult.Blocked(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);
                }
            }

            return ChatBotApprovalResult.ApprovalDecisionAllowed("approval-decision-authorized");
        }

        if (string.Equals(context.Submission.Request.CommandType, nameof(DecideOutboundApproval), StringComparison.Ordinal))
        {
            DecideOutboundApproval decision;
            try
            {
                decision = ReadOutboundDecisionCommand(context);
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                return ChatBotApprovalResult.Blocked(ChatBotMessageCodes.CommandContractInvalid);
            }

            string authority = context.Actor.Principal.Claims
                .FirstOrDefault(static claim => string.Equals(claim.Type, "requester_authority_class", StringComparison.Ordinal))?
                .Value ?? "undeclared";
            bool allowed = decision.Decision is ApprovalDecisionKind.Approve
                ? HasApprovalAuthority(authority)
                : HasReviewAuthority(authority);
            if (!allowed)
            {
                return ChatBotApprovalResult.Blocked("insufficient-authority");
            }

            if (decision.Decision is ApprovalDecisionKind.Approve &&
                correctedContextReadiness is not null &&
                !string.IsNullOrWhiteSpace(decision.ProjectId))
            {
                CorrectedContextReadiness readiness = await correctedContextReadiness
                    .EvaluateProjectAsync(context.TenantBinding.TenantId, decision.ProjectId, cancellationToken)
                    .ConfigureAwait(false);
                if (!readiness.IsUsable)
                {
                    return ChatBotApprovalResult.Blocked(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);
                }
            }

            return ChatBotApprovalResult.ApprovalDecisionAllowed("outbound-approval-decision-authorized");
        }

        if (string.Equals(context.Submission.Request.CommandType, nameof(ProposeAIAction), StringComparison.Ordinal) ||
            string.Equals(context.Submission.Request.CommandType, nameof(ExecuteApprovedAIAction), StringComparison.Ordinal))
        {
            if (correctedContextReadiness is not null)
            {
                if (!TryReadProjectId(context, out string? aiProjectId) || string.IsNullOrWhiteSpace(aiProjectId))
                {
                    return ChatBotApprovalResult.Blocked(ChatBotMessageCodes.CommandContractInvalid);
                }

                CorrectedContextReadiness readiness = await correctedContextReadiness
                    .EvaluateProjectAsync(context.TenantBinding.TenantId, aiProjectId, cancellationToken)
                    .ConfigureAwait(false);
                if (!readiness.IsUsable)
                {
                    return ChatBotApprovalResult.Blocked(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);
                }
            }

            return ChatBotApprovalResult.Approved;
        }

        if (!string.Equals(context.Submission.Request.CommandType, nameof(ExecuteLowRiskAIAssistance), StringComparison.Ordinal))
        {
            return ChatBotApprovalResult.Approved;
        }

        ExecuteLowRiskAIAssistance command;
        try
        {
            command = ReadExecutionCommand(context);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return ChatBotApprovalResult.Blocked(Contracts.Messages.ChatBotMessageCodes.ClassifierIndeterminate);
        }

        if (correctedContextReadiness is not null && !string.IsNullOrWhiteSpace(command.ProjectId))
        {
            CorrectedContextReadiness readiness = await correctedContextReadiness
                .EvaluateProjectAsync(context.TenantBinding.TenantId, command.ProjectId, cancellationToken)
                .ConfigureAwait(false);
            if (!readiness.IsUsable)
            {
                return ChatBotApprovalResult.Blocked(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);
            }
        }
        AiActionRiskClassificationRecord? risk = context.RiskClassification?.Record;
        if (risk is null || risk.Rejected || risk.IndeterminateReason is not null)
        {
            return ChatBotApprovalResult.Blocked(Contracts.Messages.ChatBotMessageCodes.ClassifierIndeterminate);
        }

        if (!Enum.IsDefined(command.AssistanceKind))
        {
            return ChatBotApprovalResult.Blocked(Contracts.Messages.ChatBotMessageCodes.ClassifierIndeterminate);
        }
        // Every declared boundary-crossing effect requires a distinct effect command and an independent human
        // decision. Policy never evaluates, approves or downgrades these six effect classes.
        if (risk.RiskClass != AiActionRiskClass.LowRisk || risk.RiskActionClasses.Count > 0)
        {
            return ChatBotApprovalResult.RoutedToApproval("unavailable", ChatBotMessageCodes.ApprovalRequired);
        }

        AiActionPolicyDecision policyDecision = await _policyEvaluator
            .EvaluateAsync(
                new AiActionPolicyEvaluationRequest(
                    context.TenantBinding.TenantId,
                    command.ProjectId,
                    command.ProposalId,
                    command.ContextPackageId,
                    command.ContextPackageVersion,
                    command.PolicySnapshotId,
                    risk.RiskClass,
                    risk.RiskActionClasses.Select(static value => value.ToString()).ToArray(),
                    risk.InputTuple.EffectSurface ?? "unavailable",
                    AssistanceKindToken(command.AssistanceKind),
                    HasProjectAuthorization: true),
                cancellationToken)
            .ConfigureAwait(false);

        bool resolved = policyDecision.TenantId == context.TenantBinding.TenantId && policyDecision.PolicyVersion is > 0 &&
            TenantPolicySchema.IsSafePolicyToken(policyDecision.PolicySnapshotId) &&
            string.Equals(policyDecision.PolicySnapshotId, command.PolicySnapshotId, StringComparison.Ordinal);
        string snapshot = resolved ? policyDecision.PolicySnapshotId : "unavailable";
        ChatBotApprovalResult result = policyDecision.Kind switch
        {
            AiActionPolicyDecisionKind.LowRiskExecuteAllowed => ChatBotApprovalResult.AllowedLowRiskExecution(snapshot, policyDecision.ReasonCode),
            AiActionPolicyDecisionKind.LowRiskRoutedToApproval => ChatBotApprovalResult.RoutedToApproval(snapshot, policyDecision.ReasonCode),
            _ => ChatBotApprovalResult.Blocked(policyDecision.ReasonCode),
        };
        return resolved ? result with
        {
            PolicySnapshotId = snapshot,
            ResolvedPolicyTenantId = policyDecision.TenantId,
            ResolvedPolicyVersion = policyDecision.PolicyVersion,
        } : result;
    }

    internal static string AssistanceKindToken(LowRiskAiAssistanceKind kind)
        => kind switch
        {
            LowRiskAiAssistanceKind.SummarizeVisibleContext => "summarize-visible-context",
            LowRiskAiAssistanceKind.ExplainVisibleEvidence => "explain-visible-evidence",
            _ => "unknown",
        };

    private static ExecuteLowRiskAIAssistance ReadExecutionCommand(ChatBotGatewayContext context)
    {
        JsonElement command = context.Submission.Request.Command is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, ReadOptions);

        return command.Deserialize<ExecuteLowRiskAIAssistance>(ReadOptions)
            ?? throw new InvalidOperationException("The low-risk AI assistance execution command payload could not be read.");
    }

    private static DecideAiActionApproval ReadDecisionCommand(ChatBotGatewayContext context)
    {
        JsonElement command = context.Submission.Request.Command is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, ReadOptions);

        return command.Deserialize<DecideAiActionApproval>(ReadOptions)
            ?? throw new InvalidOperationException("The AI action approval decision command payload could not be read.");
    }

    private static DecideOutboundApproval ReadOutboundDecisionCommand(ChatBotGatewayContext context)
    {
        JsonElement command = context.Submission.Request.Command is JsonElement element
            ? element
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, ReadOptions);

        return command.Deserialize<DecideOutboundApproval>(ReadOptions)
            ?? throw new InvalidOperationException("The outbound approval decision command payload could not be read.");
    }

    private static bool HasApprovalAuthority(string authority)
        => authority is "ai-action-approver" or "project-approver" or "tenant-admin" or "admin";

    private static bool HasReviewAuthority(string authority)
        => HasApprovalAuthority(authority) || authority is "project-reviewer" or "project-contributor";

    private static bool TryReadProjectId(ChatBotGatewayContext context, out string? projectId)
    {
        projectId = null;
        try
        {
            JsonElement command = context.Submission.Request.Command is JsonElement element
                ? element
                : JsonSerializer.SerializeToElement(context.Submission.Request.Command, ReadOptions);
            if (command.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            string? resolved = null;
            foreach (JsonProperty property in command.EnumerateObject())
            {
                if (!string.Equals(property.Name, "projectId", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (resolved is not null || property.Value.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                resolved = property.Value.GetString();
            }

            if (string.IsNullOrWhiteSpace(resolved))
            {
                return false;
            }

            projectId = resolved;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }
}
