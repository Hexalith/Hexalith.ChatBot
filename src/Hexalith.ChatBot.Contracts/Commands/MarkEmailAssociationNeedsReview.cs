using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Moves received mail to review under worker authority.
/// </summary>
public sealed record MarkEmailAssociationNeedsReview(
    string AssociationId,
    string IntakeId,
    AssociationDecisionKind DecisionKind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DecisionNote,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion) : IChatBotCommand
{
    /// <summary>Omit the absent worker note with the client's Newtonsoft serializer as well.</summary>
    public bool ShouldSerializeDecisionNote() => DecisionNote is not null;

    /// <summary>Stable identity for the decision in this review round.</summary>
    public string? DecisionSlotId { get; init; }

    /// <summary>Association stream revision observed before submitting the decision.</summary>
    public long? ExpectedRevision { get; init; }
}
