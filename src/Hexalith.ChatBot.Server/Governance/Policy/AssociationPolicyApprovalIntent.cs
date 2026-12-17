using System.Collections.Immutable;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Exact prospective activation and the evidence to be co-committed with it.</summary>
/// <param name="TenantId">The exact authenticated tenant.</param>
/// <param name="ProposalId">The frozen proposal identity.</param>
/// <param name="ExpectedRevision">The expected active policy revision.</param>
/// <param name="SourceSnapshotId">The currently active snapshot identifier.</param>
/// <param name="ActivatedSnapshotId">The prospective snapshot identifier.</param>
/// <param name="RollbackSnapshotId">The optional historical source of restored values.</param>
/// <param name="EffectivePolicyFingerprint">The digest of the normalized effective association policy.</param>
/// <param name="SchemaVersion">The closed tenant policy schema version.</param>
/// <param name="ScorerVersion">The compatible scoring kernel version.</param>
/// <param name="InitiatorId">The submitting human administrator.</param>
/// <param name="ApproverId">The independent approving human administrator.</param>
/// <param name="InitiatorGrant">The current ChatBot grant for the initiator.</param>
/// <param name="ApproverGrant">The current ChatBot grant for the approver.</param>
/// <param name="RuleScopeFingerprint">The digest of the verified rule scope.</param>
/// <param name="EvaluationRunReference">The owner-resolved calibration reference when applicable.</param>
/// <param name="ReasonCode">The safe approval reason code.</param>
/// <param name="Justification">The justification for approving the exact change.</param>
/// <param name="ProposalExpiresAtUtc">The frozen proposal expiry in UTC.</param>
/// <param name="CorrelationId">The trace identifier for approval.</param>
/// <param name="InitiatorTenantGrant">The current Tenants owner grant for the initiator.</param>
/// <param name="ApproverTenantGrant">The current Tenants owner grant for the approver.</param>
/// <param name="ApproverOrigin">The approving operation surface.</param>
/// <param name="PredecessorAuditHash">The hash linking the prior activation audit.</param>
/// <param name="RuleBindings">The immutable set of approved mailbox selector bindings.</param>
internal sealed record AssociationPolicyApprovalIntent(
    string TenantId,
    string ProposalId,
    long ExpectedRevision,
    string SourceSnapshotId,
    string ActivatedSnapshotId,
    string? RollbackSnapshotId,
    string EffectivePolicyFingerprint,
    string SchemaVersion,
    string ScorerVersion,
    string InitiatorId,
    string ApproverId,
    string InitiatorGrant,
    string ApproverGrant,
    string RuleScopeFingerprint,
    string? EvaluationRunReference,
    string ReasonCode,
    string Justification,
    DateTimeOffset ProposalExpiresAtUtc,
    string CorrelationId,
    string InitiatorTenantGrant,
    string ApproverTenantGrant,
    string ApproverOrigin,
    string PredecessorAuditHash,
    ImmutableArray<AssociationPolicyApprovedRuleBinding> RuleBindings);
