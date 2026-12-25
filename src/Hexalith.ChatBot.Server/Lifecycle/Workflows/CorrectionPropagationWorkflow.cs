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
        CorrectionPropagationRetryProfile profile = input.ResolveRetryProfile();
        return CorrectionPropagationWorkflowRunner.RunAsync(
            input,
            new DaprWorkflowSteps(context, profile, manifestManagedRetries: input.ImpactManifest is not null));
    }

    private sealed class DaprWorkflowSteps(
        WorkflowContext context,
        CorrectionPropagationRetryProfile profile,
        bool manifestManagedRetries) : ICorrectionPropagationWorkflowSteps
    {
        private readonly WorkflowTaskOptions _retryOptions = new(new WorkflowRetryPolicy(
            maxNumberOfAttempts: Math.Max(1, profile.MaxTotalAttempts),
            firstRetryInterval: profile.InitialBackoff,
            backoffCoefficient: 2.0,
            maxRetryInterval: profile.MaxBackoff));

        // Manifest workflows own jittered retry scheduling inside CorrectionPropagationWorkflowRunner so
        // Dapr's unjittered WorkflowRetryPolicy does not multiply attempts beyond Retry Profile v1 ceilings.
        private WorkflowTaskOptions? RunnerManagedRetryOptions => manifestManagedRetries ? null : _retryOptions;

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
            => RunnerManagedRetryOptions is { } options
                ? context.CallActivityAsync<bool>(nameof(CorrectionPropagationStartActivity), input, options)
                : context.CallActivityAsync<bool>(nameof(CorrectionPropagationStartActivity), input);

        public Task<CorrectionPropagationActivityResult> CallStoreAsync(CorrectionPropagationStoreActivityInput input)
            => RunnerManagedRetryOptions is { } options
                ? context.CallActivityAsync<CorrectionPropagationActivityResult>(nameof(CorrectionPropagationRunStoreActivity), input, options)
                : context.CallActivityAsync<CorrectionPropagationActivityResult>(nameof(CorrectionPropagationRunStoreActivity), input);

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
            => RunnerManagedRetryOptions is { } options
                ? context.CallActivityAsync<string>(nameof(CorrectionPropagationDelayActivity), input, options)
                : context.CallActivityAsync<string>(nameof(CorrectionPropagationDelayActivity), input);

        public Task<bool> CallDeadLetterAsync(CorrectionPropagationDeadLetterInput input)
            => context.CallActivityAsync<bool>(
                nameof(CorrectionPropagationDeadLetterActivity),
                input,
                _retryOptions);
    }
}
