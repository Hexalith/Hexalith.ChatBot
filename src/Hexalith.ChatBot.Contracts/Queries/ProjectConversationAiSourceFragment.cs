using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Immutable provenance metadata for a single external, retrieved, model, or tool source fragment.
/// Generated content cannot alter its origin, trust class, or instruction-versus-data boundary label.
/// </summary>
/// <param name="SourceEvidenceId">Stable identifier of the authoritative source evidence fragment.</param>
/// <param name="Origin">Immutable fragment origin.</param>
/// <param name="TrustClass">Immutable trust class (always <see cref="AiContextTrustClass.UntrustedData"/>).</param>
/// <param name="InstructionDataBoundary">Immutable instruction-versus-data boundary (always <see cref="AiInstructionDataBoundary.DataOnly"/>).</param>
/// <param name="RedactionState">Applied redaction state token for this fragment.</param>
/// <param name="ExtractionBoundary">Extraction or packaging boundary that produced this fragment reference.</param>
public sealed record ProjectConversationAiSourceFragment(
    string SourceEvidenceId,
    AiContextFragmentOrigin Origin,
    AiContextTrustClass TrustClass,
    AiInstructionDataBoundary InstructionDataBoundary,
    string RedactionState,
    string ExtractionBoundary)
{
    /// <summary>Gets the immutable source version of the underlying authoritative evidence, when known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? SourceVersion { get; init; }

    /// <summary>Gets the per-reference freshness indicator (<c>fresh</c>, <c>stale</c>, or <c>expired</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SourceEvidenceFreshness? FreshnessState { get; init; }

    /// <summary>Gets the UTC observation timestamp paired with <see cref="FreshnessState"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ObservedAtUtc { get; init; }
}
