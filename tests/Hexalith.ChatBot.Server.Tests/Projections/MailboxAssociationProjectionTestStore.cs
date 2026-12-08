using System.Globalization;

using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Tests.Projections;

internal sealed class MailboxAssociationProjectionTestStore(MailboxAssociationProjectionBinding binding) : IReadModelStore
{
    private readonly Lock _gate = new();
    private ReadModelEntry<MailboxAssociationContextView> _entry = new(null, null);
    private int _writes;

    public ReadModelEntry<MailboxAssociationContextView> Entry
    {
        get { lock (_gate) { return _entry; } }
        set { lock (_gate) { _entry = value; } }
    }

    public int Reads { get; private set; }
    public int Writes { get { lock (_gate) { return _writes; } } }
    public bool IsRebuilding { get; set; }
    public bool IsUnavailable { get; set; }
    public bool LoseWriteAcknowledgment { get; set; }

    public async Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
        where TValue : class
    {
        await Task.Yield();
        if (storeName != binding.StoreName || key != binding.Key(MailboxAssociationProjectionTests.Intake))
        {
            throw new InvalidDataException("unexpected test store scope");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (IsUnavailable) { throw new IOException("mail-secret@example.invalid"); }
        lock (_gate)
        {
            Reads++;
            return new((TValue?)(object?)_entry.Value, _entry.ETag);
        }
    }

    public Task<ReadModelEntry<TValue>> GetCompactedAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
        where TValue : class => IsRebuilding ? throw new InvalidOperationException("rebuild in progress") : GetAsync<TValue>(storeName, key, cancellationToken);

    public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
        where TValue : class => throw new NotSupportedException("unconditional projection write");

    public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
        where TValue : class
    {
        if (storeName != binding.StoreName || key != binding.Key(MailboxAssociationProjectionTests.Intake) || value is not MailboxAssociationContextView row)
        {
            throw new InvalidDataException("unexpected test write scope");
        }

        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (etag != (_entry.ETag ?? string.Empty)) { return Task.FromResult(false); }
            _entry = new(row, (++_writes).ToString(CultureInfo.InvariantCulture));
            return LoseWriteAcknowledgment ? Task.FromException<bool>(new IOException("write acknowledgement unavailable")) : Task.FromResult(true);
        }
    }
}
