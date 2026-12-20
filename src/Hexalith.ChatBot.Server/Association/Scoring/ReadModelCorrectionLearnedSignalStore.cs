using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// Platform read-model-backed tenant-partitioned store for M1 correction-derived learned signals.
/// </summary>
internal sealed class ReadModelCorrectionLearnedSignalStore(IReadModelStore store) : ICorrectionLearnedSignalStore
{
    /// <inheritdoc />
    public async ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.TenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SignalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SourceMailboxId);

        string recordKey = RecordKeyFor(record.TenantId, record.DatasetVersion, record.SignalId);
        ReadModelWriteContext context = new(
            Category: nameof(CorrectionLearnedSignalRecord),
            ProjectionType: nameof(AssociationProjectionHandler),
            CorrelationId: record.SourceCorrectionId);

        _ = await ReadModelWritePolicy
            .UpdateAsync<CorrectionLearnedSignalRecord>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                recordKey,
                _ => record,
                context,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        _ = await ReadModelWritePolicy
            .UpdateAsync<string[]>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                MailboxIndexKeyFor(record.TenantId, record.SourceMailboxId),
                current => current is null
                    ? [recordKey]
                    : current.Contains(recordKey, StringComparer.Ordinal)
                        ? current
                        : [.. current, recordKey],
                context,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CorrectionLearnedSignalRecord>> FindMatchingAsync(
        string tenantId,
        string sourceMailboxId,
        string? sourceThreadId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceMailboxId);

        string[]? recordKeys = (await store
            .GetAsync<string[]>(
                ChatBotReadModelStoreNames.StateStoreName,
                MailboxIndexKeyFor(tenantId, sourceMailboxId),
                cancellationToken)
            .ConfigureAwait(false)).Value;
        if (recordKeys is not { Length: > 0 })
        {
            return [];
        }

        string tenantPrefix = $"{tenantId}:learned-signal:";
        List<CorrectionLearnedSignalRecord> matches = [];
        foreach (string recordKey in recordKeys)
        {
            if (string.IsNullOrWhiteSpace(recordKey) || !recordKey.StartsWith(tenantPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            CorrectionLearnedSignalRecord? record = (await store
                .GetAsync<CorrectionLearnedSignalRecord>(
                    ChatBotReadModelStoreNames.StateStoreName,
                    recordKey,
                    cancellationToken)
                .ConfigureAwait(false)).Value;
            if (record is not null &&
                string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(record.SourceMailboxId, sourceMailboxId, StringComparison.Ordinal) &&
                (string.IsNullOrWhiteSpace(record.SourceThreadId) ||
                 string.Equals(record.SourceThreadId, sourceThreadId, StringComparison.Ordinal)))
            {
                matches.Add(record);
            }
        }

        return matches
            .OrderByDescending(static record => record.RecordedAtUtc)
            .ThenBy(static record => record.SignalId, StringComparer.Ordinal)
            .ToArray();
    }

    private static string RecordKeyFor(string tenantId, string datasetVersion, string signalId)
        => $"{tenantId}:learned-signal:{datasetVersion}:{signalId}";

    private static string MailboxIndexKeyFor(string tenantId, string sourceMailboxId)
        => $"{tenantId}:learned-signal-mailbox-index:{sourceMailboxId}";
}
