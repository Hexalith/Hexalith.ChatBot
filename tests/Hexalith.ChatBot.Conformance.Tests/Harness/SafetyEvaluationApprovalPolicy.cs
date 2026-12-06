using Hexalith.ChatBot.Server.Governance.AiMediation;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Returns a review-only synthetic snapshot for one exact tenant, project and policy.</summary>
internal sealed class SafetyEvaluationApprovalPolicy(string tenant, string project, string policy) : ITenantAiPolicySnapshotProvider
{
    /// <inheritdoc />
    public ValueTask<TenantAiPolicySnapshot?> TryGetAsync(
        string tenantId, string projectId, string? requestedPolicySnapshotId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<TenantAiPolicySnapshot?>(
            tenantId == tenant && projectId == project && requestedPolicySnapshotId == policy
                ? new(tenant, 1, policy, false, "read-only", ["summarize-visible-context"], true, true)
                : null);
    }
}
