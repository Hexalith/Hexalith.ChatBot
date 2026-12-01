using Hexalith.ChatBot.Server.Lifecycle.Workflows;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Status;

/// <summary>Models an available, authoritative workflow runtime that records progress read invocations.</summary>
internal sealed class AuthoritativeRecordingWorkflowRuntime : ICorrectionPropagationWorkflowRuntime
{
    private int _readProgressCalls;

    /// <summary>Gets the number of times <see cref="ReadProgressAsync"/> was invoked.</summary>
    public int ReadProgressCalls => Volatile.Read(ref _readProgressCalls);

    /// <inheritdoc/>
    public bool IsAvailable => true;

    /// <inheritdoc/>
    public bool HasAuthoritativeProgress => true;

    /// <inheritdoc/>
    public ValueTask ScheduleAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<CorrectionPropagationWorkflowRuntimeStatus> CheckAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ValueTask<CorrectionPropagationWorkflowProgress?> ReadProgressAsync(string instanceId, CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _readProgressCalls);
        return ValueTask.FromResult<CorrectionPropagationWorkflowProgress?>(null);
    }
}
