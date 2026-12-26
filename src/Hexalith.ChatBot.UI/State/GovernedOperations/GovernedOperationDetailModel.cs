using Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.UI.State.GovernedOperations;

/// <summary>Authorized, display-only metadata for the operation detail.</summary>
/// <param name="OperationId">The addressed operation identifier.</param>
/// <param name="CommandId">The reported command identifier.</param>
/// <param name="CorrelationId">The reported correlation identifier.</param>
/// <param name="ExecutionState">The reported canonical execution state, if available.</param>
/// <param name="ProjectionState">The reported projection state, if available.</param>
/// <param name="LegacyCompletionStatus">The reported completion status for a legacy record only.</param>
/// <param name="Origin">The immutable origin wire token, if available.</param>
/// <param name="CanonicalRevision">The reported canonical revision, if available.</param>
/// <param name="CommittedRevision">The reported effect revision, if available.</param>
/// <param name="ReasonCode">The catalog code describing the reported status.</param>
/// <param name="RetryCount">The recorded number of retries.</param>
/// <param name="CanonicalAttempt">The one-based canonical attempt, when supplied by a valid canonical retry count.</param>
/// <param name="MaxAttempts">The server's reported attempt ceiling.</param>
/// <param name="CanonicalRetryEligible">The reported canonical eligibility, absent for legacy status.</param>
/// <param name="HasPartialOutputs">The reported partial-output marker, if supplied.</param>
/// <param name="PriorOutcome">The returned prior outcome metadata, if supplied.</param>
/// <param name="TerminalReason">The catalog code describing the terminal outcome, if supplied.</param>
/// <param name="SafeNextActions">Returned next-action codes allowed for read-only inspection.</param>
internal sealed record GovernedOperationDetailModel(
    string OperationId,
    string CommandId,
    string CorrelationId,
    CommandExecutionState? ExecutionState,
    CommandProjectionState? ProjectionState,
    OperationCompletionStatus? LegacyCompletionStatus,
    string? Origin,
    long? CanonicalRevision,
    long? CommittedRevision,
    string ReasonCode,
    int RetryCount,
    int? CanonicalAttempt,
    int MaxAttempts,
    bool? CanonicalRetryEligible,
    bool? HasPartialOutputs,
    GovernedOperationPriorOutcomeModel? PriorOutcome,
    string? TerminalReason,
    IReadOnlyList<ChatBotMessageNextAction> SafeNextActions,
    string? PredecessorOperationId = null,
    string? SuccessorOperationId = null,
    string? RetryProfileVersion = null,
    string? FailureClassification = null,
    string? OperationalState = null,
    bool? IsTerminal = null,
    string? OwnerRole = null);
