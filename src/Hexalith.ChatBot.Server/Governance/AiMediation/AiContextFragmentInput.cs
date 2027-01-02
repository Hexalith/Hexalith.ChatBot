using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Candidate external, retrieved, model, or tool fragment submitted to AI context packaging or mediation for
/// immutable boundary enforcement and untrusted-instruction inspection.
/// </summary>
/// <param name="SourceEvidenceId">Stable identifier of the source fragment.</param>
/// <param name="Origin">Immutable fragment origin from the closed eight-origin untrusted taxonomy.</param>
/// <param name="Content">Sanitized or raw candidate text inspected before model or tool invocation; never persisted in metadata stores.</param>
/// <param name="RedactionState">Applied redaction state token.</param>
/// <param name="ExtractionBoundary">Extraction or packaging boundary label.</param>
/// <param name="SourceVersion">Optional immutable source version.</param>
/// <param name="FreshnessState">Optional per-reference freshness state.</param>
/// <param name="ObservedAtUtc">Optional UTC observation timestamp.</param>
/// <param name="DeclaredTrustClass">Optional caller-supplied trust label checked for unauthorized promotion attempts.</param>
/// <param name="DeclaredInstructionDataBoundary">Optional caller-supplied boundary label checked for unauthorized instruction-channel promotion.</param>
internal sealed record AiContextFragmentInput(
    string SourceEvidenceId,
    AiContextFragmentOrigin Origin,
    string? Content,
    string RedactionState = "metadata_only",
    string ExtractionBoundary = "metadata-only-reference",
    long? SourceVersion = null,
    SourceEvidenceFreshness? FreshnessState = null,
    DateTimeOffset? ObservedAtUtc = null,
    string? DeclaredTrustClass = null,
    string? DeclaredInstructionDataBoundary = null);
