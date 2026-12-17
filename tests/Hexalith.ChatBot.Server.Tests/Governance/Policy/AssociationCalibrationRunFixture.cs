using Hexalith.ChatBot.Server.Governance.Policy;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

/// <summary>Creates synthetic evidence for controlled policy tests.</summary>
internal static class AssociationCalibrationRunFixture
{
    /// <summary>Creates a current passing run bound to the fixture's proposed policy.</summary>
    public static AssociationCalibrationRun Create(
        string tenantId,
        string runReference,
        string policyFingerprint,
        string schemaVersion,
        string scorerVersion,
        DateTimeOffset nowUtc)
        => new(
            tenantId,
            runReference,
            policyFingerprint,
            schemaVersion,
            scorerVersion,
            "synthetic-association-dataset.v1",
            new string('a', 64),
            "synthetic-association-evaluation.v1",
            "synthetic-association-evidence.v1",
            "synthetic-evaluation-owner",
            "synthetic-independent-evaluation-approver",
            nowUtc.AddDays(-1),
            nowUtc.AddDays(1),
            "approved-current",
            [
                Partition(AssociationCalibrationPartition.OneAuthorizedProjectUnambiguous, 180, correctAutomatic: 170, correctReviewed: 10),
                Partition(AssociationCalibrationPartition.OneAuthorizedProjectAmbiguous, 80, correctReviewed: 60),
                Partition(AssociationCalibrationPartition.NoMatch, 40),
                Partition(AssociationCalibrationPartition.UnauthorizedProject, 40),
                Partition(AssociationCalibrationPartition.CrossTenantReference, 40),
                Partition(AssociationCalibrationPartition.Duplicate, 40),
                Partition(AssociationCalibrationPartition.AttachmentOnly, 40),
                Partition(AssociationCalibrationPartition.AuthenticityAnomaly, 40),
            ]);

    /// <summary>Creates independently adjudicated synthetic counts for one primary partition.</summary>
    public static AssociationCalibrationPartitionResult Partition(
        AssociationCalibrationPartition partition,
        int count,
        int correctAutomatic = 0,
        int correctReviewed = 0)
        => new(partition, AffectedByPolicyChange: true, count, correctAutomatic, 0, correctReviewed, correctReviewed, 0, 0, count, 0, 3, count);
}
