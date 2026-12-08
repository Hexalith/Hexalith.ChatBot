namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Metadata-only activation inputs for evaluating a single governed mailbox source.
/// </summary>
/// <param name="TenantId">Bound tenant identifier.</param>
/// <param name="MailboxId">Bound mailbox identifier.</param>
/// <param name="MailboxPatternRef">Governed mailbox pattern reference.</param>
/// <param name="CandidateRevision">Exact deployed candidate revision being evaluated.</param>
/// <param name="IsConfiguredEnabled">Whether the mailbox source is enabled in tenant mailbox configuration.</param>
/// <param name="Freshness">Per-source freshness evidence across membership, delegation, provider permission, and tenant lifecycle.</param>
/// <param name="A6Gate">Exact-candidate A6 data-protection gate evidence.</param>
/// <param name="A13Gate">Exact-candidate A13 owner-execution/authority/audit/fencing gate evidence.</param>
/// <param name="PolicySnapshotId">Optional governing policy snapshot identifier.</param>
/// <param name="CorrelationId">Optional correlation identifier for audit traceability.</param>
/// <param name="InitiatorActorId">Optional initiating owner actor identifier.</param>
/// <param name="ApproverActorId">Optional independent approving owner actor identifier.</param>
public sealed record MailboxSourceActivationEvidence(
    string TenantId,
    string MailboxId,
    string MailboxPatternRef,
    string CandidateRevision,
    bool IsConfiguredEnabled,
    MailboxEvidenceFreshness? Freshness,
    GovernanceGateEvidence? A6Gate,
    GovernanceGateEvidence? A13Gate,
    string? PolicySnapshotId = null,
    string? CorrelationId = null,
    string? InitiatorActorId = null,
    string? ApproverActorId = null);
