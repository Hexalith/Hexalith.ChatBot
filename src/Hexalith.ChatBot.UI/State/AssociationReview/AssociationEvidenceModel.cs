using Hexalith.ChatBot.UI.Design;

namespace Hexalith.ChatBot.UI.State.AssociationReview;

public sealed record AssociationEvidenceModel(
    string Reference,
    string Fingerprint,
    string Kind,
    ChatBotEvidenceState State,
    string UnavailableReason)
{
    /// <summary>Gets the canonical wire freshness state (<c>fresh</c>, <c>stale</c>, <c>expired</c>, or <c>unavailable</c>).</summary>
    public string FreshnessState { get; init; } = State == ChatBotEvidenceState.Available ? "fresh" : "unavailable";

    /// <summary>Gets the UTC timestamp when this evidence snapshot was observed, when authorized and supplied.</summary>
    public DateTimeOffset? ObservedAtUtc { get; init; }

    /// <summary>Gets the optional UTC timestamp when this evidence snapshot expires, when authorized and supplied.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    /// <summary>Gets a value indicating whether access or redaction restrictions prohibit disclosing metadata.</summary>
    public bool IsRestricted { get; init; } = State is ChatBotEvidenceState.Redacted
        or ChatBotEvidenceState.Unauthorized
        or ChatBotEvidenceState.Unavailable;
}
