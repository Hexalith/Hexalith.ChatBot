using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Per-query authorized task-intent classification enrichment produced after authority and source-redaction checks.
/// </summary>
/// <param name="Category">Determinate categorical label, or <see langword="null"/> when indeterminate, failed, or redacted.</param>
/// <param name="EvaluationState">Typed detector evaluation state.</param>
/// <param name="ConfidenceScore">Finite confidence score in [0.0, 1.0].</param>
/// <param name="DetectorVersion">Independent TaskIntentDetector version.</param>
/// <param name="DetectorArtifactId">Independent TaskIntentDetector runtime artifact identifier.</param>
/// <param name="EvaluatedAtUtc">UTC evaluation timestamp.</param>
/// <param name="SourceMessageId">Immutable source message identifier when permitted, else <see langword="null"/>.</param>
/// <param name="SourceMessageVersion">Immutable source message version evaluated.</param>
/// <param name="EvidenceVersion">Immutable evidence version recorded with the marker or evaluation.</param>
/// <param name="SourceProvenance">Immutable source provenance token.</param>
/// <param name="RedactionState">Effective wire redaction state (<c>metadata_only</c>, <c>redacted</c>, or <c>unavailable</c>).</param>
/// <param name="RetentionClass">Retention class carried from source or marker metadata.</param>
/// <param name="CorrelationId">Correlation identifier.</param>
/// <param name="MessageCode">Stable safe message code.</param>
/// <param name="SafeGuidanceCode">Safe read-only guidance code for later governed disposition.</param>
/// <param name="EvidenceOffsets">Validated offsets and optional permitted excerpts; <see langword="null"/> when restricted or unavailable.</param>
/// <param name="SuppressDetectedIntent">When <see langword="true"/>, suppresses placeholder detected-intent output.</param>
internal sealed record TaskIntentClassificationEnrichment(
    TaskIntentCategory? Category,
    TaskIntentEvaluationState EvaluationState,
    double ConfidenceScore,
    string DetectorVersion,
    string DetectorArtifactId,
    DateTimeOffset EvaluatedAtUtc,
    string? SourceMessageId,
    long? SourceMessageVersion,
    long? EvidenceVersion,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string CorrelationId,
    string MessageCode,
    string SafeGuidanceCode,
    IReadOnlyList<ProjectConversationIntentEvidence>? EvidenceOffsets,
    bool SuppressDetectedIntent);
