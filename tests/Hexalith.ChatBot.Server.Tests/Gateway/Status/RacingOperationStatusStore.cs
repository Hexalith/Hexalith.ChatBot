using Hexalith.ChatBot.Server.Gateway.Status;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Status;

/// <summary>Coordinates two transforms after they read the same snapshot, including real SDK conditional saves.</summary>
internal sealed class RacingOperationStatusStore : IOperationStatusStore, IDisposable
{
    private readonly Barrier _ready = new(2);
    private readonly ManualResetEventSlim _secondWritten = new();
    private readonly TaskCompletionSource _firstSnapshotRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AtomicOperationStatusReadModelStore? _backing;
    private readonly IOperationStatusStore _inner;
    private int _callbacks;
    private volatile bool _armed;
    private int _calls;

    /// <summary>Initializes a new racing wrapper over either the SDK read-model store or the in-memory store.</summary>
    /// <param name="sdk">When <see langword="true"/>, wraps <see cref="ReadModelOperationStatusStore"/>; otherwise wraps <see cref="InMemoryOperationStatusStore"/>.</param>
    public RacingOperationStatusStore(bool sdk)
    {
        _backing = sdk ? new AtomicOperationStatusReadModelStore() : null;
        _inner = _backing is null ? new InMemoryOperationStatusStore() : new ReadModelOperationStatusStore(_backing);
    }

    /// <summary>Gets a value indicating whether the second writer completes before the first callback resumes.</summary>
    public bool SecondWriterWins { get; init; }

    /// <summary>Gets or sets an optional hook invoked immediately before a contending callback retries.</summary>
    public Action? BeforeRetry { get; set; }

    /// <summary>Gets a task that completes when the first armed update reads its initial snapshot.</summary>
    public Task FirstSnapshotRead => _firstSnapshotRead.Task;

    /// <summary>Gets the total number of transform callback executions observed across armed updates.</summary>
    public int CallbackCount => Volatile.Read(ref _callbacks);

    /// <summary>Gets the number of conditional ETag conflicts observed when backed by the SDK store.</summary>
    public int ConditionalConflicts => _backing?.ConditionalConflicts ?? 0;

    /// <summary>Arms the barrier for the next pair of <see cref="UpdateAsync(string, string, string?, Func{OperationStatusRecord?, OperationStatusRecord?}, CancellationToken)"/> calls.</summary>
    public void Arm() => _armed = true;

    /// <inheritdoc/>
    public void Dispose()
    {
        _ready.Dispose();
        _secondWritten.Dispose();
    }

    /// <inheritdoc/>
    public ValueTask UpsertAsync(OperationStatusRecord record, CancellationToken cancellationToken)
        => _inner.UpsertAsync(record, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<OperationStatusRecord?> TryGetAsync(string tenantId, string operationId, CancellationToken cancellationToken)
        => _inner.TryGetAsync(tenantId, operationId, cancellationToken);

    /// <inheritdoc/>
    public ValueTask UpdateAsync(string tenantId, string operationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
        => UpdateAsync(tenantId, operationId, null, update, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask UpdateAsync(string tenantId, string operationId, string? correlationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
    {
        int call = _armed ? Interlocked.Increment(ref _calls) : 0;
        if (call is not (1 or 2))
        {
            await _inner.UpdateAsync(tenantId, operationId, correlationId, update, cancellationToken).ConfigureAwait(false);
            return;
        }

        bool entered = false;
        try
        {
            await _inner.UpdateAsync(tenantId, operationId, correlationId, current =>
            {
                Interlocked.Increment(ref _callbacks);
                if (entered)
                {
                    BeforeRetry?.Invoke();
                }
                else
                {
                    entered = true;
                    if (call == 1)
                    {
                        _firstSnapshotRead.TrySetResult();
                    }
                    if (!_ready.SignalAndWait(TimeSpan.FromSeconds(10), cancellationToken))
                    {
                        throw new TimeoutException("Both operation-status transforms must read before either can save.");
                    }
                    if (SecondWriterWins && call == 1 && !_secondWritten.Wait(TimeSpan.FromSeconds(10), cancellationToken))
                    {
                        throw new TimeoutException("The competing update must save before the first callback resumes.");
                    }
                }
                return update(current);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!entered)
            {
                _ready.RemoveParticipant();
            }
            if (SecondWriterWins && call == 2)
            {
                _secondWritten.Set();
            }
        }
    }
}
