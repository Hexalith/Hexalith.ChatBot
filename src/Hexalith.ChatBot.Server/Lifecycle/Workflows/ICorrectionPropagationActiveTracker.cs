namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Tracks scheduled in-flight manifest-backed correction-propagation requests so the operations-owned
/// <see cref="CorrectionPropagationSloMonitor"/> can detect overdue workflows whose worker stalled.
/// </summary>
internal interface ICorrectionPropagationActiveTracker
{
    /// <summary>Records an in-flight manifest correction request.</summary>
    /// <param name="request">The scheduled workflow request.</param>
    void Track(CorrectionPropagationRequest request);

    /// <summary>Removes a completed or terminal correction request from active monitoring.</summary>
    /// <param name="workflowInstanceId">Deterministic workflow instance identifier.</param>
    void Untrack(string workflowInstanceId);

    /// <summary>Returns a point-in-time snapshot of all tracked in-flight correction requests.</summary>
    /// <returns>Tracked requests.</returns>
    IReadOnlyList<CorrectionPropagationRequest> Snapshot();
}
