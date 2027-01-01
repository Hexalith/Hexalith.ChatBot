using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Single synthetic or redacted offline calibration example for TaskIntentDetector evaluation.
/// Offline datasets are never a runtime dependency of the detector.
/// </summary>
/// <param name="ExampleId">Stable identifier of the synthetic evaluation example.</param>
/// <param name="Language">Declared locale (<c>en</c> or <c>fr</c>).</param>
/// <param name="SourceText">Consented, redacted, or synthetic evaluation message text.</param>
/// <param name="ExpectedCategory">Adjudicated ground-truth category, or <see langword="null"/> for indeterminate examples.</param>
/// <param name="ExpectedState">Expected evaluation outcome state.</param>
internal sealed record TaskIntentCalibrationExample(
    string ExampleId,
    string Language,
    string SourceText,
    TaskIntentCategory? ExpectedCategory,
    TaskIntentEvaluationState ExpectedState = TaskIntentEvaluationState.Classified);
