using System.Globalization;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Human-supplied fields collected at explicit confirmation.</summary>
/// <param name="Reason">Reason code for rejection, deferral or skipping.</param>
/// <param name="OwnerId">Assigned reviewer's identifier for deferral.</param>
/// <param name="RevisitUtc">UTC date and time after which the owner may resume review.</param>
/// <param name="Reference">Evidence reference for skipping or a rationale reference for annotation.</param>
public sealed record AssociationDecisionInputs(
    string? Reason = null, string? OwnerId = null, string? RevisitUtc = null, string? Reference = null)
{
    /// <summary>Parses the displayed UTC format independently of the user's locale.</summary>
    public DateTimeOffset? RevisitAt => DateTimeOffset.TryParseExact(
        RevisitUtc, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
        ? value : null;

    /// <summary>Checks the active fields again at submission, including the time-sensitive revisit condition.</summary>
    public bool IsComplete(string decisionCode) => decisionCode is
        "reject-all" or "defer" or "skip" or "annotate" or "choose-candidate" or "resume" or "reprocess"
        && !InvalidFields(decisionCode).Any();

    /// <summary>Returns the invalid control names in form order for the selected action.</summary>
    internal IEnumerable<string> InvalidFields(string decisionCode)
    {
        if (decisionCode is "reject-all" or "defer" or "reprocess" && !IsIdentifier(Reason)
            || decisionCode == "skip" && Reason is not ("duplicate" or "declared-exclusion"))
        {
            yield return "reason";
        }

        if (decisionCode == "defer")
        {
            if (!IsIdentifier(OwnerId))
            {
                yield return "owner";
            }

            if (!(RevisitAt > DateTimeOffset.UtcNow))
            {
                yield return "revisit";
            }
        }

        if (decisionCode is "skip" or "annotate" && !IsIdentifier(Reference))
        {
            yield return "reference";
        }
    }

    // Keep decision identifiers aligned with the server's AuditMetadata stable token rules.
    private static readonly string[] SensitiveMarkers = ["secret", "password", "exception", ".txt", ".json", ".xml"];

    private static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 200 }
        && !SensitiveMarkers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase))
        && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '|');
}
