using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Offline A9a calibration evaluation summary for an independently versioned TaskIntentDetector artifact.
/// Computes actionable (positive) versus informational (negative) precision and recall per PRD addendum.
/// </summary>
/// <param name="ArtifactId">Evaluated runtime artifact identifier.</param>
/// <param name="DetectorVersion">Evaluated detector version.</param>
/// <param name="CalibrationProfileVersion">Evaluated calibration profile version.</param>
/// <param name="DatasetVersion">Version identifier of the synthetic/redacted offline dataset.</param>
/// <param name="TotalExamples">Total evaluated examples.</param>
/// <param name="ActionableTruePositives">Actionable predictions matching adjudicated actionable ground truth.</param>
/// <param name="ActionableFalsePositives">Actionable predictions on adjudicated informational ground truth.</param>
/// <param name="InformationalTrueNegatives">Informational predictions matching adjudicated informational ground truth.</param>
/// <param name="ActionableFalseNegatives">Adjudicated actionable examples not predicted actionable.</param>
/// <param name="ExactCategoryMatches">Examples whose exact four-label category matched ground truth.</param>
/// <param name="IndeterminateCount">Examples producing indeterminate or error states.</param>
/// <param name="PerCategoryCounts">Ground-truth counts across the four declared categories.</param>
/// <param name="Precision">Actionable precision: TP / (TP + FP).</param>
/// <param name="Recall">Actionable recall: TP / (TP + FN).</param>
/// <param name="MeetsM0Thresholds">Whether precision &gt;= 0.80, recall &gt;= 0.75, and each of the four categories has at least 30 examples.</param>
/// <param name="MeetsM1Thresholds">Whether precision &gt;= 0.90, recall &gt;= 0.85, and each of the four categories has at least 100 examples.</param>
internal sealed record TaskIntentCalibrationReport(
    string ArtifactId,
    string DetectorVersion,
    string CalibrationProfileVersion,
    string DatasetVersion,
    int TotalExamples,
    int ActionableTruePositives,
    int ActionableFalsePositives,
    int InformationalTrueNegatives,
    int ActionableFalseNegatives,
    int ExactCategoryMatches,
    int IndeterminateCount,
    IReadOnlyDictionary<TaskIntentCategory, int> PerCategoryCounts,
    double Precision,
    double Recall,
    bool MeetsM0Thresholds,
    bool MeetsM1Thresholds);
