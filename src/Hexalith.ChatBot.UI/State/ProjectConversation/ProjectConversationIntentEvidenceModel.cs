namespace Hexalith.ChatBot.UI.State.ProjectConversation;

/// <summary>
/// Validated source evidence offset and optional permitted excerpt for read-only intent evidence review.
/// </summary>
/// <param name="EvidenceReference">Safe metadata identifier for the source evidence span.</param>
/// <param name="StartOffset">Zero-based inclusive start character offset within the immutable source text.</param>
/// <param name="EndOffset">Zero-based exclusive end character offset within the immutable source text.</param>
/// <param name="RedactionState">Canonical wire redaction state (<c>permitted</c>, <c>metadata_only</c>, <c>redacted</c>, or <c>unavailable</c>).</param>
/// <param name="Excerpt">Exact validated substring from permitted immutable source; <see langword="null"/> when redacted or metadata-only.</param>
public sealed record ProjectConversationIntentEvidenceModel(
    string EvidenceReference,
    int StartOffset,
    int EndOffset,
    string RedactionState,
    string? Excerpt = null);
