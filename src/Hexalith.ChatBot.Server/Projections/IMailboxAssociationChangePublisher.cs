namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Publishes advisory, tenant-scoped invalidations for effective mailbox association projection writes.</summary>
internal interface IMailboxAssociationChangePublisher
{
    /// <summary>Hints to authorized UI clients that they should refresh the typed query.</summary>
    /// <param name="tenantId">The trusted tenant of the committed projection.</param>
    /// <param name="sourceVersion">The authoritative mailbox capture sequence.</param>
    /// <param name="correlationId">The source's correlation identifier.</param>
    /// <param name="cancellationToken">The cancellation token for best-effort delivery.</param>
    /// <returns>The advisory delivery task.</returns>
    Task PublishChangedAsync(string tenantId, long sourceVersion, string correlationId, CancellationToken cancellationToken = default);
}
