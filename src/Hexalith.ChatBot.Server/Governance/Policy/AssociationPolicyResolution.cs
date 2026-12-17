namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>A tenant owner's verified selection, or an unavailable policy observation.</summary>
/// <param name="IsVerified">Whether the owner verified the exact current selection.</param>
/// <param name="Snapshot">The effective snapshot when present. A verified null snapshot means no override.</param>
internal readonly record struct AssociationPolicyResolution(bool IsVerified, ImmutableTenantPolicySnapshot? Snapshot)
{
    /// <summary>A current authoritative observation that no tenant override exists.</summary>
    internal static AssociationPolicyResolution Missing { get; } = new(true, null);
}
