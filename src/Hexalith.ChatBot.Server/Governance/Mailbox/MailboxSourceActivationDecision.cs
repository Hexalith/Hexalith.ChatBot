using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Fail-closed, metadata-only activation evaluation result for a single governed mailbox source.
/// </summary>
/// <param name="TenantId">Sanitized no-PII tenant identifier token.</param>
/// <param name="MailboxId">Sanitized no-PII mailbox identifier token.</param>
/// <param name="MailboxPatternRef">Sanitized no-PII mailbox pattern reference token.</param>
/// <param name="State">Evaluated activation state (<c>Active</c>, <c>Inactive</c>, <c>Degraded</c>, or <c>Blocked</c>).</param>
/// <param name="ReasonCode">Bounded machine-readable reason code.</param>
/// <param name="OwnerRole">Accountable owner role for remediation.</param>
/// <param name="NextSafeAction">Bounded safe next-action token.</param>
/// <param name="CanActivateProduction">Whether production activation is permitted.</param>
/// <param name="CanPersistTenantMaterial">Whether live tenant-material capture/persistence is permitted.</param>
/// <param name="CanClaimReadiness">Whether M0, onboarding, pilot, or compliance readiness may be claimed.</param>
/// <param name="GateSetId">Validated shared AD-12 gate-set identifier when both A6 and A13 are approved-current.</param>
/// <param name="PolicySnapshotId">Sanitized policy snapshot identifier, when present and safe.</param>
/// <param name="CorrelationId">Sanitized correlation identifier, when present and safe.</param>
/// <param name="EvaluatedAtUtc">Server UTC timestamp of evaluation.</param>
/// <param name="AuditRecorded">Whether pre-commit activation audit was durably recorded by the coordinator.</param>
public sealed record MailboxSourceActivationDecision(
    string TenantId,
    string MailboxId,
    string MailboxPatternRef,
    MailboxSourceActivationState State,
    string ReasonCode,
    string OwnerRole,
    string NextSafeAction,
    bool CanActivateProduction,
    bool CanPersistTenantMaterial,
    bool CanClaimReadiness,
    string? GateSetId,
    string? PolicySnapshotId,
    string? CorrelationId,
    DateTimeOffset EvaluatedAtUtc,
    bool AuditRecorded = false);
