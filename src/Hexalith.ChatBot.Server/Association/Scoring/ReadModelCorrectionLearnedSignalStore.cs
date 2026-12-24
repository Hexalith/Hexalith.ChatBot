using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// Platform read-model-backed tenant-partitioned store for immutable M1 correction-derived learned signals.
/// Stores bounded mailbox entries inline so scoring performs a single O(1) read within ScoringBudget.
/// </summary>
internal sealed class ReadModelCorrectionLearnedSignalStore(IReadModelStore store) : ICorrectionLearnedSignalStore
{
    /// <summary>Upper bound on cached learned-signal entries stored per tenant mailbox index.</summary>
    internal const int MaxMailboxIndexEntries = 64;

    /// <inheritdoc />
    public async ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default)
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

        string recordKey = RecordKeyFor(record.TenantId, record.DatasetVersion, record.SignalId);
        ReadModelWriteContext context = new(
            Category: nameof(CorrectionLearnedSignalRecord),
            ProjectionType: nameof(AssociationProjectionHandler),
            CorrelationId: record.SourceCorrectionId);

        CorrectionLearnedSignalRecord stored = await ReadModelWritePolicy
            .UpdateAsync<CorrectionLearnedSignalRecord>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                recordKey,
                current => current ?? record,
                context,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        _ = await ReadModelWritePolicy
            .UpdateAsync<CorrectionLearnedSignalRecord[]>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                MailboxIndexKeyFor(stored.TenantId, stored.SourceMailboxId),
                current => MergeBoundedMailboxIndex(current, stored),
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

        CorrectionLearnedSignalRecord[]? entries = (await store
            .GetAsync<CorrectionLearnedSignalRecord[]>(
                ChatBotReadModelStoreNames.StateStoreName,
                MailboxIndexKeyFor(tenantId, sourceMailboxId),
                cancellationToken)
            .ConfigureAwait(false)).Value;
        if (entries is not { Length: > 0 })
        {
            return [];
        }

        return entries
            .Where(record => record is not null &&
                string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) &&
                string.Equals(record.SourceMailboxId, sourceMailboxId, StringComparison.Ordinal) &&
                (string.IsNullOrWhiteSpace(record.SourceThreadId) ||
                 string.Equals(record.SourceThreadId, sourceThreadId, StringComparison.Ordinal)))
            .OrderByDescending(static record => record.RecordedAtUtc)
            .ThenBy(static record => record.SignalId, StringComparer.Ordinal)
            .ToArray();
    }

    private static CorrectionLearnedSignalRecord[] MergeBoundedMailboxIndex(
        CorrectionLearnedSignalRecord[]? current,
        CorrectionLearnedSignalRecord record)
    {
        if (current is not { Length: > 0 })
        {
            return [record];
        }

        if (current.Any(existing => existing is not null &&
            string.Equals(existing.DatasetVersion, record.DatasetVersion, StringComparison.Ordinal) &&
            string.Equals(existing.SignalId, record.SignalId, StringComparison.Ordinal)))
        {
            return current;
        }

        return current
            .Where(static existing => existing is not null)
            .Append(record)
            .OrderByDescending(static item => item.RecordedAtUtc)
            .ThenBy(static item => item.SignalId, StringComparer.Ordinal)
            .Take(MaxMailboxIndexEntries)
            .ToArray();
    }

    private static string RecordKeyFor(string tenantId, string datasetVersion, string signalId)
        => $"{tenantId}:learned-signal:{datasetVersion}:{signalId}";

    private static string MailboxIndexKeyFor(string tenantId, string sourceMailboxId)
        => $"{tenantId}:learned-signal-mailbox-index:{sourceMailboxId}";
}
