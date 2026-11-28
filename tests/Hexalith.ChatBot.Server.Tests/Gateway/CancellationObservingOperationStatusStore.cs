using Hexalith.ChatBot.Server.Gateway.Status;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>
/// Holds the collision lookup open until the token supplied to <see cref="TryGetAsync"/> is cancelled, with an independent
/// deadline, so a test proves the lookup itself observed the caller's cancellation.
/// </summary>
internal sealed class CancellationObservingOperationStatusStore : IOperationStatusStore
{
    private static readonly TimeSpan LookupDeadline = TimeSpan.FromSeconds(5);
    private readonly InMemoryOperationStatusStore _inner = new();
    private readonly TaskCompletionSource _lookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets a task completed when the collision lookup starts.</summary>
    public Task LookupEntered => _lookupEntered.Task;

    /// <summary>Gets a value indicating whether the token supplied to the lookup could be cancelled.</summary>
    public bool LookupTokenCanBeCanceled { get; private set; }

    /// <summary>Gets a value indicating whether the lookup ended because its own supplied token was cancelled.</summary>
    public bool LookupObservedCancellation { get; private set; }

    /// <inheritdoc />
    public ValueTask UpsertAsync(OperationStatusRecord record, CancellationToken cancellationToken)
        => _inner.UpsertAsync(record, cancellationToken);

    /// <inheritdoc />
    public ValueTask UpdateAsync(string tenantId, string operationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
        => _inner.UpdateAsync(tenantId, operationId, update, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<OperationStatusRecord?> TryGetAsync(string tenantId, string operationId, CancellationToken cancellationToken)
    {
        LookupTokenCanBeCanceled = cancellationToken.CanBeCanceled;
        _lookupEntered.TrySetResult();
        try
        {
            // A noncancelable lookup token never completes this wait and fails on the independent deadline instead.
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).WaitAsync(LookupDeadline).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == cancellationToken)
        {
            LookupObservedCancellation = true;
            throw;
        }

        return await _inner.TryGetAsync(tenantId, operationId, cancellationToken).ConfigureAwait(false);
    }
}
