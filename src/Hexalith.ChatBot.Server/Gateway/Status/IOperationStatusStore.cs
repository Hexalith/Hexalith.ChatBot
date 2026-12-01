namespace Hexalith.ChatBot.Server.Gateway.Status;

internal interface IOperationStatusStore
{
    ValueTask UpsertAsync(OperationStatusRecord record, CancellationToken cancellationToken);

    /// <summary>Applies a pure transform to the latest snapshot on every atomic retry. Null skips the write.</summary>
    ValueTask UpdateAsync(string tenantId, string operationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken);

    /// <summary>
    /// Applies the same atomic transform and attaches the caller's correlation identity to the store's diagnostic
    /// write context when the store has one. The identity is diagnostic only and never changes the stored record.
    /// </summary>
    ValueTask UpdateAsync(string tenantId, string operationId, string? correlationId,
        Func<OperationStatusRecord?, OperationStatusRecord?> update, CancellationToken cancellationToken)
        => UpdateAsync(tenantId, operationId, update, cancellationToken);

    ValueTask<OperationStatusRecord?> TryGetAsync(string tenantId, string operationId, CancellationToken cancellationToken);
}
