using System.Text;
using System.Text.RegularExpressions;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Shared validation for confidential association notes and correction rationales.</summary>
public static class AssociationNotePolicy
{
    /// <summary>Maximum length after normalization.</summary>
    public const int MaximumLength = 1024;

    /// <summary>Checks the text after canonical Unicode and whitespace normalization.</summary>
    /// <param name="note">Optional rationale.</param>
    /// <param name="sanitized">Canonical text for the event, or null when absent or invalid.</param>
    /// <returns>Whether the text is permitted.</returns>
    public static bool TryNormalize(string? note, out string? sanitized)
    {
        sanitized = null;
        if (string.IsNullOrWhiteSpace(note))
        {
            return true;
        }

        string normalized = Regex.Replace(note.Normalize(NormalizationForm.FormC).Trim(), @"\s+", " ");
        if (normalized.Length > MaximumLength ||
            normalized.Any(char.IsControl) ||
            ContainsUnsafeNoteMarker(normalized))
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
}
