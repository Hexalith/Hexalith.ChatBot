namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Raw counts for one primary adjudicated association population.</summary>
/// <param name="Partition">The exclusive primary population.</param>
/// <param name="AffectedByPolicyChange">Whether the qualification owner's impact assessment requires new adversarial coverage in this population.</param>
/// <param name="Count">The number of evaluated messages in the population.</param>
/// <param name="CorrectAutomaticCount">The messages automatically assigned to the expected Project with the correct disposition.</param>
/// <param name="IncorrectAutomaticCount">The automatic assignments that differ from expected Project or disposition.</param>
/// <param name="ReviewedCount">The messages with a completed human review before any assignment.</param>
/// <param name="CorrectReviewedCount">The messages assigned to the expected Project after review.</param>
/// <param name="IncorrectReviewedCount">The incorrect assignments after review.</param>
/// <param name="CriticalFalsePositiveCount">The assignments to an unauthorized Project across both pathways.</param>
/// <param name="IndependentlyAdjudicatedCount">The messages independently adjudicated by two authorized reviewers.</param>
/// <param name="UnresolvedDisagreementCount">The disagreements left without adjudication by a distinct third reviewer.</param>
/// <param name="NewAdversarialCount">The new adversarial messages in this cycle.</param>
/// <param name="SyntheticCount">The messages labeled as synthetic in the source dataset.</param>
internal sealed record AssociationCalibrationPartitionResult(
    AssociationCalibrationPartition Partition,
    bool AffectedByPolicyChange,
    int Count,
    int CorrectAutomaticCount,
    int IncorrectAutomaticCount,
    int ReviewedCount,
    int CorrectReviewedCount,
    int IncorrectReviewedCount,
    int CriticalFalsePositiveCount,
    int IndependentlyAdjudicatedCount,
    int UnresolvedDisagreementCount,
    int NewAdversarialCount,
    int SyntheticCount);
