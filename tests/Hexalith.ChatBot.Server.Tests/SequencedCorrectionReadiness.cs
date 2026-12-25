using Hexalith.ChatBot.Server.Lifecycle.Workflows;

namespace Hexalith.ChatBot.Server.Tests;

/// <summary>Changes project readiness after a controlled number of successful checks.</summary>
/// <param name="allowedChecks">Number of calls before the correction becomes active.</param>
/// <param name="onPause">Optional competing work before the caller learns the context is stale.</param>
internal sealed class SequencedCorrectionReadiness(int allowedChecks, Func<Task>? onPause = null) : ICorrectedContextReadinessPolicy
{
    private int _calls;

    /// <summary>Gets the number of project checks.</summary>
    internal int Calls => Volatile.Read(ref _calls);

    /// <inheritdoc />
    public ValueTask<CorrectedContextReadiness> EvaluateAsync(string tenantId, string associationId,
        long sourceVersion, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <inheritdoc />
    public async ValueTask<CorrectedContextReadiness> EvaluateProjectAsync(string tenantId, string projectId,
        CancellationToken cancellationToken)
    {
        bool ready = Interlocked.Increment(ref _calls) <= allowedChecks;
        if (!ready && onPause is not null) { await onPause().ConfigureAwait(true); }
        return new CorrectedContextReadiness(ready, ready ? "complete" : "correcting",
            ready ? "none" : "association_ai_context_blocked", []);
    }
}
