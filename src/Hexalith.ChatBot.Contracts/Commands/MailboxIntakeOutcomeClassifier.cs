using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>
/// Closed, fail-closed classifier mapping mailbox intake outcomes and prerequisite failure reason codes
/// to declared <see cref="MailboxIntakeOutcomeState"/> values, retryability, accountable owner role, and safe next action.
/// </summary>
public static class MailboxIntakeOutcomeClassifier
{
    /// <summary>
    /// Classifies a mailbox intake reason code into a declared <see cref="MailboxIntakeOutcomeClassification"/>.
    /// Unknown or malformed codes fail closed as <see cref="MailboxIntakeOutcomeState.Terminal"/>.
    /// </summary>
    /// <param name="reasonCode">The bounded reason code to classify.</param>
    /// <returns>The deterministic <see cref="MailboxIntakeOutcomeClassification"/>.</returns>
    public static MailboxIntakeOutcomeClassification Classify(string? reasonCode)
    {
        string normalized = IsSafeReasonToken(reasonCode) ? reasonCode! : "malformed_intake_reason";

        return normalized switch
        {
            "captured" or "submitted" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Captured,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-operator",
                SafeNextAction: "none"),

            "graph_throttled" or "graph_partial_access" or "graph_delayed_delivery" or "graph_transient_error" or
            "workflow_lease_expired" or "chatbot_submission_recoverable" or "audit_unavailable" or "dependency_degraded" or
            "idempotency_outcome_unavailable" or "policy_snapshot_unavailable" or
            "mailbox_source_rate_limited" or "service_client_rate_limited" or
            "command_capability_rate_limited" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Retryable,
                normalized,
                IsRetryable: true,
                OwnerRole: "mailbox-operator",
                SafeNextAction: "retry-later"),

            "graph_subscription_expired" or "graph_token_expired" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Retryable,
                normalized,
                IsRetryable: true,
                OwnerRole: "mailbox-admin",
                SafeNextAction: "retry-later"),

            "mailbox_source_quarantined" or "attachment_quarantined" or "unsafe_content_quarantined" or
            "service_client_quarantined" or "command_capability_quarantined" or
            "workflow_poison_quarantined" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Quarantined,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-admin",
                SafeNextAction: "escalate"),

            "authenticity_review_required" or "mailbox_authenticity_anomaly" or "delegated_sender_ambiguous" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Review,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-admin",
                SafeNextAction: "escalate"),

            "consent_basis_missing" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Review,
                normalized,
                IsRetryable: false,
                OwnerRole: "compliance-admin",
                SafeNextAction: "escalate"),

            "a6_contract_unapproved" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "compliance-admin",
                SafeNextAction: "escalate"),

            "graph_permission_revoked" or "graph_permission_drift" or "graph_scope_mismatch" or "tenant_missing" or "tenant_mismatch" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "tenant-admin",
                SafeNextAction: "escalate"),

            "mailbox_out_of_scope_skipped" or "duplicate_suppressed" or "duplicate_provider_message" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-admin",
                SafeNextAction: "none"),

            "mailbox_scope_mismatch" or "mailbox_message_scope_mismatch" or "mailbox_source_disabled" or
            "mailbox_source_inactive" or "mailbox_source_degraded" or "mailbox_source_activation_blocked" or
            "authenticity_blocked" or "authenticity_strictness_invalid" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-admin",
                SafeNextAction: "escalate"),

            "idempotency_conflict_message_intake" or "command_contract_invalid" or
            "authorization_denied" or "authentication_denied" or "canonical_execution_unavailable" or
            "malformed_provider_identity" => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-operator",
                SafeNextAction: "escalate"),

            _ => new MailboxIntakeOutcomeClassification(
                MailboxIntakeOutcomeState.Terminal,
                normalized,
                IsRetryable: false,
                OwnerRole: "mailbox-operator",
                SafeNextAction: "escalate"),
        };
    }

    /// <summary>Determines whether a reason code is a safe bounded non-<c>@</c> token.</summary>
    /// <param name="value">The candidate reason code.</param>
    /// <returns><see langword="true"/> when the value is a safe bounded token; otherwise <see langword="false"/>.</returns>
    public static bool IsSafeReasonToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 120 &&
            value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
}
