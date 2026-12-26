using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Recovery;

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
    MailboxIntakeRecoveryMetadata? RecoveryMetadata = null,
    RecoveryFailureClassification? RecoveryClassification = null,
    string? RetryProfileVersion = null,
    bool DeadLettered = false,
    string? PriorIntakeId = null)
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
            RecoveryMetadata: recoveryMetadata,
            RetryProfileVersion: RetryProfileCatalog.VersionV1);

    /// <summary>
    /// Creates an explicit <c>Skipped</c> worker result for a declared out-of-scope mailbox rule or an
    /// equivalent duplicate that already has an authoritative outcome.
    /// </summary>
    public static MailboxIntakeWorkerResult Skipped(
        string reasonCode,
        string? priorIntakeId,
        MailboxIntakeRecoveryMetadata? recoveryMetadata = null,
        RecoveryFailureClassification? classification = null)
        => new(
            MailboxIntakeWorkerResultKind.Skipped,
            reasonCode,
            priorIntakeId,
            "message-intake",
            RetryCount: 0,
            MaxAttempts: 1,
            NextRetryAt: null,
            OwnerRole: classification?.OwnerRole ?? "mailbox-admin",
            SafeNextAction: "none",
            RateLimit: null,
            IntakeState: MailboxIntakeOutcomeState.Terminal,
            RecoveryMetadata: recoveryMetadata is null
                ? null
                : recoveryMetadata with
                {
                    ReasonCode = reasonCode,
                    IntakeState = MailboxIntakeOutcomeState.Terminal,
                },
            RecoveryClassification: classification,
            RetryProfileVersion: classification?.RetryProfileVersion ?? RetryProfileCatalog.VersionV1,
            DeadLettered: false,
            PriorIntakeId: priorIntakeId);

    /// <summary>Creates a bounded recovery result backed by a family <see cref="RecoveryFailureClassification"/>.</summary>
    public static MailboxIntakeWorkerResult FromClassification(
        RecoveryFailureClassification classification,
        MailboxIntakeRecoveryMetadata? recoveryMetadata,
        MailboxIntakeOutcomeState outcomeState,
        bool deadLettered = false,
        string? intakeId = null)
    {
        ArgumentNullException.ThrowIfNull(classification);
        return new MailboxIntakeWorkerResult(
            classification.State == RecoveryFailureClassificationState.Skipped
                ? MailboxIntakeWorkerResultKind.Skipped
                : MailboxIntakeWorkerResultKind.Recoverable,
            classification.ReasonCode,
            intakeId,
            "message-intake",
            classification.RetryCount,
            classification.MaxTotalAttempts,
            classification.NextRetryAtUtc,
            classification.OwnerRole,
            classification.NextAction,
            RateLimit: null,
            IntakeState: outcomeState,
            RecoveryMetadata: recoveryMetadata is null
                ? null
                : recoveryMetadata with
                {
                    ReasonCode = classification.ReasonCode,
                    IntakeState = outcomeState,
                },
            RecoveryClassification: classification,
            RetryProfileVersion: classification.RetryProfileVersion,
            DeadLettered: deadLettered,
            PriorIntakeId: intakeId);
    }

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
                },
            RetryProfileVersion: RetryProfileCatalog.VersionV1);
    }
}
