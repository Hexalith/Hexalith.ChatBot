using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>A pure synthetic append-only fold, with no runtime registration or persistence path.</summary>
internal sealed class TenantPolicySnapshotHistory
{
    /// <summary>The one association policy stream within each authenticated tenant.</summary>
    internal const string AssociationStreamId = "association-policy";

    /// <summary>Creates an empty synthetic tenant history.</summary>
    public TenantPolicySnapshotHistory() : this([], []) { }

    private TenantPolicySnapshotHistory(ImmutableTenantPolicySnapshot[] snapshots, AssociationPolicyProposal[] proposals)
    {
        Snapshots = Array.AsReadOnly(snapshots);
        Proposals = Array.AsReadOnly(proposals);
    }

    /// <summary>Gets immutable historical versions in append order.</summary>
    public IReadOnlyList<ImmutableTenantPolicySnapshot> Snapshots { get; }

    /// <summary>Gets the immutable set of recorded proposal identities, including superseded attempts.</summary>
    internal IReadOnlyList<AssociationPolicyProposal> Proposals { get; }

    /// <summary>Records a frozen association proposal independently of the active policy revision.</summary>
    internal TenantPolicySnapshotHistory AddProposal(AssociationPolicyProposal proposal)
        => new([.. Snapshots], [.. Proposals, proposal]);

    /// <summary>Appends a prospective version, replays exact reuse, or retains this fold on conflict.</summary>
    public bool TryAppend(ImmutableTenantPolicySnapshot snapshot, out TenantPolicySnapshotHistory history, out bool replay)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        history = this;
        replay = false;
        ImmutableTenantPolicySnapshot? reused = Snapshots.FirstOrDefault(existing =>
            existing.SnapshotId == snapshot.SnapshotId || existing.PolicyVersion == snapshot.PolicyVersion);
        if (reused is not null)
        {
            replay = reused.HasSameContents(snapshot);
            return replay;
        }

        ImmutableTenantPolicySnapshot? previous = Snapshots.LastOrDefault();
        if (snapshot.AssociationAudit is { } audit && !CanAppendAssociation(snapshot, audit, previous))
        {
            return false;
        }

        if (previous is null ? snapshot.RollbackSnapshotId is not null ||
                snapshot.SupersedesSnapshotId != (snapshot.AssociationAudit is null ? null : AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion) :
            snapshot.TenantId != previous.TenantId || snapshot.PolicyVersion <= previous.PolicyVersion ||
            snapshot.EffectiveAtUtc <= previous.EffectiveAtUtc || snapshot.SupersedesSnapshotId != previous.SnapshotId)
        {
            return false;
        }

        if (snapshot.RollbackSnapshotId is { } rollback &&
            !(snapshot.AssociationAudit is not null && rollback == AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion
                ? MatchesAssociationRollback(rollback, snapshot.SchemaVersion, AssociationPolicyValues.Fingerprint(snapshot.Values))
                : Snapshots.Any(existing => existing.SnapshotId == rollback && existing.SchemaVersion == snapshot.SchemaVersion &&
                    existing.HasSameValues(snapshot))))
        {
            return false;
        }

        history = new TenantPolicySnapshotHistory([.. Snapshots, snapshot], [.. Proposals]);
        return true;
    }

    /// <summary>Checks an exact historical association policy, including the built-in revision zero.</summary>
    internal bool MatchesAssociationRollback(string source, string schemaVersion, string fingerprint)
        => source == AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion
            ? schemaVersion == TenantPolicySchemaVersions.M0 &&
                AssociationPolicyValues.Fingerprint(new(TenantPolicySchema.DefaultM0Values)) == fingerprint
            : Snapshots.Any(snapshot => snapshot.SnapshotId == source && snapshot.SchemaVersion == schemaVersion &&
                snapshot.AssociationAudit is not null && AssociationPolicyValues.Fingerprint(snapshot.Values) == fingerprint);

    private bool CanAppendAssociation(ImmutableTenantPolicySnapshot snapshot, AssociationPolicyActivationAudit audit,
        ImmutableTenantPolicySnapshot? previous)
    {
        AssociationPolicyApprovalIntent intent = audit.Intent;
        AssociationPolicyProposal? proposal = Proposals.SingleOrDefault(item => item.Command.PolicyChangeId == intent.ProposalId);
        return proposal is not null &&
            audit.MatchesSnapshot(snapshot, AssociationPolicyValues.Read(snapshot.Values, snapshot.SnapshotId, null).Rules) &&
            intent.PredecessorAuditHash == (previous?.AssociationAudit?.RecordHash ?? WormAuditChainHasher.GenesisPredecessorHash) &&
            intent.InitiatorGrant == $"{proposal.InitiatorGrant.Request.Owner}:{proposal.InitiatorGrant.EvidenceId}:{proposal.InitiatorGrant.Version}" &&
            intent.InitiatorTenantGrant == $"{proposal.InitiatorTenantGrant.Request.Owner}:{proposal.InitiatorTenantGrant.EvidenceId}:{proposal.InitiatorTenantGrant.Version}" &&
            proposal.Command.SourceVersion == intent.ExpectedRevision && intent.ExpectedRevision == (previous?.PolicyVersion ?? 0) &&
            intent.ExpectedRevision == snapshot.PolicyVersion - 1 &&
            intent.SourceSnapshotId == snapshot.SupersedesSnapshotId && intent.ActivatedSnapshotId == snapshot.SnapshotId &&
            intent.RollbackSnapshotId == snapshot.RollbackSnapshotId && intent.SchemaVersion == snapshot.SchemaVersion &&
            intent.ActivatedSnapshotId == proposal.Command.ProposedPolicySnapshotId &&
            intent.RuleScopeFingerprint == proposal.RuleScopeFingerprint &&
            intent.EvaluationRunReference == proposal.Command.EvaluationRunReference &&
            intent.InitiatorId == proposal.Command.RequesterRef && intent.ApproverId == snapshot.ActorId &&
            intent.ApproverId != intent.InitiatorId && intent.ProposalExpiresAtUtc == proposal.ExpiresAtUtc &&
            snapshot.EffectiveAtUtc < proposal.ExpiresAtUtc &&
            intent.EffectivePolicyFingerprint == proposal.Command.NewValueFingerprint &&
            intent.EffectivePolicyFingerprint == AssociationPolicyValues.Fingerprint(snapshot.Values) &&
            TenantPolicySchema.IsSafePolicyToken(audit.AuditReference) &&
            !Snapshots.Any(item => item.AssociationAudit?.AuditReference == audit.AuditReference);
    }
}
