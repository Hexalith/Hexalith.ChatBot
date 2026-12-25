namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>Input for recording a tenant-partitioned dead-letter entry on retry exhaustion or permanent failure.</summary>
/// <param name="Request">The immutable correction-propagation workflow request.</param>
/// <param name="RetryProfileVersion">Approved Retry Profile version applied to this workflow.</param>
/// <param name="AttemptCount">Total attempts recorded before dead-lettering (at least 1).</param>
/// <param name="TerminalReasonCode">Bounded safe reason code explaining exhaustion or non-retryable fault.</param>
/// <param name="RemainingStoreKeys">Frozen manifest store keys that remained unconfirmed.</param>
/// <param name="WorkflowStatus">Resulting workflow status (<c>failed</c> or <c>delayed</c>).</param>
/// <param name="RetryCount">Automatic retries performed excluding the initial attempt.</param>
internal sealed record CorrectionPropagationDeadLetterInput(
    CorrectionPropagationRequest Request,
    string RetryProfileVersion,
    int AttemptCount,
    string TerminalReasonCode,
    IReadOnlyList<string> RemainingStoreKeys,
    string WorkflowStatus = CorrectionPropagationWorkflowStatuses.Failed,
    int RetryCount = 0);
