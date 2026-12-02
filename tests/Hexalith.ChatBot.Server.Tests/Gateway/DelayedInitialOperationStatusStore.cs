using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Pauses the first status update so tests can interleave another update before releasing it.</summary>
/// <param name="failInitialWrite">Whether the first update fails after being released.</param>
/// <param name="releaseTimeout">Budget for all dependent steps plus time to release the gate.</param>
/// <param name="sdk">Whether updates use the SDK read-model adapter.</param>
internal sealed class DelayedInitialOperationStatusStore(bool failInitialWrite, TimeSpan releaseTimeout, bool sdk = false) : IOperationStatusStore
{
    private readonly IOperationStatusStore _inner = sdk
        ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore())
        : new InMemoryOperationStatusStore();
    private readonly TaskCompletionSource _firstWriteEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _releaseFirstWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _writes;

    /// <summary>Gets the signal that the first update has reached its gate.</summary>
    public Task FirstWriteEntered => _firstWriteEntered.Task;

    /// <summary>Releases the first update.</summary>
    public void ReleaseFirstWrite() => _releaseFirstWrite.TrySetResult();

    /// <inheritdoc />
    public ValueTask UpsertAsync(OperationStatusRecord record, CancellationToken cancellationToken)
        => _inner.UpsertAsync(record, cancellationToken);

    /// <inheritdoc />
    public ValueTask UpdateAsync(string tenantId, string operationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
        => UpdateAsync(tenantId, operationId, null, update, cancellationToken);

    /// <inheritdoc />
    public async ValueTask UpdateAsync(string tenantId, string operationId, string? correlationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Increment(ref _writes) == 1)
        {
            _firstWriteEntered.TrySetResult();
            await _releaseFirstWrite.Task.WaitAsync(releaseTimeout, cancellationToken).ConfigureAwait(false);
            if (failInitialWrite)
            {
                throw new InvalidOperationException("Injected initial status write failure.");
            }
        }
        await _inner.UpdateAsync(tenantId, operationId, correlationId, update, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<OperationStatusRecord?> TryGetAsync(string tenantId, string operationId, CancellationToken cancellationToken)
        => _inner.TryGetAsync(tenantId, operationId, cancellationToken);
}
