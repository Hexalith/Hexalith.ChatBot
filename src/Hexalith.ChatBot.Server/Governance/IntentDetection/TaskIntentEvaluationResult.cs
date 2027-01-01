using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Side-effect-free evaluation result produced by the independently versioned TaskIntentDetector.
/// </summary>
/// <param name="Category">Determinate categorical intent label, or <see langword="null"/> when indeterminate or failed.</param>
/// <param name="State">Typed evaluation outcome state.</param>
/// <param name="ConfidenceScore">Finite confidence in [0.0, 1.0].</param>
/// <param name="EvidenceSpans">Validated evidence offsets and excerpts; empty on failure or redaction.</param>
/// <param name="DetectorVersion">Exact detector version that produced this evaluation.</param>
/// <param name="DetectorArtifactId">Exact independent runtime artifact identifier.</param>
/// <param name="CalibrationProfileVersion">Independent calibration profile version used during evaluation.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp when evaluation completed.</param>
/// <param name="SourceMessageId">Immutable source message identifier.</param>
/// <param name="SourceVersion">Immutable source message version evaluated.</param>
/// <param name="EvidenceVersion">Evidence version associated with this evaluation.</param>
/// <param name="SourceProvenance">Immutable source provenance token.</param>
/// <param name="RedactionState">Effective redaction state for this evaluation.</param>
/// <param name="RetentionClass">Retention class carried from source metadata.</param>
/// <param name="CorrelationId">Correlation identifier carried from request scope.</param>
/// <param name="ReasonCode">Stable safe machine reason code.</param>
/// <param name="SafeGuidanceCode">Stable safe read-only guidance code for later governed disposition.</param>
internal sealed record TaskIntentEvaluationResult(
    TaskIntentCategory? Category,
    TaskIntentEvaluationState State,
    double ConfidenceScore,
    IReadOnlyList<TaskIntentEvidenceSpan> EvidenceSpans,
    string DetectorVersion,
    string DetectorArtifactId,
    string CalibrationProfileVersion,
    DateTimeOffset EvaluatedAtUtc,
    string SourceMessageId,
    long SourceVersion,
    long EvidenceVersion,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string CorrelationId,
    string ReasonCode,
    string SafeGuidanceCode)
{
    /// <summary>Gets whether the determinate category represents an actionable request kind.</summary>
    public bool IsActionable
        => State == TaskIntentEvaluationState.Classified &&
            Category is TaskIntentCategory.RequestInformation
                or TaskIntentCategory.RequestAction
                or TaskIntentCategory.RequestDecision;
}
