namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Creates one linked immutable mailbox intake retry attempt for a retryable pre-decision failure
/// at the expected revision while converging on the existing source identity.
/// </summary>
/// <param name="RetryIntakeId">ChatBot-owned ULID for the linked retry attempt.</param>
/// <param name="SourceIntakeId">Existing immutable mailbox source intake ULID.</param>
/// <param name="MailboxId">Governed mailbox identifier matching the original source.</param>
/// <param name="ProviderMessageId">Provider message identifier matching the original source.</param>
/// <param name="FailureReasonCode">Typed retryable failure reason code from the intake Retry Profile.</param>
/// <param name="ExpectedRevision">Expected source intake stream revision.</param>
/// <param name="RetryProfileVersion">Versioned Retry Profile governing this attempt.</param>
/// <param name="SchemaVersion">Command schema version.</param>
public sealed record RetryMailboxIntake(
    string RetryIntakeId,
    string SourceIntakeId,
    string MailboxId,
    string ProviderMessageId,
    string FailureReasonCode,
    long ExpectedRevision,
    string RetryProfileVersion = "retry-profile.v1",
    string SchemaVersion = "chatbot.mailbox-intake-retry-command.v1") : IChatBotCommand;
