using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

public sealed record MailboxIntakeWorkerResult(
    MailboxIntakeWorkerResultKind Kind,
    string ReasonCode,
    string? IntakeId,
    string OperationClass,
    int RetryCount,
    int MaxAttempts,
    DateTimeOffset? NextRetryAt,
    string OwnerRole,
    string SafeNextAction,
    MailboxRateLimitObservation? RateLimit = null,
    MailboxIntakeOutcomeState IntakeState = MailboxIntakeOutcomeState.Captured,
    MailboxIntakeRecoveryMetadata? RecoveryMetadata = null)
{
    public static MailboxIntakeWorkerResult Submitted(
        string intakeId,
        MailboxIntakeRecoveryMetadata? recoveryMetadata = null)
        => new(
            MailboxIntakeWorkerResultKind.Submitted,
            "submitted",
            intakeId,
            "message-intake",
            RetryCount: 0,
            MaxAttempts: 1,
            NextRetryAt: null,
            OwnerRole: "mailbox-operator",
            SafeNextAction: "none",
            RateLimit: null,
            IntakeState: MailboxIntakeOutcomeState.Captured,
            RecoveryMetadata: recoveryMetadata);

    public static MailboxIntakeWorkerResult Recoverable(
        string reasonCode,
        MailboxIntakeRecoveryMetadata? recoveryMetadata = null,
        MailboxIntakeOutcomeState? overrideState = null,
        DateTimeOffset? nowUtc = null)
    {
        const int retryCount = 1;
        const int maxAttempts = 8;
        MailboxIntakeOutcomeClassification classification = MailboxIntakeOutcomeClassifier.Classify(reasonCode);
        MailboxIntakeOutcomeState effectiveState = overrideState is { } explicitState && Enum.IsDefined(explicitState)
            ? explicitState
            : classification.State;
        bool isRetryable = effectiveState == MailboxIntakeOutcomeState.Retryable && classification.IsRetryable;
        string safeNextAction = isRetryable
            ? "retry-later"
            : string.Equals(classification.SafeNextAction, "retry-later", StringComparison.Ordinal)
                ? "escalate"
                : classification.SafeNextAction;
        DateTimeOffset referenceUtc = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();

        return new MailboxIntakeWorkerResult(
            MailboxIntakeWorkerResultKind.Recoverable,
            classification.ReasonCode,
            null,
            "message-intake",
            retryCount,
            maxAttempts,
            isRetryable ? referenceUtc.AddSeconds(60) : null,
            classification.OwnerRole,
            safeNextAction,
            RateLimit: null,
            IntakeState: effectiveState,
            RecoveryMetadata: recoveryMetadata is null
                ? null
                : recoveryMetadata with
                {
                    ReasonCode = classification.ReasonCode,
                    IntakeState = effectiveState,
                });
    }
}
