using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Deterministic classification of a mailbox intake outcome or prerequisite failure.
/// </summary>
/// <param name="State">Declared <see cref="MailboxIntakeOutcomeState"/>.</param>
/// <param name="ReasonCode">Bounded safe reason code.</param>
/// <param name="IsRetryable">Whether bounded automatic retry is permitted under Retry Profile v1.</param>
/// <param name="OwnerRole">Accountable owner role token.</param>
/// <param name="SafeNextAction">Safe next-action token for operators or callers.</param>
public sealed record MailboxIntakeOutcomeClassification(
    MailboxIntakeOutcomeState State,
    string ReasonCode,
    bool IsRetryable,
    string OwnerRole,
    string SafeNextAction);
