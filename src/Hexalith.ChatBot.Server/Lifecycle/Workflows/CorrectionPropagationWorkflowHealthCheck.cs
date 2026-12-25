using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Readiness health check verifying that the hosted Dapr Workflow runtime and its dedicated workflow state store
/// are registered and reachable. Exposes metadata-only status fields without raw exceptions or tenant material.
/// </summary>
internal sealed class CorrectionPropagationWorkflowHealthCheck(
    ICorrectionPropagationWorkflowRuntime runtime) : IHealthCheck
{
    /// <summary>Canonical health check registration name.</summary>
    public const string CheckName = "dapr-workflow-chatbot";

    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        CorrectionPropagationWorkflowRuntimeStatus status = await runtime
            .CheckAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<string, object> data = new(StringComparer.Ordinal)
        {
            ["status"] = status.Status,
            ["reasonCode"] = status.ReasonCode,
            ["checkedAtUtc"] = status.CheckedAtUtc.ToString("O"),
        };
        if (!string.IsNullOrWhiteSpace(status.WorkflowStateStoreName))
        {
            data["workflowStateStore"] = status.WorkflowStateStoreName;
        }

        if (!string.IsNullOrWhiteSpace(status.RetryProfileVersion))
        {
            data["retryProfileVersion"] = status.RetryProfileVersion;
        }

        return status.IsAvailable
            ? HealthCheckResult.Healthy("Correction-propagation Dapr Workflow runtime is healthy.", data)
            : HealthCheckResult.Unhealthy("Correction-propagation Dapr Workflow runtime is unavailable.", data: data);
    }
}
