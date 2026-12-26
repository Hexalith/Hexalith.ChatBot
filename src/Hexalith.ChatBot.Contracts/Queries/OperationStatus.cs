using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Queries;

public sealed record OperationStatus(
    string OperationId,
    string CommandId,
    string CorrelationId,
    LifecycleState LifecycleState,
    int RetryCount,
    OperationCompletionStatus CompletionStatus,
    OperationAuditStatus AuditStatus,
    OperationStatusPartialOutputs PartialOutputs,
    IReadOnlyList<string> SafeNextActions,
    string? TerminalReason,
    DateTimeOffset AcceptedAt,
    DateTimeOffset LastUpdatedAt,
    string OperationClass = "command-execution",
    int MaxAttempts = 1,
    DateTimeOffset? NextRetryAt = null,
    string? DuplicateSafetyNote = null,
    string? OwnerRole = null,
    string? FailureReasonCode = null,
    string? TerminalReasonCode = null,
    string? OriginalOperationId = null,
    int DuplicateAttemptCount = 0,
    string? WorkflowInstanceId = null,
    string? WorkflowStatus = null,
    int WorkflowRetryCount = 0,
    string? WorkflowLastFailureCode = null,
    CommandExecutionState? ExecutionState = null,
    CommandProjectionState? ProjectionState = null,
    long? CanonicalRevision = null,
    long? ExpectedRevision = null,
    long? CommittedRevision = null,
    ChatBotSurfaceOrigin? Origin = null,
    IReadOnlyList<string>? ResourceIds = null,
    DateTimeOffset? CreatedAt = null,
    string? EquivalenceVersion = null,
    string? PredecessorOperationId = null,
    Hexalith.ChatBot.Contracts.CommandOperationTransitionMetadata? LastTransition = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? HasPartialOutputs = null,
    string ReasonCode = Hexalith.ChatBot.Contracts.Messages.ChatBotMessageCodes.CommandAccepted,
    bool RetryEligible = false,
    OperationPriorOutcome? PriorOutcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? SuccessorOperationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RetryProfileVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    RecoveryFailureClassificationState? FailureClassification = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    OperationalStatusIndicator? OperationalState = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? IsTerminal = null);
