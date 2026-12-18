namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Scores deterministic project-association evidence for a mailbox message.
/// </summary>
public sealed record ScoreMailboxMessageAssociation(
    string AssociationId,
    string IntakeId,
    string SourceMailboxId,
    string SourceConversationId,
    string? SourceThreadId,
    IReadOnlyList<AssociationDeterministicSignal> DeterministicSignals,
    AssociationThresholdPolicySnapshot? ThresholdPolicy,
    IReadOnlyList<AssociationCandidate>? Candidates,
    IReadOnlyList<AssociationExclusion>? Exclusions,
    AssociationScoringResult? Result,
    string ScoringKernelVersion,
    MailboxExternalSenderPosture? ExternalSender = null,
    MailboxAuthenticityStrictnessPolicySnapshot? StrictnessPolicy = null,
    MailboxAuthenticityMetadata? Authenticity = null) : IChatBotCommand
{
    /// <summary>Original scoring operation when completing a pending review with a new delivery ID.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PendingOperationId { get; init; }

    /// <summary>Association stream revision observed before scoring. Initial delivery targets revision zero.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? ExpectedRevision { get; init; }
}
