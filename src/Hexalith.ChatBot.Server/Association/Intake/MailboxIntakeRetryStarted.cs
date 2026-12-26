using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association.Intake;

/// <summary>
/// Event recording a linked immutable mailbox intake retry attempt converging on an existing
/// source intake identity without creating a second source or downstream artifact.
/// </summary>
/// <param name="RetryIntakeId">Unique ULID for this retry attempt.</param>
/// <param name="SourceIntakeId">Existing immutable source intake ULID.</param>
/// <param name="MailboxId">Governed mailbox identifier.</param>
/// <param name="ProviderMessageId">Provider message identifier.</param>
/// <param name="FailureReasonCode">Typed retryable failure reason code.</param>
/// <param name="ExpectedRevision">Source intake revision consumed by this retry.</param>
/// <param name="AttemptNumber">1-based retry attempt number (excluding the initial attempt).</param>
/// <param name="MaxAutomaticRetries">Maximum automatic retries permitted by the active Retry Profile.</param>
/// <param name="RetryProfileVersion">Retry Profile version governing this attempt.</param>
/// <param name="NextRetryAtUtc">Deterministic full-jitter UTC retry instant.</param>
/// <param name="OwnerRole">Accountable owner role for triage.</param>
/// <param name="StartedAtUtc">Server UTC timestamp when the retry was recorded.</param>
/// <param name="CorrelationId">Correlation ULID.</param>
public sealed record MailboxIntakeRetryStarted(
    string RetryIntakeId,
    string SourceIntakeId,
    string MailboxId,
    string ProviderMessageId,
    string FailureReasonCode,
    long ExpectedRevision,
    int AttemptNumber,
    int MaxAutomaticRetries,
    string RetryProfileVersion,
    DateTimeOffset NextRetryAtUtc,
    string OwnerRole,
    DateTimeOffset StartedAtUtc,
    string CorrelationId) : IEventPayload;
