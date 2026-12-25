using Dapr.Workflow;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class CorrectionPropagationWorkflow
    : Workflow<CorrectionPropagationRequest, CorrectionPropagationWorkflowResult>
{
    public override Task<CorrectionPropagationWorkflowResult> RunAsync(
        WorkflowContext context,
        CorrectionPropagationRequest input)
    {
        if (input.ImpactManifest is not null && context.InstanceId != input.WorkflowInstanceId)
        {
            throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }
        return CorrectionPropagationWorkflowRunner.RunAsync(input, new DaprWorkflowSteps(context));
    }

    private sealed class DaprWorkflowSteps(WorkflowContext context) : ICorrectionPropagationWorkflowSteps
    {
        private readonly WorkflowTaskOptions _retryOptions = new(new WorkflowRetryPolicy(
            maxNumberOfAttempts: 5,
            firstRetryInterval: TimeSpan.FromSeconds(2),
            backoffCoefficient: 2.0,
            maxRetryInterval: TimeSpan.FromMinutes(1)));

        public DateTimeOffset CurrentUtc => context.CurrentUtcDateTime;

        public void SetStatus(CorrectionPropagationWorkflowProgress progress)
            => context.SetCustomStatus(progress);

        public Task<IReadOnlyList<string>> CallScopeAsync(CorrectionPropagationRequest request)
            => context.CallActivityAsync<IReadOnlyList<string>>(
                nameof(CorrectionPropagationScopeActivity),
                request,
                _retryOptions);

        public Task<string> CallResolveCorrectedCaseAsync(CorrectionPropagationRequest request)
            => context.CallActivityAsync<string>(
                nameof(CorrectionPropagationResolveCaseActivity),
                request);

        public Task CallRetryStatusAsync(CorrectionPropagationRetryStatusInput input)
            => context.CallActivityAsync<bool>(nameof(CorrectionPropagationRetryStatusActivity), input, _retryOptions);

        public Task CallStartAsync(CorrectionPropagationStartInput input)
            => context.CallActivityAsync<bool>(
                nameof(CorrectionPropagationStartActivity),
                input,
                _retryOptions);

        public Task<CorrectionPropagationActivityResult> CallStoreAsync(CorrectionPropagationStoreActivityInput input)
            => context.CallActivityAsync<CorrectionPropagationActivityResult>(
                nameof(CorrectionPropagationRunStoreActivity),
                input,
                _retryOptions);

        public Task CreateTimerAsync(TimeSpan delay)
            => context.CreateTimer(delay);

        public Task<DateTimeOffset> ReadUtcAsync()
            => context.CallActivityAsync<DateTimeOffset>(nameof(CorrectionPropagationClockActivity), context.InstanceId, _retryOptions);

        public Task CreateTimerAtAsync(DateTimeOffset dueAt)
            => context.CreateTimer(dueAt.UtcDateTime, CancellationToken.None);

        public Task CallCompleteAsync(CorrectionPropagationRequest request)
            => context.CallActivityAsync<bool>(
                nameof(CorrectionPropagationCompleteActivity),
                request,
                _retryOptions);

        public Task<string> CallDelayAsync(CorrectionPropagationDelayInput input)
            => context.CallActivityAsync<string>(
                nameof(CorrectionPropagationDelayActivity),
                input,
                _retryOptions);
    }
}
