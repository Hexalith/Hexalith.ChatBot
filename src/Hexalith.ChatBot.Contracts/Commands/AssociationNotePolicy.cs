using System.Text;
using System.Text.RegularExpressions;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Shared validation for confidential association notes and correction rationales.</summary>
public static partial class AssociationNotePolicy
{
    /// <summary>Maximum length after normalization.</summary>
    public const int MaximumLength = 1024;

    /// <summary>Checks the text after canonical Unicode and multiline whitespace normalization.</summary>
    /// <param name="note">Optional rationale.</param>
    /// <param name="sanitized">Canonical text for the event, or null when absent or invalid.</param>
    /// <returns>Whether the text is permitted.</returns>
    public static bool TryNormalize(string? note, out string? sanitized)
        => TryNormalize(note, out sanitized, out _);

    /// <summary>Checks the text after canonical Unicode and multiline whitespace normalization, reporting length overflow.</summary>
    /// <param name="note">Optional rationale.</param>
    /// <param name="sanitized">Canonical text for the event, or null when absent or invalid.</param>
    /// <param name="tooLong">Set to <see langword="true"/> when rejection was caused by exceeding <see cref="MaximumLength"/>.</param>
    /// <returns>Whether the text is permitted.</returns>
    public static bool TryNormalize(string? note, out string? sanitized, out bool tooLong)
    {
        sanitized = null;
        tooLong = false;
        if (string.IsNullOrWhiteSpace(note))
        {
            return true;
        }

        string nfc = note.Normalize(NormalizationForm.FormC);
        if (nfc.Any(static character => char.IsControl(character) && character is not '\r' and not '\n' and not '\t'))
        {
            return false;
        }

        string unified = nfc
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace('\u2028', '\n')
            .Replace('\u2029', '\n');

        string trimmed = unified.Trim();
        string[] lines = trimmed.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            lines[index] = HorizontalWhitespacePattern().Replace(lines[index], " ").Trim();
        }

        string normalized = string.Join('\n', lines);
        if (normalized.Length > MaximumLength)
        {
            tooLong = true;
            return false;
        }

        if (normalized.Any(static character => char.IsControl(character) && character != '\n'))
        {
            return false;
        }

        string collapsedForSafetyCheck = AnyWhitespacePattern().Replace(normalized, " ");
        if (ContainsUnsafeNoteMarker(collapsedForSafetyCheck))
        {
            return false;
        }

        sanitized = normalized;
        return true;
    }

    private static bool ContainsUnsafeNoteMarker(string value)
    {
        string[] markers = ["secret", "bearer ", "raw-body", "provider payload", "sender@", "/home/", "C:\\"];
        return markers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"[ \t\p{Zs}]+", RegexOptions.CultureInvariant)]
    private static partial Regex HorizontalWhitespacePattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex AnyWhitespacePattern();
}
