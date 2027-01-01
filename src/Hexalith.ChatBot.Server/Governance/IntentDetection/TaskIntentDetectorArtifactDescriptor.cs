using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Immutable runtime artifact and calibration descriptor for the independently versioned TaskIntentDetector.
/// Shares no score, threshold, model artifact, or disposition with association scoring or action-risk classification.
/// </summary>
/// <param name="ArtifactId">Stable identifier of the deployed task-intent detector artifact.</param>
/// <param name="DetectorVersion">Independent semantic version of the task-intent detector.</param>
/// <param name="ContractVersion">Versioned categorical contract identifier for detector outputs.</param>
/// <param name="CalibrationProfileVersion">Independent calibration profile version governing confidence thresholds.</param>
/// <param name="ArtifactHash">Deterministic SHA-256 digest of the detector specification and calibration profile.</param>
/// <param name="MinimumConfidenceThreshold">Minimum confidence required for a determinate classification.</param>
/// <param name="ConflictingEvidenceMargin">Maximum score margin between competing categories before failing indeterminate.</param>
/// <param name="M0TargetPrecision">M0 qualification precision target for actionable versus informational classification.</param>
/// <param name="M0TargetRecall">M0 qualification recall target for actionable versus informational classification.</param>
/// <param name="DeclaredCategories">Closed four-label categorical output vocabulary.</param>
/// <param name="SupportedLanguages">Declared evaluation locales supported by the artifact.</param>
internal sealed record TaskIntentDetectorArtifactDescriptor(
    string ArtifactId,
    string DetectorVersion,
    string ContractVersion,
    string CalibrationProfileVersion,
    string ArtifactHash,
    double MinimumConfidenceThreshold,
    double ConflictingEvidenceMargin,
    double M0TargetPrecision,
    double M0TargetRecall,
    IReadOnlyList<TaskIntentCategory> DeclaredCategories,
    IReadOnlyList<string> SupportedLanguages)
{
    /// <summary>Current independent runtime artifact identifier.</summary>
    public const string CurrentArtifactId = "chatbot.task-intent-detector.artifact.m0.v1";

    /// <summary>Current independent detector version.</summary>
    public const string CurrentDetectorVersion = "chatbot.task-intent-detector.m0.v1";

    /// <summary>Current categorical detection result contract version.</summary>
    public const string CurrentContractVersion = "chatbot.task-intent-detection-result.v1";

    /// <summary>Current independent M0 calibration profile version.</summary>
    public const string CurrentCalibrationProfileVersion = "chatbot.task-intent-calibration.m0.v1";

    /// <summary>Independent minimum confidence threshold for determinate intent classification.</summary>
    public const double DefaultMinimumConfidenceThreshold = 0.65;

    /// <summary>Independent conflict margin between competing intent categories.</summary>
    public const double DefaultConflictingEvidenceMargin = 0.15;

    /// <summary>M0 qualification precision target per PRD addendum A9a.</summary>
    public const double DefaultM0TargetPrecision = 0.80;

    /// <summary>M0 qualification recall target per PRD addendum A9a.</summary>
    public const double DefaultM0TargetRecall = 0.75;

    /// <summary>Default immutable M0 detector artifact descriptor.</summary>
    public static TaskIntentDetectorArtifactDescriptor DefaultM0 { get; } = CreateDefaultM0();

    private static TaskIntentDetectorArtifactDescriptor CreateDefaultM0()
    {
        TaskIntentCategory[] categories =
        [
            TaskIntentCategory.Informational,
            TaskIntentCategory.RequestInformation,
            TaskIntentCategory.RequestAction,
            TaskIntentCategory.RequestDecision,
        ];
        string[] languages = ["en", "fr"];
        string material = string.Join(
            '|',
            CurrentArtifactId,
            CurrentDetectorVersion,
            CurrentContractVersion,
            CurrentCalibrationProfileVersion,
            DefaultMinimumConfidenceThreshold.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            DefaultConflictingEvidenceMargin.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            string.Join(',', categories),
            string.Join(',', languages));
        string hash = $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant()}";
        return new TaskIntentDetectorArtifactDescriptor(
            CurrentArtifactId,
            CurrentDetectorVersion,
            CurrentContractVersion,
            CurrentCalibrationProfileVersion,
            hash,
            DefaultMinimumConfidenceThreshold,
            DefaultConflictingEvidenceMargin,
            DefaultM0TargetPrecision,
            DefaultM0TargetRecall,
            categories,
            languages);
    }
}
