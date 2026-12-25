namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Tenant-partitioned store for exhausted or non-retryable correction-propagation dead-letter entries.
/// </summary>
internal interface ICorrectionPropagationDeadLetterStore
{
    /// <summary>Records or updates a metadata-only dead-letter entry within the entry's tenant partition.</summary>
    /// <param name="entry">The dead-letter entry to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask RecordAsync(CorrectionPropagationDeadLetterEntry entry, CancellationToken cancellationToken);

    /// <summary>Reads a dead-letter entry strictly within the specified tenant partition.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="workflowInstanceId">Deterministic workflow instance identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored dead-letter entry if present for that tenant; otherwise <see langword="null"/>.</returns>
    ValueTask<CorrectionPropagationDeadLetterEntry?> TryGetAsync(
        string tenantId,
        string workflowInstanceId,
        CancellationToken cancellationToken);

    /// <summary>Lists all dead-letter entries belonging strictly to the specified tenant partition.</summary>
    /// <param name="tenantId">Trusted tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant-scoped dead-letter entries.</returns>
    ValueTask<IReadOnlyList<CorrectionPropagationDeadLetterEntry>> ListForTenantAsync(
        string tenantId,
        CancellationToken cancellationToken);
}
