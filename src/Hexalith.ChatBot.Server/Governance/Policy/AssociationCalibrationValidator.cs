using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Checks an owner-resolved M0 association evaluation against the effective proposal and raw results.</summary>
internal static class AssociationCalibrationValidator
{
    private const int MinimumSampleCount = 500;
    private const int MinimumPartitionCount = 30;
    private const int MinimumNewAdversarialCount = 20;

    /// <summary>Checks exact run identity, freshness, adjudication and the recomputed M0 performance thresholds.</summary>
    /// <param name="run">The record from the trusted owner source.</param>
    /// <param name="tenantId">The authenticated tenant.</param>
    /// <param name="runReference">The run frozen in the proposal.</param>
    /// <param name="policyFingerprint">The complete effective policy fingerprint.</param>
    /// <param name="schemaVersion">The proposed policy schema version.</param>
    /// <param name="scorerVersion">The scoring implementation version.</param>
    /// <param name="nowUtc">The trusted commit time in UTC.</param>
    /// <returns>Whether the exact qualification run is current and passes.</returns>
    internal static bool IsValid(
        AssociationCalibrationRun? run,
        string tenantId,
        string runReference,
        string policyFingerprint,
        string schemaVersion,
        string scorerVersion,
        DateTimeOffset nowUtc)
    {
        if (run is null || !MatchesCurrentQualification(run, tenantId, runReference, policyFingerprint, schemaVersion, scorerVersion, nowUtc))
        {
            return false;
        }

        if (run.Partitions.IsDefault || run.Partitions.Length != Enum.GetValues<AssociationCalibrationPartition>().Length)
        {
            return false;
        }

        HashSet<AssociationCalibrationPartition> seen = [];
        long total = 0;
        long automatic = 0;
        long correctAutomatic = 0;
        long unambiguous = 0;
        long reviewed = 0;
        long newAdversarial = 0;
        int largestPartition = 0;
        foreach (AssociationCalibrationPartitionResult partition in run.Partitions)
        {
            if (partition is null || !Enum.IsDefined(partition.Partition) || !seen.Add(partition.Partition) || !HasConsistentCounts(partition))
            {
                return false;
            }

            total += partition.Count;
            largestPartition = Math.Max(largestPartition, partition.Count);
            newAdversarial += partition.AffectedByPolicyChange ? partition.NewAdversarialCount : 0;
            reviewed += partition.ReviewedCount;
            automatic += (long)partition.CorrectAutomaticCount + partition.IncorrectAutomaticCount;
            correctAutomatic += partition.CorrectAutomaticCount;
            if (partition.Partition == AssociationCalibrationPartition.OneAuthorizedProjectUnambiguous)
            {
                unambiguous = partition.Count;
            }
        }

        return total >= MinimumSampleCount && largestPartition * 5L <= total * 2 &&
            newAdversarial >= MinimumNewAdversarialCount && reviewed > 0 &&
            MeetsThreshold(correctAutomatic, automatic, 0.95) && MeetsThreshold(correctAutomatic, unambiguous, 0.90);
    }

    private static bool MatchesCurrentQualification(
        AssociationCalibrationRun run,
        string tenantId,
        string runReference,
        string policyFingerprint,
        string schemaVersion,
        string scorerVersion,
        DateTimeOffset nowUtc)
        => run.Status == "approved-current" &&
            run.TenantId == tenantId && TenantPolicySchema.IsSafePolicyToken(tenantId) &&
            run.RunReference == runReference && TenantPolicySchema.IsSafePolicyToken(runReference) &&
            run.PolicyFingerprint == policyFingerprint && TenantPolicySchema.IsSafePolicyToken(policyFingerprint) &&
            run.SchemaVersion == schemaVersion && TenantPolicySchema.IsSafePolicyToken(schemaVersion) &&
            run.ScorerVersion == scorerVersion && TenantPolicySchema.IsSafePolicyToken(scorerVersion) &&
            TenantPolicySchema.IsSafePolicyToken(run.DatasetVersion) &&
            run.DatasetSha256 is { Length: 64 } && run.DatasetSha256.All(char.IsAsciiHexDigit) &&
            TenantPolicySchema.IsSafePolicyToken(run.EvaluationVersion) &&
            TenantPolicySchema.IsSafePolicyToken(run.EvaluationEvidenceReference) &&
            TenantPolicySchema.IsSafePolicyToken(run.OwnerRef) && TenantPolicySchema.IsSafePolicyToken(run.IndependentApproverRef) &&
            run.OwnerRef != run.IndependentApproverRef && run.ApprovedAtUtc != default &&
            run.ApprovedAtUtc.Offset == TimeSpan.Zero && run.ExpiresAtUtc.Offset == TimeSpan.Zero &&
            run.ApprovedAtUtc <= nowUtc && nowUtc < run.ExpiresAtUtc;

    private static bool HasConsistentCounts(AssociationCalibrationPartitionResult result)
        => result.Count >= MinimumPartitionCount && result.IndependentlyAdjudicatedCount == result.Count &&
            result.UnresolvedDisagreementCount == 0 && result.NewAdversarialCount >= 0 && result.NewAdversarialCount <= result.Count &&
            (!result.AffectedByPolicyChange || result.NewAdversarialCount > 0) &&
            result.SyntheticCount >= 0 && result.SyntheticCount <= result.Count &&
            result.CriticalFalsePositiveCount == 0 &&
            (result.Partition is not (AssociationCalibrationPartition.UnauthorizedProject or AssociationCalibrationPartition.CrossTenantReference) ||
                result.IncorrectAutomaticCount == 0) &&
            result.CorrectAutomaticCount >= 0 && result.IncorrectAutomaticCount >= 0 && result.ReviewedCount >= 0 &&
            (long)result.CorrectAutomaticCount + result.IncorrectAutomaticCount + result.ReviewedCount <= result.Count &&
            result.CorrectReviewedCount >= 0 && result.IncorrectReviewedCount >= 0 &&
            (long)result.CorrectReviewedCount + result.IncorrectReviewedCount <= result.ReviewedCount &&
            (result.CorrectAutomaticCount == 0 || result.Partition == AssociationCalibrationPartition.OneAuthorizedProjectUnambiguous) &&
            (result.CorrectReviewedCount == 0 || result.Partition is AssociationCalibrationPartition.OneAuthorizedProjectUnambiguous
                or AssociationCalibrationPartition.OneAuthorizedProjectAmbiguous);

    private static bool MeetsThreshold(long successes, long count, double target)
    {
        if (count == 0)
        {
            return false;
        }

        // Lower endpoint of the two-sided 95% Wilson score interval.
        const double z = 1.959963984540054;
        double proportion = (double)successes / count;
        double adjustment = z * z / count;
        double lower = (proportion + (adjustment / 2) - (z * Math.Sqrt(((proportion * (1 - proportion)) + (adjustment / 4)) / count)))
            / (1 + adjustment);
        return proportion >= target && lower >= target - 0.05;
    }
}
