namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Character offset span within an immutable source message that is redacted and cannot be referenced by evidence offsets.
/// </summary>
/// <param name="StartOffset">Zero-based inclusive start character offset of the redacted span.</param>
/// <param name="EndOffset">Zero-based exclusive end character offset of the redacted span.</param>
internal sealed record TaskIntentRedactedSpan(int StartOffset, int EndOffset)
{
    /// <summary>Returns whether this redacted span is structurally valid for the given source length.</summary>
    /// <param name="sourceLength">Character length of the immutable source text.</param>
    /// <returns><see langword="true"/> when the span falls within the source bounds.</returns>
    public bool IsValidForLength(int sourceLength)
        => StartOffset >= 0 && EndOffset > StartOffset && EndOffset <= sourceLength;

    /// <summary>Returns whether this span overlaps the candidate range [<paramref name="start"/>, <paramref name="end"/>).</summary>
    /// <param name="start">Candidate inclusive start offset.</param>
    /// <param name="end">Candidate exclusive end offset.</param>
    /// <returns><see langword="true"/> when any character position is shared.</returns>
    public bool Overlaps(int start, int end)
        => start < EndOffset && end > StartOffset;
}
