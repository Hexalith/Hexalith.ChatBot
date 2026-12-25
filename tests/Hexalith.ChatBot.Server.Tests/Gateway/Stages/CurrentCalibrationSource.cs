using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Tests.Governance.Policy;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Stages;

/// <summary>Returns a controlled qualification bound to one activated policy.</summary>
internal sealed class CurrentCalibrationSource(ImmutableTenantPolicySnapshot snapshot) : IAssociationCalibrationSource
{
    /// <inheritdoc />
    public ValueTask<AssociationCalibrationRun?> ResolveAsync(string tenantId, string runReference, CancellationToken cancellationToken)
    {
        AssociationPolicyApprovalIntent intent = snapshot.AssociationAudit!.Intent;
        return ValueTask.FromResult<AssociationCalibrationRun?>(AssociationCalibrationRunFixture.Create(
            intent.TenantId, intent.EvaluationRunReference!, intent.EffectivePolicyFingerprint,
            intent.SchemaVersion, intent.ScorerVersion, snapshot.EffectiveAtUtc));
    }
}
