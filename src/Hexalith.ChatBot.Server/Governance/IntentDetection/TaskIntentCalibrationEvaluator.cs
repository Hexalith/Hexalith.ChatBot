using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Offline calibration evaluator measuring TaskIntentDetector precision, recall, and exact-category accuracy
/// over synthetic/redacted A9a partitions without making the evaluation corpus a runtime dependency.
/// </summary>
internal static class TaskIntentCalibrationEvaluator
{
    /// <summary>Normative minimum ground-truth examples required per category for M0 qualification.</summary>
    public const int M0MinimumExamplesPerCategory = 30;

    /// <summary>Normative minimum ground-truth examples required per category for M1 qualification.</summary>
    public const int M1MinimumExamplesPerCategory = 100;

    /// <summary>Evaluates a versioned synthetic dataset against an <see cref="ITaskIntentDetector"/>.</summary>
    /// <param name="detector">The detector artifact under calibration.</param>
    /// <param name="datasetVersion">Immutable version token of the evaluation dataset.</param>
    /// <param name="examples">Synthetic/redacted evaluation examples.</param>
    /// <param name="evaluatedAtUtc">Deterministic UTC evaluation timestamp.</param>
    /// <returns>A complete confusion-matrix and threshold report.</returns>
    public static TaskIntentCalibrationReport Evaluate(
        ITaskIntentDetector detector,
        string datasetVersion,
        IReadOnlyList<TaskIntentCalibrationExample> examples,
        DateTimeOffset evaluatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetVersion);
        ArgumentNullException.ThrowIfNull(examples);

        Dictionary<TaskIntentCategory, int> counts = new()
        {
            [TaskIntentCategory.Informational] = 0,
            [TaskIntentCategory.RequestInformation] = 0,
            [TaskIntentCategory.RequestAction] = 0,
            [TaskIntentCategory.RequestDecision] = 0,
        };

        int tp = 0;
        int fp = 0;
        int tn = 0;
        int fn = 0;
        int exactMatches = 0;
        int indeterminate = 0;

        for (int i = 0; i < examples.Count; i++)
        {
            TaskIntentCalibrationExample example = examples[i];
            if (example.ExpectedCategory is { } expectedCategory)
            {
                counts[expectedCategory] = counts[expectedCategory] + 1;
            }

            TaskIntentEvaluationResult result = detector.Evaluate(new TaskIntentEvaluationInput(
                TenantId: "calibration-tenant",
                ProjectId: "calibration-project",
                SourceMessageId: $"calibration:{example.ExampleId}",
                SourceVersion: i + 1,
                SourceContent: example.SourceText,
                SourceProvenance: "synthetic-a9a-calibration",
                RedactionState: "metadata_only",
                RetentionClass: "evaluation_synthetic",
                CorrelationId: $"calibration-corr-{i + 1}",
                DeclaredLanguage: example.Language,
                EvaluatedAtUtc: evaluatedAtUtc));

            if (result.State != TaskIntentEvaluationState.Classified)
            {
                indeterminate++;
                if (IsActionable(example.ExpectedCategory))
                {
                    fn++;
                }

                continue;
            }

            if (result.Category == example.ExpectedCategory)
            {
                exactMatches++;
            }

            bool expectedActionable = IsActionable(example.ExpectedCategory);
            bool predictedActionable = result.IsActionable;
            switch (expectedActionable, predictedActionable)
            {
                case (true, true):
                    tp++;
                    break;
                case (false, true):
                    fp++;
                    break;
                case (false, false):
                    tn++;
                    break;
                case (true, false):
                    fn++;
                    break;
            }
        }

        double precision = tp + fp == 0 ? 0.0 : (double)tp / (tp + fp);
        double recall = tp + fn == 0 ? 0.0 : (double)tp / (tp + fn);
        bool meetsM0Count = counts.Values.All(static count => count >= M0MinimumExamplesPerCategory);
        bool meetsM1Count = counts.Values.All(static count => count >= M1MinimumExamplesPerCategory);
        bool meetsM0 = meetsM0Count &&
            precision >= detector.Descriptor.M0TargetPrecision &&
            recall >= detector.Descriptor.M0TargetRecall;
        bool meetsM1 = meetsM1Count &&
            precision >= 0.90 &&
            recall >= 0.85;

        return new TaskIntentCalibrationReport(
            detector.Descriptor.ArtifactId,
            detector.Descriptor.DetectorVersion,
            detector.Descriptor.CalibrationProfileVersion,
            datasetVersion,
            examples.Count,
            tp,
            fp,
            tn,
            fn,
            exactMatches,
            indeterminate,
            counts,
            Math.Round(precision, 4, MidpointRounding.AwayFromZero),
            Math.Round(recall, 4, MidpointRounding.AwayFromZero),
            meetsM0,
            meetsM1);
    }

    private static bool IsActionable(TaskIntentCategory? category)
        => category is TaskIntentCategory.RequestInformation
            or TaskIntentCategory.RequestAction
            or TaskIntentCategory.RequestDecision;
}
