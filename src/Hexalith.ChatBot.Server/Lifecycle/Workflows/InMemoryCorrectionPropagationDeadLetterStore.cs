using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// In-memory tenant-partitioned dead-letter store used when Dapr read-model state stores are not enabled.
/// </summary>
internal sealed class InMemoryCorrectionPropagationDeadLetterStore : ICorrectionPropagationDeadLetterStore
{
    private readonly ConcurrentDictionary<string, CorrectionPropagationDeadLetterEntry> _entries = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public ValueTask RecordAsync(CorrectionPropagationDeadLetterEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        _entries[CorrectionPropagationDeadLetterEntry.KeyFor(entry.TenantId, entry.WorkflowInstanceId)] = entry;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<CorrectionPropagationDeadLetterEntry?> TryGetAsync(
        string tenantId,
        string workflowInstanceId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowInstanceId);
        cancellationToken.ThrowIfCancellationRequested();
        bool found = _entries.TryGetValue(
            CorrectionPropagationDeadLetterEntry.KeyFor(tenantId, workflowInstanceId),
            out CorrectionPropagationDeadLetterEntry? entry);
        return ValueTask.FromResult(found && string.Equals(entry?.TenantId, tenantId, StringComparison.Ordinal) ? entry : null);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<CorrectionPropagationDeadLetterEntry>> ListForTenantAsync(
        string tenantId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        cancellationToken.ThrowIfCancellationRequested();
        CorrectionPropagationDeadLetterEntry[] matches = _entries.Values
            .Where(entry => string.Equals(entry.TenantId, tenantId, StringComparison.Ordinal))
            .OrderBy(static entry => entry.RecordedAtUtc)
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<CorrectionPropagationDeadLetterEntry>>(matches);
    }
}
