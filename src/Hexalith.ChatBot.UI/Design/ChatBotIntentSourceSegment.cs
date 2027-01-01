namespace Hexalith.ChatBot.UI.Design;

/// <summary>
/// Contiguous plain-text segment of a permitted source message for safe, XSS-free offset highlighting.
/// </summary>
/// <param name="Text">The plain text content of this segment.</param>
/// <param name="IsHighlighted">Whether this segment corresponds to a validated intent evidence offset.</param>
/// <param name="EvidenceReference">Safe evidence identifier when highlighted, else <see langword="null"/>.</param>
/// <param name="StartOffset">Zero-based inclusive start offset within the source message.</param>
/// <param name="EndOffset">Zero-based exclusive end offset within the source message.</param>
public sealed record ChatBotIntentSourceSegment(
    string Text,
    bool IsHighlighted,
    string? EvidenceReference,
    int StartOffset,
    int EndOffset);
