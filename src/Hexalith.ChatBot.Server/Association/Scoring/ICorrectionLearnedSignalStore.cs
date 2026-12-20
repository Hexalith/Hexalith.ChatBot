namespace Hexalith.ChatBot.Server.Association.Scoring;

/// <summary>
/// Tenant-scoped store for separately versioned M1 correction-derived learned signals.
/// </summary>
internal interface ICorrectionLearnedSignalStore
{
    /// <summary>Records an immutable M1 correction-derived learned signal in the owning tenant partition.</summary>
    /// <param name="record">The metadata-only learned signal record to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default);

    /// <summary>Finds tenant-scoped M1 learned signals matching the mailbox and optional thread metadata.</summary>
    /// <param name="tenantId">The trusted tenant identifier.</param>
    /// <param name="sourceMailboxId">The verified mailbox identifier.</param>
    /// <param name="sourceThreadId">The optional verified thread identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask<IReadOnlyList<CorrectionLearnedSignalRecord>> FindMatchingAsync(
        string tenantId,
        string sourceMailboxId,
        string? sourceThreadId,
        CancellationToken cancellationToken = default);
}
