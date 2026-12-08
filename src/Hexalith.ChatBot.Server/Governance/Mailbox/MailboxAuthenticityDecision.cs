using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed authenticity evaluation decision for a mailbox message intake command.
/// </summary>
/// <param name="OutcomeState">Declared <see cref="MailboxIntakeOutcomeState"/> (<c>Captured</c>, <c>Review</c>, or <c>Terminal</c>).</param>
/// <param name="ReasonCode">Bounded safe reason code describing the authenticity outcome.</param>
/// <param name="IsInvalidPolicy">Indicates that the requested strictness policy is forbidden (<c>permissive</c>) or undefined.</param>
/// <param name="HasAnomaly">Indicates whether any authenticity verdict, header discrepancy, or delegation ambiguity was observed.</param>
/// <param name="EffectiveStrictness">Applied strictness mode (<c>Strict</c> or <c>Paranoid</c>; defaults to <c>Strict</c> when omitted).</param>
/// <param name="VerdictProvenance">Always <c>provider-supplied-unverified</c> to record passthrough semantics without claiming re-verification.</param>
/// <param name="ReviewReasonCodes">Finite, non-<c>@</c> reason tokens explaining any observed anomaly.</param>
/// <param name="IsExternalSender">External sender posture preserved from source identity.</param>
/// <param name="DelegatedSenderState">Optional delegated sender posture state.</param>
internal sealed record MailboxAuthenticityDecision(
    MailboxIntakeOutcomeState OutcomeState,
    string ReasonCode,
    bool IsInvalidPolicy,
    bool HasAnomaly,
    MailboxAuthenticityStrictness EffectiveStrictness,
    string VerdictProvenance,
    IReadOnlyList<string> ReviewReasonCodes,
    bool IsExternalSender,
    MailboxDelegatedSenderState? DelegatedSenderState);
