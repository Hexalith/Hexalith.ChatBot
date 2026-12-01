using Hexalith.ChatBot.Server.Gateway.Status;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Status;

/// <summary>Holds authorized poll reads until all expected readers reach the underlying store.</summary>
/// <param name="inner">The underlying status store to delegate reads to once all readers have arrived.</param>
/// <param name="expectedReads">The number of concurrent reads required to release the rendezvous.</param>
internal sealed class ConcurrentPollingOperationStatusStore(IOperationStatusStore inner, int expectedReads) : IOperationStatusStore
{
    private readonly TaskCompletionSource _readersReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reads;

    /// <summary>Gets the number of reads that entered the rendezvous.</summary>
    public int ReadCount => Volatile.Read(ref _reads);

    /// <inheritdoc/>
    public async ValueTask<OperationStatusRecord?> TryGetAsync(string tenantId, string operationId, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _reads) == expectedReads)
        {
            _readersReady.TrySetResult();
        }

        await _readersReady.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        return await inner.TryGetAsync(tenantId, operationId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask UpsertAsync(OperationStatusRecord record, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Polling must not write operation status.");

    /// <inheritdoc/>
    public ValueTask UpdateAsync(string tenantId, string operationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Polling must not write operation status.");
}
