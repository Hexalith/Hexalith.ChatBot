using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Dapr <see cref="IReadModelStore"/>-backed dead-letter store writing tenant-partitioned metadata-only
/// entries into <see cref="ChatBotReadModelStoreNames.StateStoreName"/> (<c>chatbot-statestore</c>).
/// </summary>
internal sealed class ReadModelCorrectionPropagationDeadLetterStore(IReadModelStore readModelStore)
    : ICorrectionPropagationDeadLetterStore
{
    /// <inheritdoc/>
    public async ValueTask RecordAsync(CorrectionPropagationDeadLetterEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string entryKey = CorrectionPropagationDeadLetterEntry.KeyFor(entry.TenantId, entry.WorkflowInstanceId);
        ReadModelWriteContext writeContext = new(
            Category: nameof(CorrectionPropagationDeadLetterEntry),
            CorrelationId: entry.CorrelationId);
        _ = await ReadModelWritePolicy
            .UpdateAsync<CorrectionPropagationDeadLetterEntry>(
                readModelStore,
                ChatBotReadModelStoreNames.StateStoreName,
                entryKey,
                _ => entry,
                writeContext,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        string indexKey = CorrectionPropagationDeadLetterEntry.IndexKeyFor(entry.TenantId);
        _ = await ReadModelWritePolicy
            .UpdateAsync<string[]>(
                readModelStore,
                ChatBotReadModelStoreNames.StateStoreName,
                indexKey,
                existing =>
                {
                    HashSet<string> ids = existing is null
                        ? new(StringComparer.Ordinal)
                        : new(existing, StringComparer.Ordinal);
                    _ = ids.Add(entry.WorkflowInstanceId);
                    return ids.Order(StringComparer.Ordinal).ToArray();
                },
                writeContext,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask<CorrectionPropagationDeadLetterEntry?> TryGetAsync(
        string tenantId,
        string workflowInstanceId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowInstanceId);
        ReadModelEntry<CorrectionPropagationDeadLetterEntry> stored = await readModelStore
            .GetAsync<CorrectionPropagationDeadLetterEntry>(
                ChatBotReadModelStoreNames.StateStoreName,
                CorrectionPropagationDeadLetterEntry.KeyFor(tenantId, workflowInstanceId),
                cancellationToken)
            .ConfigureAwait(false);
        return stored.Value is { } entry && string.Equals(entry.TenantId, tenantId, StringComparison.Ordinal)
            ? entry
            : null;
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<CorrectionPropagationDeadLetterEntry>> ListForTenantAsync(
        string tenantId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ReadModelEntry<string[]> index = await readModelStore
            .GetAsync<string[]>(
                ChatBotReadModelStoreNames.StateStoreName,
                CorrectionPropagationDeadLetterEntry.IndexKeyFor(tenantId),
                cancellationToken)
            .ConfigureAwait(false);
        if (index.Value is not { Length: > 0 } workflowIds)
        {
            return [];
        }

        List<CorrectionPropagationDeadLetterEntry> entries = [];
        foreach (string workflowId in workflowIds)
        {
            CorrectionPropagationDeadLetterEntry? entry = await TryGetAsync(tenantId, workflowId, cancellationToken)
                .ConfigureAwait(false);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }
}
