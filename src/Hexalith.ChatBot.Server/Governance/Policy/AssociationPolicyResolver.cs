using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Selects one effective association policy, with M0 defaults limited to verified absence.</summary>
/// <param name="source">The tenant policy owner read seam.</param>
/// <param name="clock">The clock used to check the selected version.</param>
internal sealed class AssociationPolicyResolver(IAssociationPolicySource source, ISystemClock clock)
{
    /// <summary>Returns null when the tenant's effective policy cannot be verified.</summary>
    internal async ValueTask<EffectiveAssociationPolicy?> ResolveAsync(string tenantId, CancellationToken token)
    {
        if (!TenantPolicySchema.IsSafePolicyToken(tenantId))
        {
            return null;
        }

        AssociationPolicyResolution observation;
        try
        {
            observation = await source.ReadAsync(tenantId, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or
            Dapr.DaprException or Grpc.Core.RpcException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }

        token.ThrowIfCancellationRequested();
        if (!observation.IsVerified)
        {
            return null;
        }

        if (observation.Snapshot is not { } snapshot)
        {
            return EffectiveAssociationPolicy.DefaultM0;
        }

        if (snapshot.TenantId != tenantId || snapshot.EffectiveAtUtc > clock.UtcNow || snapshot.AssociationAudit is not { } audit ||
            !TenantPolicySchema.Validate(snapshot.Values).IsValid)
        {
            return null;
        }

        EffectiveAssociationPolicy policy = AssociationPolicyValues.Read(snapshot.Values, snapshot.SnapshotId, audit.EvaluationRunReference);
        return AssociationThresholdPolicyValidator.IsValid(policy.Thresholds) &&
            audit.MatchesSnapshot(snapshot, policy.Rules) &&
            policy.Rules.All(rule => AssociationScoringInput.IsTenantProject(rule.TargetRef, tenantId))
            ? policy with { RuleBindings = audit.Intent.RuleBindings }
            : null;
    }
}
