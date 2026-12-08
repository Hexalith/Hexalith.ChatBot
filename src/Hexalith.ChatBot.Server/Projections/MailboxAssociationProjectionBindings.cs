namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Resolves only trusted composition bindings. Missing or ambiguous bindings grant no access.</summary>
internal sealed class MailboxAssociationProjectionBindings(IEnumerable<MailboxAssociationProjectionBinding> candidates)
{
    private readonly Dictionary<string, MailboxAssociationProjectionBinding> _bindings = candidates
        .GroupBy(static binding => binding.TenantId, StringComparer.Ordinal)
        .Where(static group => group.Count() == 1)
        .ToDictionary(static group => group.Key, static group => group.Single(), StringComparer.Ordinal);

    /// <summary>Enumerates the admitted subscriptions at startup.</summary>
    public IEnumerable<MailboxAssociationProjectionBinding> All => _bindings.Values;

    /// <summary>Gets the exact tenant binding or null. No shared-component fallback is permitted.</summary>
    public MailboxAssociationProjectionBinding? Find(string tenantId) => _bindings.GetValueOrDefault(tenantId);
}
