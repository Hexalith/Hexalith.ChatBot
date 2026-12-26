using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// M0 controlled-mailbox configuration: exactly one tenant mailbox pattern is active.
/// </summary>
/// <param name="MailboxId">Controlled mailbox provider id.</param>
/// <param name="SourceContext">Opaque source context recorded with intake commands.</param>
/// <param name="ControlState">
/// FR74 governance control state. <see cref="MailboxSourceControlState.Disabled"/> means the source was disabled
/// through the two-person admin path and intake must be blocked before any Graph fetch. Distinct from the Story 7.3
/// mailbox-configuration <c>IsEnabled</c> flag.
/// </param>
/// <param name="RateLimit">
/// Story 7.14 per-source intake rate-limit budget, or <see langword="null"/> when no limit is configured. Append-only
/// field: a configured budget defers (never drops) intake that exceeds the bounded per-window limit, independently of
/// the <see cref="ControlState"/> control-state blocks.
/// </param>
/// <param name="ActivationState">
/// Governed mailbox source activation posture (<c>Active</c>, <c>Inactive</c>, <c>Degraded</c>, or <c>Blocked</c>).
/// Any state other than <see cref="MailboxSourceActivationState.Active"/> blocks Graph fetch before submission.
/// </param>
/// <param name="DegradationReasonCode">
/// Optional bounded safe reason code explaining why the mailbox source is inactive, degraded, or blocked.
/// </param>
/// <param name="AuthenticityStrictness">Configured inbound authenticity strictness policy (<c>Strict</c> or <c>Paranoid</c>; <c>Permissive</c> is forbidden).</param>
/// <param name="AuthenticityPolicyVersion">Policy version token for the authenticity strictness snapshot.</param>
/// <param name="AuthenticityPolicyReasonCode">Reason token for the authenticity strictness snapshot.</param>
/// <param name="ConsentBasis">Optional tenant-bound consent/lawful-basis snapshot attached to intake commands.</param>
/// <param name="DataClassContract">Optional A6 field-level data-class contract attached to intake commands.</param>
public sealed record ControlledMailboxPattern(
    string MailboxId,
    string SourceContext,
    MailboxSourceControlState ControlState = MailboxSourceControlState.Active,
    MailboxRateLimitState? RateLimit = null,
    MailboxSourceActivationState ActivationState = MailboxSourceActivationState.Active,
    string? DegradationReasonCode = null,
    MailboxAuthenticityStrictness AuthenticityStrictness = MailboxAuthenticityStrictness.Strict,
    string AuthenticityPolicyVersion = "policy-unavailable",
    string AuthenticityPolicyReasonCode = "policy-unavailable",
    MailboxIntakeConsentBasisSnapshot? ConsentBasis = null,
    MailboxSourceDataClassContract? DataClassContract = null,
    IReadOnlyList<MailboxExclusionRule>? ExclusionRules = null);
