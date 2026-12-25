using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>Thread-safe in-process registry of scheduled in-flight correction-propagation workflows.</summary>
internal sealed class InMemoryCorrectionPropagationActiveTracker : ICorrectionPropagationActiveTracker
{
    private readonly ConcurrentDictionary<string, CorrectionPropagationRequest> _active = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public void Track(CorrectionPropagationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ImpactManifest is null || string.IsNullOrWhiteSpace(request.WorkflowInstanceId))
        {
            return;
        }

        _active[request.WorkflowInstanceId] = request;
    }

    /// <inheritdoc/>
    public void Untrack(string workflowInstanceId)
    {
        if (string.IsNullOrWhiteSpace(workflowInstanceId))
        {
            return;
        }

        _ = _active.TryRemove(workflowInstanceId, out _);
    }

    /// <inheritdoc/>
    public IReadOnlyList<CorrectionPropagationRequest> Snapshot()
        => _active.Values.ToArray();
}
