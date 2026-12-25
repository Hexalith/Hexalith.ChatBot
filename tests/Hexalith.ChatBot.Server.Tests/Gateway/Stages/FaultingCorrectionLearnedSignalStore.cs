using Hexalith.ChatBot.Server.Association.Scoring;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Stages;

/// <summary>Simulates a learned store that fails immediately or stalls until the scoring deadline.</summary>
/// <param name="stall">Wait for cancellation before returning control to the scorer.</param>
internal sealed class FaultingCorrectionLearnedSignalStore(bool stall = false) : ICorrectionLearnedSignalStore
{
    /// <summary>Indicates whether scoring contacted the store.</summary>
    internal bool LookupAttempted { get; private set; }

    /// <inheritdoc />
    public ValueTask RecordAsync(CorrectionLearnedSignalRecord record, CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CorrectionLearnedSignalRecord>> FindMatchingAsync(
        string tenantId,
        string sourceMailboxId,
        string? sourceThreadId,
        CancellationToken cancellationToken = default)
    {
        LookupAttempted = true;
        if (stall)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        throw new InvalidOperationException("Simulated M1 store outage.");
    }
}
