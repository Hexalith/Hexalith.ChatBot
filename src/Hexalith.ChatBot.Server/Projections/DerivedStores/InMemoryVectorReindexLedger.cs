namespace Hexalith.ChatBot.Server.Projections.DerivedStores;

/// <summary>
/// In-process, tenant-partitioned <see cref="IVectorReindexLedger"/> — the seam-first M0 default mirroring
/// <see cref="InMemoryDerivedStore"/>'s lock-guarded, tenant-first nesting. The production swap is a durable
/// tenant-partitioned ledger behind this same interface (alongside the M2 live reindex binding).
/// </summary>
internal sealed class InMemoryVectorReindexLedger : IVectorReindexLedger
{
    private readonly Lock _gate = new();

    // tenantId -> partition prefix ({tenant}:{class}:) -> last-applied source version. Tenant-first nesting keeps a
    // foreign tenant indexing only into its own subtree (it can never read or advance another tenant's watermark).
    private readonly Dictionary<string, Dictionary<string, long>> _byTenant = new(StringComparer.Ordinal);

    // Independent resource keys share the ledger across all activity instances. The original
    // partition-only API remains for empty deliveries, which cannot suppress any resource.
    private readonly Dictionary<(string Tenant, string Key), SemaphoreSlim> _resources = [];

    /// <inheritdoc />
    public async ValueTask<bool> RebuildIfNewerAsync(DerivedStoreClass cls, string tenantId, string resourceId,
        long sourceVersion, Func<ValueTask> rebuild, CancellationToken cancellationToken)
    {
        string key = DerivedStorePartition.KeyFor(cls, tenantId, resourceId);
        SemaphoreSlim gate;
        lock (_gate)
        {
            if (!_resources.TryGetValue((tenantId, key), out gate!))
            {
                _resources.Add((tenantId, key), gate = new SemaphoreSlim(1, 1));
            }
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!ShouldReindex(tenantId, key, sourceVersion)) { return false; }
            await rebuild().ConfigureAwait(false);
            return TryAdvance(tenantId, key, sourceVersion);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public bool ShouldReindex(DerivedStoreClass cls, string tenantId, long sourceVersion)
        => ShouldReindex(tenantId, DerivedStorePartition.PartitionPrefix(cls, tenantId), sourceVersion);

    private bool ShouldReindex(string tenantId, string prefix, long sourceVersion)
    {
        lock (_gate)
        {
            // Pure read — never creates or mutates a partition entry: a redelivery whose work failed last time must still
            // be seen as "needs reindex" until TryAdvance durably commits the watermark.
            return !(_byTenant.TryGetValue(tenantId, out Dictionary<string, long>? partitions)
                && partitions.TryGetValue(prefix, out long lastApplied)
                && sourceVersion <= lastApplied);
        }
    }

    public bool TryAdvance(DerivedStoreClass cls, string tenantId, long sourceVersion)
        => TryAdvance(tenantId, DerivedStorePartition.PartitionPrefix(cls, tenantId), sourceVersion);

    private bool TryAdvance(string tenantId, string prefix, long sourceVersion)
    {
        lock (_gate)
        {
            if (!_byTenant.TryGetValue(tenantId, out Dictionary<string, long>? partitions))
            {
                partitions = new Dictionary<string, long>(StringComparer.Ordinal);
                _byTenant[tenantId] = partitions;
            }

            if (partitions.TryGetValue(prefix, out long lastApplied) && sourceVersion <= lastApplied)
            {
                // Re-delivered or out-of-order correction — last-writer-wins keeps the watermark, no-op.
                return false;
            }

            partitions[prefix] = sourceVersion;
            return true;
        }
    }
}
