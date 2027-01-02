namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>
/// UI model representing immutable origin, trust, and instruction-versus-data boundary metadata for a
/// single source fragment referenced by an AI summary or outcome.
/// </summary>
/// <param name="SourceEvidenceId">Stable identifier of the authoritative source evidence fragment.</param>
/// <param name="Origin">Immutable fragment origin token (one of the eight untrusted origins).</param>
/// <param name="TrustClass">Immutable trust class token (always <c>untrusted-data</c>).</param>
/// <param name="InstructionDataBoundary">Immutable boundary token (always <c>data-only</c>).</param>
/// <param name="RedactionState">Applied redaction state token.</param>
/// <param name="ExtractionBoundary">Extraction or packaging boundary token.</param>
public sealed record ProjectConversationAiSourceFragmentModel(
    string SourceEvidenceId,
    string Origin,
    string TrustClass,
    string InstructionDataBoundary,
    string RedactionState,
    string ExtractionBoundary)
{
    /// <summary>Gets the immutable source version when available.</summary>
    public long? SourceVersion { get; init; }

    /// <summary>Gets the single per-reference freshness token (<c>fresh</c>, <c>stale</c>, or <c>expired</c>).</summary>
    public string? FreshnessState { get; init; }

    /// <summary>Gets the UTC observation timestamp paired with <see cref="FreshnessState"/>.</summary>
    public DateTimeOffset? ObservedAtUtc { get; init; }
}
