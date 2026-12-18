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

    /// <summary>Checks only the fields belonging to the pending action. Authority and proof are checked at admission.</summary>
    public bool IsComplete(string decisionCode) => decisionCode switch
    {
        "reject-all" => IsIdentifier(Reason),
        "defer" => IsIdentifier(Reason) && IsIdentifier(OwnerId) && RevisitAt > DateTimeOffset.UtcNow,
        "skip" => Reason is "duplicate" or "declared-exclusion" && IsIdentifier(Reference),
        "annotate" => IsIdentifier(Reference),
        "choose-candidate" or "resume" => true,
        _ => false,
    };

    private static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 200 }
        && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '|');
}
