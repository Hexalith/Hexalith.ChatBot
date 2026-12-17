namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Reads the current effective tenant-owned association policy or verifies its absence.</summary>
internal interface IAssociationPolicySource
{
    /// <summary>Returns verified selection only for an exact, current tenant policy observation.</summary>
    ValueTask<AssociationPolicyResolution> ReadAsync(string tenantId, CancellationToken token);
}
