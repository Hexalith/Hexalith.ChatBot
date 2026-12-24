using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// In-memory tenant-partitioned store for immutable M1 correction-derived learned signals.
/// </summary>
internal sealed class InMemoryCorrectionLearnedSignalStore : ICorrectionLearnedSignalStore
{
    private readonly ConcurrentDictionary<string, CorrectionLearnedSignalRecord> _records = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.TenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SignalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.DatasetVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SourceMailboxId);
        if (!CorrectionLearnedSignalRecord.IsSafeLearnedToken(record.TenantId, 160) ||
            !CorrectionLearnedSignalRecord.IsSafeLearnedToken(record.SignalId, 200) ||
            !CorrectionLearnedSignalRecord.IsSafeLearnedToken(record.DatasetVersion, 120) ||
            !CorrectionLearnedSignalRecord.IsSafeLearnedToken(record.SourceMailboxId, 200))
        {
            throw new ArgumentException("Learned-signal key components must be safe metadata tokens.", nameof(record));
        }

        cancellationToken.ThrowIfCancellationRequested();

        string key = $"{record.TenantId}:learned-signal:{record.DatasetVersion}:{record.SignalId}";
        _ = _records.TryAdd(key, record);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<CorrectionLearnedSignalRecord>> FindMatchingAsync(
        string tenantId,
        string sourceMailboxId,
        string? sourceThreadId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceMailboxId);
        cancellationToken.ThrowIfCancellationRequested();

        string prefix = $"{tenantId}:learned-signal:";
        CorrectionLearnedSignalRecord[] matches = _records
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(static pair => pair.Value)
            .Where(record => string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(record.SourceMailboxId, sourceMailboxId, StringComparison.Ordinal) &&
                (string.IsNullOrWhiteSpace(record.SourceThreadId) ||
                 string.Equals(record.SourceThreadId, sourceThreadId, StringComparison.Ordinal)))
            .OrderByDescending(static record => record.RecordedAtUtc)
            .ThenBy(static record => record.SignalId, StringComparer.Ordinal)
            .ToArray();

        return ValueTask.FromResult<IReadOnlyList<CorrectionLearnedSignalRecord>>(matches);
    }
}
