namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Metadata-only evidence pointer used by association scoring; never raw mailbox or project payload.
/// </summary>
public sealed record AssociationEvidenceReference(
    string EvidenceReference,
    string EvidenceFingerprint,
    string EvidenceKind,
    string? SignalClass = null,
    string? MatchedValueDisplayToken = null,
    string? VisibilityState = null,
    string? RedactionState = null,
    string? FreshnessState = null,
    double? ConfidenceContribution = null)
{
    /// <summary>Retention policy applied to this reference, absent on historical evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionClass { get; init; }
}
