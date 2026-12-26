using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Metadata-only, tenant/mailbox/source-partitioned dead-letter or quarantine entry produced when
/// mailbox intake exhausts its Retry Profile ceiling or encounters poison work.
/// </summary>
/// <param name="TenantId">Trusted tenant identifier.</param>
/// <param name="MailboxId">Governed mailbox identifier.</param>
/// <param name="ProviderMessageId">Provider message identifier.</param>
/// <param name="SourceIntakeId">Optional existing source intake ULID.</param>
/// <param name="ReasonCode">Stable FR77 catalog reason code.</param>
/// <param name="ClassificationState">Classification state (<c>Failed</c>, <c>Quarantined</c>, or <c>Terminal</c>).</param>
/// <param name="RetryCount">Automatic retries executed before dead-lettering.</param>
/// <param name="MaxAutomaticRetries">Configured Retry Profile ceiling.</param>
/// <param name="RetryProfileVersion">Retry Profile version applied.</param>
/// <param name="OwnerRole">Accountable owner role.</param>
/// <param name="ManualRecoveryCommand">Named manual recovery command.</param>
/// <param name="CorrelationId">Correlation ULID.</param>
/// <param name="RecordedAtUtc">Server UTC timestamp when recorded.</param>
/// <param name="IsPoison">True when quarantined as poison work.</param>
public sealed record MailboxIntakeDeadLetterEntry(
    string TenantId,
    string MailboxId,
    string ProviderMessageId,
    string? SourceIntakeId,
    string ReasonCode,
    RecoveryFailureClassificationState ClassificationState,
    int RetryCount,
    int MaxAutomaticRetries,
    string RetryProfileVersion,
    string OwnerRole,
    string? ManualRecoveryCommand,
    string CorrelationId,
    DateTimeOffset RecordedAtUtc,
    bool IsPoison);
