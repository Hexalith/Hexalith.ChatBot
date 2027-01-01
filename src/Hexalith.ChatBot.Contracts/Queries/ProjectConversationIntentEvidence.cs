using System.Text.Json.Serialization;

namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>
/// Validated source evidence offset and optional permitted excerpt for a detected conversation intent.
/// </summary>
/// <param name="EvidenceReference">Safe metadata identifier for the source evidence span.</param>
/// <param name="StartOffset">Zero-based inclusive character start offset in the exact immutable source.</param>
/// <param name="EndOffset">Zero-based exclusive character end offset in the exact immutable source.</param>
/// <param name="RedactionState">Redaction state controlling whether an excerpt is disclosed.</param>
/// <param name="Excerpt">Validated substring from the permitted immutable source; omitted when redacted or metadata-only.</param>
public sealed record ProjectConversationIntentEvidence(
    string EvidenceReference,
    int StartOffset,
    int EndOffset,
    string RedactionState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Excerpt = null);
