namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Supplies exact audit participation for the controlled approval fold.</summary>
internal interface IAssociationPolicyAuditAuthority
{
    /// <summary>Returns material to append with activation, without independently changing the policy.</summary>
    ValueTask<AssociationPolicyAuditEvidence?> PrepareAsync(AssociationPolicyApprovalIntent intent, CancellationToken token);
}
