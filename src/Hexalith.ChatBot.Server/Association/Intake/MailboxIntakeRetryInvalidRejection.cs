using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association.Intake;

/// <summary>
/// Rejection emitted when a <c>RetryMailboxIntake</c> command violates revision, ceiling,
/// source-identity convergence, or retryability rules.
/// </summary>
/// <param name="RetryIntakeId">Submitted retry attempt ULID.</param>
/// <param name="SourceIntakeId">Target source intake ULID.</param>
/// <param name="ReasonCode">Bounded rejection reason code.</param>
public sealed record MailboxIntakeRetryInvalidRejection(
    string RetryIntakeId,
    string SourceIntakeId,
    string ReasonCode) : IRejectionEvent;
