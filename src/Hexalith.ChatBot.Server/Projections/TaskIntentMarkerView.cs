using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.IntentDetection;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Metadata-only intent classification marker persisted on a projected conversation item.
/// Never persists raw email text or excerpt substrings in the read-model store.
/// </summary>
/// <param name="TenantId">Trusted tenant identifier.</param>
/// <param name="ProjectId">Authorized Project identifier.</param>
/// <param name="SourceMessageId">Immutable source message identifier.</param>
/// <param name="SourceVersion">Immutable source message version evaluated.</param>
/// <param name="EvidenceVersion">Immutable evidence version recorded with the marker.</param>
/// <param name="Category">Closed four-label intent category when determinate, else <see langword="null"/>.</param>
/// <param name="EvaluationState">Typed detector evaluation state.</param>
/// <param name="ConfidenceScore">Finite confidence score in [0.0, 1.0].</param>
/// <param name="DetectorVersion">Independent TaskIntentDetector version.</param>
/// <param name="DetectorArtifactId">Independent TaskIntentDetector runtime artifact identifier.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp when evaluation completed.</param>
/// <param name="EvidenceOffsets">Metadata-only source evidence offsets (tokens stripped to null).</param>
/// <param name="SourceProvenance">Immutable source provenance token.</param>
/// <param name="RedactionState">Effective redaction state for the marker.</param>
/// <param name="RetentionClass">Retention classification recorded with the marker.</param>
/// <param name="CorrelationId">Correlation identifier linking the projection marker.</param>
/// <param name="ReasonCode">Stable safe machine reason code.</param>
/// <param name="SafeGuidanceCode">Safe read-only guidance code for later governed disposition.</param>
internal sealed record TaskIntentMarkerView(
    string TenantId,
    string ProjectId,
    string SourceMessageId,
    long SourceVersion,
    long EvidenceVersion,
    TaskIntentCategory? Category,
    TaskIntentEvaluationState EvaluationState,
    double ConfidenceScore,
    string DetectorVersion,
    string DetectorArtifactId,
    DateTimeOffset EvaluatedAtUtc,
    IReadOnlyList<TaskIntentSourceEvidenceOffset> EvidenceOffsets,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string CorrelationId,
    string ReasonCode,
    string SafeGuidanceCode)
{
    /// <summary>Creates a strictly metadata-only marker from a detector evaluation result, stripping all excerpt text.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="projectId">Authorized Project identifier.</param>
    /// <param name="evaluation">Side-effect-free evaluation result.</param>
    /// <returns>A metadata-only marker safe for read-model persistence.</returns>
    public static TaskIntentMarkerView FromEvaluation(
        string tenantId,
        string projectId,
        TaskIntentEvaluationResult evaluation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentNullException.ThrowIfNull(evaluation);

        TaskIntentSourceEvidenceOffset[] metadataOnlyOffsets = evaluation.State == TaskIntentEvaluationState.Redacted
            ? []
            : evaluation.EvidenceSpans
                .Select(static span => new TaskIntentSourceEvidenceOffset(
                    span.EvidenceReference,
                    span.StartOffset,
                    span.EndOffset,
                    Token: null))
                .ToArray();

        return new TaskIntentMarkerView(
            tenantId,
            projectId,
            evaluation.SourceMessageId,
            evaluation.SourceVersion,
            evaluation.EvidenceVersion,
            evaluation.State == TaskIntentEvaluationState.Classified ? evaluation.Category : null,
            evaluation.State,
            double.IsFinite(evaluation.ConfidenceScore) ? Math.Clamp(evaluation.ConfidenceScore, 0.0, 1.0) : 0.0,
            evaluation.DetectorVersion,
            evaluation.DetectorArtifactId,
            evaluation.EvaluatedAtUtc.ToUniversalTime(),
            metadataOnlyOffsets,
            evaluation.SourceProvenance,
            evaluation.RedactionState,
            evaluation.RetentionClass,
            evaluation.CorrelationId,
            evaluation.ReasonCode,
            evaluation.SafeGuidanceCode);
    }

    /// <summary>Returns whether this marker carries well-formed, metadata-only fields safe for projection storage.</summary>
    public bool IsWellFormed()
        => AuditMetadata.IsSafeStableIdentifier(TenantId) &&
            ProjectConversationKeySegment.IsSafeProjectId(ProjectId) &&
            IsSafeToken(SourceMessageId) &&
            SourceVersion > 0 &&
            EvidenceVersion > 0 &&
            double.IsFinite(ConfidenceScore) &&
            ConfidenceScore is >= 0.0 and <= 1.0 &&
            IsSafeToken(DetectorVersion) &&
            IsSafeToken(DetectorArtifactId) &&
            EvaluatedAtUtc != default &&
            IsSafeToken(SourceProvenance) &&
            IsSafeToken(RedactionState) &&
            IsSafeToken(RetentionClass) &&
            IsSafeToken(CorrelationId) &&
            IsSafeToken(ReasonCode) &&
            IsSafeToken(SafeGuidanceCode) &&
            (EvaluationState != TaskIntentEvaluationState.Classified || Category is not null) &&
            TaskIntentOffsetValidator.AreOffsetsStructurallyValid(EvaluationState, EvidenceOffsets);

    /// <summary>Determines whether two markers carry identical values including ordered evidence offsets.</summary>
    /// <param name="other">Other marker to compare against.</param>
    /// <returns><see langword="true"/> when all fields and offsets match verbatim.</returns>
    public bool IsEquivalentTo(TaskIntentMarkerView? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return string.Equals(TenantId, other.TenantId, StringComparison.Ordinal) &&
            string.Equals(ProjectId, other.ProjectId, StringComparison.Ordinal) &&
            string.Equals(SourceMessageId, other.SourceMessageId, StringComparison.Ordinal) &&
            SourceVersion == other.SourceVersion &&
            EvidenceVersion == other.EvidenceVersion &&
            Category == other.Category &&
            EvaluationState == other.EvaluationState &&
            ConfidenceScore.Equals(other.ConfidenceScore) &&
            string.Equals(DetectorVersion, other.DetectorVersion, StringComparison.Ordinal) &&
            string.Equals(DetectorArtifactId, other.DetectorArtifactId, StringComparison.Ordinal) &&
            EvaluatedAtUtc == other.EvaluatedAtUtc &&
            string.Equals(SourceProvenance, other.SourceProvenance, StringComparison.Ordinal) &&
            string.Equals(RedactionState, other.RedactionState, StringComparison.Ordinal) &&
            string.Equals(RetentionClass, other.RetentionClass, StringComparison.Ordinal) &&
            string.Equals(CorrelationId, other.CorrelationId, StringComparison.Ordinal) &&
            string.Equals(ReasonCode, other.ReasonCode, StringComparison.Ordinal) &&
            string.Equals(SafeGuidanceCode, other.SafeGuidanceCode, StringComparison.Ordinal) &&
            EvidenceOffsets.SequenceEqual(other.EvidenceOffsets);
    }

    /// <summary>Returns a copy with all free-text offset tokens stripped to <see langword="null"/>.</summary>
    public TaskIntentMarkerView StripExcerptTokens()
        => this with
        {
            EvidenceOffsets = EvidenceOffsets
                .Select(static offset => offset with { Token = null })
                .ToArray(),
        };

    private static bool IsSafeToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 256 &&
            !value.Contains('@', StringComparison.Ordinal) &&
            value.All(static ch => !char.IsControl(ch));
}
