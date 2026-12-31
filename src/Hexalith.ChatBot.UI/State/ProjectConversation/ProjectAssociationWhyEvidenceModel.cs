namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record ProjectAssociationWhyEvidenceModel(
    string Kind,
    string? SignalClass,
    string DisplayToken,
    string Fingerprint,
    string Reference,
    string VisibilityState,
    string RedactionState,
    string FreshnessState,
    double? ConfidenceContribution)
{
    /// <summary>UTC timestamp when this evidence reference snapshot was observed.</summary>
    public DateTimeOffset? ObservedAtUtc { get; init; }

    /// <summary>UTC timestamp when this evidence reference expires.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    /// <summary>Retention class recorded on this evidence reference.</summary>
    public string? RetentionClass { get; init; }
}
