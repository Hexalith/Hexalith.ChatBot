using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Immutable input to the independently versioned TaskIntentDetector.
/// </summary>
/// <param name="TenantId">Trusted tenant identifier resolved by server authority.</param>
/// <param name="ProjectId">Authorized Project identifier.</param>
/// <param name="SourceMessageId">Immutable source message identity.</param>
/// <param name="SourceVersion">Exact immutable source message version being evaluated.</param>
/// <param name="SourceContent">Exact immutable permitted source text; null or empty when unavailable.</param>
/// <param name="SourceProvenance">Immutable provenance token of the source message.</param>
/// <param name="RedactionState">Effective redaction state for the source message.</param>
/// <param name="RetentionClass">Retention classification governing the source message.</param>
/// <param name="CorrelationId">Correlation identifier linking evaluation telemetry and markers.</param>
/// <param name="ExpectedSourceVersion">Optional expected immutable source version to guard against stale mismatches.</param>
/// <param name="EvidenceVersion">Optional evidence version distinct from source version.</param>
/// <param name="DeclaredLanguage">Declared locale (<c>en</c> or <c>fr</c>) for bilingual intent evaluation.</param>
/// <param name="RedactedSpans">Redacted character ranges inside <paramref name="SourceContent"/> that offsets may never reference.</param>
/// <param name="CandidateOffsets">Optional candidate evidence offsets to validate against the exact immutable source.</param>
/// <param name="DetectorAvailable">Whether the versioned detector artifact is available and qualified.</param>
/// <param name="ProviderAvailable">Whether any configured optional provider dependency is available.</param>
/// <param name="EvaluatedAtUtc">Optional explicit UTC timestamp; falls back to the injected clock.</param>
internal sealed record TaskIntentEvaluationInput(
    string TenantId,
    string ProjectId,
    string SourceMessageId,
    long SourceVersion,
    string? SourceContent,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string CorrelationId,
    long? ExpectedSourceVersion = null,
    long? EvidenceVersion = null,
    string DeclaredLanguage = "en",
    IReadOnlyList<TaskIntentRedactedSpan>? RedactedSpans = null,
    IReadOnlyList<TaskIntentSourceEvidenceOffset>? CandidateOffsets = null,
    bool DetectorAvailable = true,
    bool ProviderAvailable = true,
    DateTimeOffset? EvaluatedAtUtc = null);
