using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Association.Scoring;

internal static class AssociationThresholdPolicyValidator
{
    /// <summary>Checks finite hard bounds and the recorded policy identity.</summary>
    public static bool IsValid(AssociationThresholdPolicySnapshot? policy)
        => policy is not null &&
            TenantPolicySchema.IsSafePolicyToken(policy.PolicyVersion) &&
            (policy.EvaluationRunReference is null || TenantPolicySchema.IsSafePolicyToken(policy.EvaluationRunReference)) &&
            IsValid(policy.THigh, policy.TLow);

    /// <summary>Checks hard bounds independently of any evaluation reference.</summary>
    public static bool IsValid(double high, double low)
        => double.IsFinite(high) && double.IsFinite(low) &&
            high is >= AssociationThresholdPolicySnapshot.MinimumM0High and <= 1.0 &&
            low >= AssociationThresholdPolicySnapshot.MinimumM0Low && low < high;
}
