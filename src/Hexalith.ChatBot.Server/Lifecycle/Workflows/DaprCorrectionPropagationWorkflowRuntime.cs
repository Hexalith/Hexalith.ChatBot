using Dapr.Workflow;

using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Projections;

using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class DaprCorrectionPropagationWorkflowRuntime(
    DaprWorkflowClient workflowClient,
    ISystemClock clock,
    IChatBotMetrics? metrics = null,
    IOptions<CorrectionPropagationWorkflowOptions>? options = null) : ICorrectionPropagationWorkflowRuntime
{
    private const string ReadinessProbeInstanceId = "chatbot-correction-propagation-readiness-probe";
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private readonly CorrectionPropagationWorkflowOptions _options = options?.Value ?? new CorrectionPropagationWorkflowOptions();
    public bool IsAvailable => true;

    public bool HasAuthoritativeProgress => true;

    public async ValueTask<CorrectionPropagationWorkflowProgress?> ReadProgressAsync(string instanceId, CancellationToken cancellationToken)
    {
        try
        {
            WorkflowState state = await workflowClient.GetWorkflowStateAsync(instanceId,
                getInputsAndOutputs: false, cancellation: cancellationToken).ConfigureAwait(false);
            return state.RuntimeStatus == WorkflowRuntimeStatus.Running
                ? state.ReadCustomStatusAs<CorrectionPropagationWorkflowProgress>()
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    public async ValueTask ScheduleAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        _ = request.RequireManifest();

        try
        {
            _ = await workflowClient
                .ScheduleNewWorkflowAsync(
                    nameof(CorrectionPropagationWorkflow),
                    request.WorkflowInstanceId,
                    request,
                    startTime: null,
                    cancellation: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not OperationCanceledException)
        {
            if (DaprWorkflowDuplicateInstanceDetector.IsDuplicateInstance(ex))
            {
                _metrics.RecordWorkflowLifecycle(
                    request.TenantId,
                    "duplicate-schedule-replay",
                    CorrectionPropagationWorkflowFailureCodes.None);
                return;
            }

            throw;
        }
    }

    public async ValueTask<CorrectionPropagationWorkflowRuntimeStatus> CheckAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string storeName = string.IsNullOrWhiteSpace(_options.StateStoreName)
            ? ChatBotReadModelStoreNames.WorkflowStateStoreName
            : _options.StateStoreName.Trim();
        string retryProfileVersion;
        try
        {
            retryProfileVersion = _options.ValidateAndResolveProfile().Version;
        }
        catch (InvalidOperationException)
        {
            return new CorrectionPropagationWorkflowRuntimeStatus(
                false,
                CorrectionPropagationWorkflowStatuses.RuntimeUnavailable,
                CorrectionPropagationWorkflowFailureCodes.WorkflowUnavailable,
                clock.UtcNow,
                storeName,
                _options.RetryProfileVersion);
        }

        try
        {
            _ = await workflowClient
                .GetWorkflowStateAsync(ReadinessProbeInstanceId, getInputsAndOutputs: false, cancellation: cancellationToken)
                .ConfigureAwait(false);
            return new CorrectionPropagationWorkflowRuntimeStatus(
                true,
                "available",
                CorrectionPropagationWorkflowFailureCodes.None,
                clock.UtcNow,
                storeName,
                retryProfileVersion);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not OperationCanceledException)
        {
            return new CorrectionPropagationWorkflowRuntimeStatus(
                false,
                CorrectionPropagationWorkflowStatuses.RuntimeUnavailable,
                CorrectionPropagationWorkflowFailureCodes.WorkflowUnavailable,
                clock.UtcNow,
                storeName,
                retryProfileVersion);
        }
    }
}
