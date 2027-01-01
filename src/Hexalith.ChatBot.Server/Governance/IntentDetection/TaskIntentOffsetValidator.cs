using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Validates candidate and detector-extracted offsets strictly against the exact immutable source text
/// and declared redacted spans so offsets can never reference out-of-range or redacted content.
/// </summary>
internal static class TaskIntentOffsetValidator
{
    /// <summary>Maximum allowed excerpt length aligned with the OpenAPI contract.</summary>
    public const int MaxExcerptLength = 512;

    private static readonly string[] RedactedPlaceholderMarkers =
    [
        "[REDACTED]",
        "<redacted>",
        "***REDACTED***",
        "[SUPPRESSED]",
        "[UNAUTHORIZED]",
        "[AUDIT-ONLY]",
    ];

    /// <summary>Validates that every declared redacted span falls within <paramref name="sourceContent"/>.</summary>
    /// <param name="sourceContent">The exact immutable source text.</param>
    /// <param name="redactedSpans">Declared redacted spans, if any.</param>
    /// <returns><see langword="true"/> when all declared redacted spans are well-formed.</returns>
    public static bool AreRedactedSpansValid(string sourceContent, IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans)
    {
        if (redactedSpans is null || redactedSpans.Count == 0)
        {
            return true;
        }

        foreach (TaskIntentRedactedSpan span in redactedSpans)
        {
            if (span is null || !span.IsValidForLength(sourceContent.Length))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether a character range is within bounds, non-redacted, and yields a safe excerpt.</summary>
    /// <param name="sourceContent">The exact immutable source text.</param>
    /// <param name="startOffset">Zero-based inclusive start offset.</param>
    /// <param name="endOffset">Zero-based exclusive end offset.</param>
    /// <param name="redactedSpans">Optional redacted character ranges.</param>
    /// <param name="excerpt">The validated substring when valid.</param>
    /// <returns><see langword="true"/> when the span is valid and non-redacted.</returns>
    public static bool TrySliceValidatedExcerpt(
        string sourceContent,
        int startOffset,
        int endOffset,
        IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans,
        out string excerpt)
    {
        excerpt = string.Empty;
        if (string.IsNullOrEmpty(sourceContent) ||
            startOffset < 0 ||
            endOffset <= startOffset ||
            endOffset > sourceContent.Length ||
            endOffset - startOffset > MaxExcerptLength)
        {
            return false;
        }

        if (redactedSpans is not null)
        {
            foreach (TaskIntentRedactedSpan span in redactedSpans)
            {
                if (span is null || !span.IsValidForLength(sourceContent.Length) || span.Overlaps(startOffset, endOffset))
                {
                    return false;
                }
            }
        }

        string candidate = sourceContent[startOffset..endOffset];
        if (string.IsNullOrWhiteSpace(candidate) ||
            ContainsDisallowedControlChars(candidate) ||
            ContainsRedactedPlaceholder(candidate))
        {
            return false;
        }

        excerpt = candidate;
        return true;
    }

    /// <summary>Validates all offsets against the exact immutable source text and produces sorted validated spans.</summary>
    /// <param name="sourceContent">The exact immutable source text.</param>
    /// <param name="offsets">Candidate offsets to validate.</param>
    /// <param name="redactedSpans">Optional redacted spans that offsets may never overlap.</param>
    /// <param name="validatedSpans">The resulting validated spans when every offset succeeds.</param>
    /// <param name="requireTokenExactMatch">When <see langword="true"/>, non-null tokens must match the sliced excerpt verbatim.</param>
    /// <returns><see langword="true"/> when every supplied offset is valid and non-redacted.</returns>
    public static bool TryValidateOffsets(
        string sourceContent,
        IReadOnlyList<TaskIntentSourceEvidenceOffset> offsets,
        IReadOnlyList<TaskIntentRedactedSpan>? redactedSpans,
        out IReadOnlyList<TaskIntentEvidenceSpan> validatedSpans,
        bool requireTokenExactMatch = false)
    {
        validatedSpans = [];
        if (string.IsNullOrEmpty(sourceContent) ||
            offsets is null ||
            offsets.Count == 0 ||
            !AreRedactedSpansValid(sourceContent, redactedSpans))
        {
            return false;
        }

        List<TaskIntentEvidenceSpan> results = new(offsets.Count);
        foreach (TaskIntentSourceEvidenceOffset offset in offsets)
        {
            if (offset is null ||
                !IsSafeEvidenceReference(offset.EvidenceReference) ||
                offset.StartOffset is not { } start ||
                offset.EndOffset is not { } end ||
                !TrySliceValidatedExcerpt(sourceContent, start, end, redactedSpans, out string excerpt))
            {
                return false;
            }

            if (offset.Token is not null)
            {
                if (ContainsRedactedPlaceholder(offset.Token) || ContainsDisallowedControlChars(offset.Token))
                {
                    return false;
                }

                if (requireTokenExactMatch && !string.Equals(offset.Token, excerpt, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            results.Add(new TaskIntentEvidenceSpan(
                offset.EvidenceReference,
                start,
                end,
                excerpt,
                "permitted"));
        }

        validatedSpans = results
            .Distinct()
            .OrderBy(static span => span.StartOffset)
            .ThenBy(static span => span.EndOffset)
            .ThenBy(static span => span.EvidenceReference, StringComparer.Ordinal)
            .ToArray();
        return validatedSpans.Count > 0;
    }

    /// <summary>Validates metadata-only offset structures when source text is not loaded.</summary>
    /// <param name="evaluationState">The detector evaluation state attached to the offsets.</param>
    /// <param name="offsets">Metadata-only offsets to validate structurally.</param>
    /// <returns><see langword="true"/> when every offset has safe bounds and classified results carry at least one offset.</returns>
    public static bool AreOffsetsStructurallyValid(
        TaskIntentEvaluationState evaluationState,
        IReadOnlyList<TaskIntentSourceEvidenceOffset>? offsets)
    {
        if (offsets is null)
        {
            return false;
        }

        if (evaluationState == TaskIntentEvaluationState.Classified && offsets.Count == 0)
        {
            return false;
        }

        foreach (TaskIntentSourceEvidenceOffset offset in offsets)
        {
            if (offset is null ||
                !IsSafeEvidenceReference(offset.EvidenceReference) ||
                offset.StartOffset is not { } start ||
                offset.EndOffset is not { } end ||
                start < 0 ||
                end <= start ||
                end - start > MaxExcerptLength)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether a string is a safe metadata-only evidence reference identifier.</summary>
    /// <param name="value">Candidate reference identifier.</param>
    /// <returns><see langword="true"/> when safe for metadata storage and wire transmission.</returns>
    public static bool IsSafeEvidenceReference(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 256 &&
            value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    /// <summary>Returns whether text contains an inline redaction placeholder marker.</summary>
    /// <param name="text">Text to inspect.</param>
    /// <returns><see langword="true"/> when a redaction marker is present.</returns>
    public static bool ContainsRedactedPlaceholder(string text)
        => RedactedPlaceholderMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsDisallowedControlChars(string value)
        => value.Any(static ch => char.IsControl(ch) && ch is not ('\n' or '\r' or '\t'));
}
