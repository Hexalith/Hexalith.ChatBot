namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Validated evidence span referencing an exact non-redacted substring of an immutable source message.
/// </summary>
/// <param name="EvidenceReference">Safe metadata identifier for the span.</param>
/// <param name="StartOffset">Zero-based inclusive start character offset.</param>
/// <param name="EndOffset">Zero-based exclusive end character offset.</param>
/// <param name="Excerpt">Exact validated substring sliced from the immutable permitted source.</param>
/// <param name="RedactionState">Redaction state (<c>permitted</c> when excerpt is authorized).</param>
internal sealed record TaskIntentEvidenceSpan(
    string EvidenceReference,
    int StartOffset,
    int EndOffset,
    string Excerpt,
    string RedactionState);
