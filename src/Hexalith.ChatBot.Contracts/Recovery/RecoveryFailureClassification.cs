using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Recovery;

/// <summary>
/// Complete, metadata-only failure classification emitted when a mailbox intake, participant resolution,
/// association, projection, or correction operation fails or requires recovery.
/// </summary>
/// <param name="Family">The workflow family that produced this classification.</param>
/// <param name="State">One of the seven closed classification states.</param>
/// <param name="ReasonCode">Stable FR77 catalog reason code.</param>
/// <param name="RetryCount">Automatic retries already performed (excluding the initial attempt).</param>
/// <param name="MaxAutomaticRetries">Maximum automatic retries permitted by the active Retry Profile.</param>
/// <param name="RetryProfileVersion">Versioned Retry Profile applied to this decision.</param>
/// <param name="OwnerRole">Accountable role responsible for triage or recovery.</param>
/// <param name="NextAction">Safe next action token.</param>
/// <param name="ManualRecoveryCommand">Named manual recovery or successor command, when applicable.</param>
/// <param name="OperationId">Stable operation ULID.</param>
/// <param name="CorrelationId">Stable correlation ULID.</param>
/// <param name="IsTerminal">Whether the workflow instance is terminal and cannot reopen in place.</param>
/// <param name="RetryEligible">Whether bounded retry or authorized recovery is currently eligible.</param>
/// <param name="OperationalState">Stale, waiting, blocked, ready, or terminal indicator.</param>
/// <param name="SourcePreserved">Confirms the immutable source record remains intact.</param>
/// <param name="UncommittedEffectReportedComplete">Always false: uncommitted effects are never reported complete.</param>
/// <param name="NextRetryAtUtc">UTC instant when the next automatic retry is due, when retryable.</param>
/// <param name="PredecessorOperationId">Optional predecessor operation or workflow ULID.</param>
/// <param name="SuccessorOperationId">Optional declared successor operation or workflow ULID.</param>
public sealed record RecoveryFailureClassification(
    RecoveryOperationFamily Family,
    RecoveryFailureClassificationState State,
    string ReasonCode,
    int RetryCount,
    int MaxAutomaticRetries,
    string RetryProfileVersion,
    string OwnerRole,
    string NextAction,
    string? ManualRecoveryCommand,
    string OperationId,
    string CorrelationId,
    bool IsTerminal,
    bool RetryEligible,
    OperationalStatusIndicator OperationalState,
    bool SourcePreserved = true,
    bool UncommittedEffectReportedComplete = false,
    DateTimeOffset? NextRetryAtUtc = null,
    string? PredecessorOperationId = null,
    string? SuccessorOperationId = null)
{
    /// <summary>Total attempts allowed including the initial attempt.</summary>
    public int MaxTotalAttempts => MaxAutomaticRetries + 1;
}
