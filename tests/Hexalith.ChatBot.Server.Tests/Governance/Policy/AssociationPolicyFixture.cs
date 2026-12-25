using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Policy;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

/// <summary>Creates explicitly controlled audited policy evidence for scoring tests.</summary>
internal static class AssociationPolicyFixture
{
    /// <summary>Builds a version-one snapshot and audit bound to the supplied values and mailbox scope.</summary>
    internal static AssociationPolicyResolution Create(string tenantId, string snapshotId, DateTimeOffset effectiveAtUtc,
        TenantPolicyChangeSet values, IReadOnlyList<AssociationPolicyApprovedRuleBinding>? ruleBindings = null,
        string? evaluationRunReference = null)
    {
        const string AuditReference = "synthetic-policy-audit";
        string defaultId = AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion;
        string schemaVersion = values.Values.Any(static value =>
            TenantPolicySchema.TryGetDefinition(value.KnobId, out TenantPolicyKnobDefinition definition) &&
            definition.SchemaVersion == TenantPolicySchemaVersions.M1Preview)
            ? TenantPolicySchemaVersions.M1Preview
            : TenantPolicySchemaVersions.M0;
        EffectiveAssociationPolicy effective = AssociationPolicyValues.Read(values, snapshotId, null);
        var intent = new AssociationPolicyApprovalIntent(tenantId, "synthetic-proposal", 0, defaultId, snapshotId, null,
            AssociationPolicyValues.Fingerprint(values), schemaVersion, AssociationPolicyValues.ExpectedScorerVersion(effective),
            "synthetic-initiator", "synthetic-approver", "synthetic-admin-grant", "synthetic-approval-grant", "synthetic-scope",
            evaluationRunReference, "synthetic-approval", "Approved the controlled fixture.", effectiveAtUtc.AddMinutes(5), "synthetic-correlation",
            "synthetic-initiator-tenant-grant", "synthetic-approver-tenant-grant", "ui", WormAuditChainHasher.GenesisPredecessorHash,
            [.. ruleBindings ?? []]);
        var evidence = new AssociationPolicyActivationAudit(intent, AuditReference,
            AssociationPolicyActivationAudit.ExpectedEnvelope(intent, AuditReference, effectiveAtUtc));
        return new(true, new ImmutableTenantPolicySnapshot(tenantId, snapshotId, 1, schemaVersion,
            effectiveAtUtc, intent.ApproverId, AuditReference, "synthetic-redaction", "synthetic-retention", "synthetic-hold",
            "synthetic-export", "synthetic-backup", "synthetic-encryption", values, defaultId, associationAudit: evidence));
    }
}
