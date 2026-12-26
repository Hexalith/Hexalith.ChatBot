namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Records a terminal typed failure on a <c>Received</c> association workflow after retry exhaustion
/// or a non-retryable pre-decision failure while preserving the immutable source record.
/// </summary>
/// <param name="AssociationId">Association workflow identity.</param>
/// <param name="IntakeId">Immutable source intake identity.</param>
/// <param name="CandidateEvidenceFingerprint">Immutable capture digest for the source email.</param>
/// <param name="SourceVersion">Version of the source capture.</param>
/// <param name="SchemaVersion">Command schema version.</param>
/// <param name="DecisionSlotId">Stable decision slot for the failed round.</param>
/// <param name="ExpectedRevision">Expected association stream revision.</param>
/// <param name="FailureReasonCode">Typed failure reason code from the association Retry Profile.</param>
/// <param name="AttemptCount">Total attempts executed including the initial attempt.</param>
/// <param name="RetryProfileVersion">Versioned Retry Profile governing this failure classification.</param>
public sealed record MarkEmailAssociationFailed(
    string AssociationId,
    string IntakeId,
    string CandidateEvidenceFingerprint,
    long SourceVersion,
    string SchemaVersion,
    string DecisionSlotId,
    long ExpectedRevision,
    string FailureReasonCode,
    int AttemptCount,
    string RetryProfileVersion = "retry-profile.v1") : IChatBotCommand;
