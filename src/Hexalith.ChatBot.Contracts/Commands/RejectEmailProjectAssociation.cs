using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Records an authorized reviewer decision to reject all current project-association candidates.
/// </summary>
public sealed record RejectEmailProjectAssociation(
    string AssociationId,
    string IntakeId,
    AssociationDecisionKind DecisionKind,
    string? DecisionNote,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion) : IChatBotCommand
{
    /// <summary>Stable identity for the decision in this review round.</summary>
    public string? DecisionSlotId { get; init; }

    /// <summary>Association stream revision observed before submitting the decision.</summary>
    public long? ExpectedRevision { get; init; }

    /// <summary>Required disposition reason, independent of optional rationale.</summary>
    public string? Reason { get; init; }
}
