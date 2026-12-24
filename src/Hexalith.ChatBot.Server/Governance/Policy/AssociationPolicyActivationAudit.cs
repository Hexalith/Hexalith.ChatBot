using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.EventStore.Client.Subscriptions;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Immutable audit participation stored in the same version as association activation.</summary>
/// <param name="Intent">The frozen approval with its policy, grant, and selector bindings.</param>
/// <param name="AuditReference">The audit owner's opaque participation reference.</param>
/// <param name="Envelope">The canonical metadata-only envelope committed with the version.</param>
internal sealed record AssociationPolicyActivationAudit(AssociationPolicyApprovalIntent Intent, string AuditReference, AuditEnvelope Envelope)
{
    internal string? EvaluationRunReference => Intent.EvaluationRunReference;

    /// <summary>Gets the controlled chain hash to bind the next activation to this record.</summary>
    internal string RecordHash => WormAuditChainHasher.ComputeRecordHash(Envelope, Intent.PredecessorAuditHash, Intent.ExpectedRevision);

    /// <summary>Builds the exact immutable audit metadata expected of the controlled owner.</summary>
    internal static AuditEnvelope ExpectedEnvelope(AssociationPolicyApprovalIntent intent, string auditReference, DateTimeOffset observedAtUtc)
        => new(intent.TenantId, intent.ApproverId, "human", nameof(ApproveTenantPolicyChange), TenantPolicySnapshotHistory.AssociationStreamId,
            "approved", intent.ReasonCode, intent.CorrelationId, observedAtUtc, intent.ActivatedSnapshotId,
            Array.AsReadOnly(new[]
            {
                $"approval:{EventStorePayloadFingerprint.Compute(JsonSerializer.SerializeToUtf8Bytes(intent))}",
                $"audit:{auditReference}",
            }), null, "PendingApproval->Active", CoarseUserFacingRedactionStage.MetadataOnlyDecision, "activated", AuditCommitPhase.PostCommit,
            "chatbot.audit-envelope.v1", intent.PredecessorAuditHash, intent.ApproverOrigin, "synthetic-association-policy");

    /// <summary>Checks exact metadata, including the separately allocated evidence references.</summary>
    internal bool MatchesEnvelope()
    {
        if (Envelope is null || Envelope.Timestamp.Offset != TimeSpan.Zero || !TenantPolicySchema.IsSafePolicyToken(AuditReference) ||
            Intent.RuleBindings.IsDefault)
        {
            return false;
        }

        AuditEnvelope expected = ExpectedEnvelope(Intent, AuditReference, Envelope.Timestamp);
        return (Envelope with { SourceEvidenceRefs = expected.SourceEvidenceRefs }) == expected &&
            Envelope.SourceEvidenceRefs is not null && Envelope.SourceEvidenceRefs.SequenceEqual(expected.SourceEvidenceRefs, StringComparer.Ordinal);
    }

    /// <summary>Checks the approved version, values, and mailbox scope before the policy can be used.</summary>
    internal bool MatchesSnapshot(ImmutableTenantPolicySnapshot snapshot, IReadOnlyList<MailboxRoutingRule> rules)
        => MatchesEnvelope() && AuditReference == snapshot.ProvenanceReference &&
            Intent.TenantId == snapshot.TenantId && Intent.ActivatedSnapshotId == snapshot.SnapshotId &&
            Intent.ExpectedRevision == snapshot.PolicyVersion - 1 && Intent.ApproverId == snapshot.ActorId &&
            Intent.InitiatorId != Intent.ApproverId && Intent.SchemaVersion == snapshot.SchemaVersion &&
            Intent.ScorerVersion == AssociationPolicyValues.ExpectedScorerVersion(
                AssociationPolicyValues.Read(snapshot.Values, snapshot.SnapshotId, Intent.EvaluationRunReference)) &&
            Intent.SourceSnapshotId == snapshot.SupersedesSnapshotId && Intent.RollbackSnapshotId == snapshot.RollbackSnapshotId &&
            Envelope.Timestamp <= snapshot.EffectiveAtUtc && snapshot.EffectiveAtUtc < Intent.ProposalExpiresAtUtc &&
            Intent.EffectivePolicyFingerprint == AssociationPolicyValues.Fingerprint(snapshot.Values) &&
            Intent.RuleBindings.All(binding => binding is not null && TenantPolicySchema.IsSafePolicyToken(binding.MailboxId) &&
                TenantPolicySchema.IsSafePolicyToken(binding.SourceContext) && rules.Any(rule => rule.RoutingRuleId == binding.RoutingRuleId &&
                    rule.SourceContext == (rule.Kind == MailboxRoutingRuleKind.MailboxSource ? binding.MailboxId : binding.SourceContext))) &&
            rules.All(rule => Intent.RuleBindings.Any(binding => binding.RoutingRuleId == rule.RoutingRuleId));
}
