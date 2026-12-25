namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal static class CorrectionPropagationWorkflowRunner
{
    private static readonly TimeSpan RemoteStatusPollDelay = TimeSpan.FromSeconds(30);
    private const int MaxCaseResolutionAttempts = 5;

    public static async Task<CorrectionPropagationWorkflowResult> RunAsync(
        CorrectionPropagationRequest input,
        ICorrectionPropagationWorkflowSteps steps)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(steps);

        steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Started, 0, CorrectionPropagationWorkflowFailureCodes.None));

        if (input.ImpactManifest is not null)
        {
            return await RunManifestAsync(input, steps).ConfigureAwait(true);
        }

        // Preserve the activity sequence recorded in historical workflow histories.
        string correctedCaseId = string.IsNullOrWhiteSpace(input.CorrectedCaseId)
            ? await ResolveCorrectedCaseAsync(input, steps).ConfigureAwait(true)
            : input.CorrectedCaseId;
        ArgumentException.ThrowIfNullOrWhiteSpace(correctedCaseId);
        CorrectionPropagationRequest resolvedInput = input with { CorrectedCaseId = correctedCaseId };

        IReadOnlyList<string> scope = await steps.CallScopeAsync(resolvedInput).ConfigureAwait(true);

        await steps.CallStartAsync(new CorrectionPropagationStartInput(resolvedInput, scope)).ConfigureAwait(true);

        List<CorrectionPropagationActivityResult> results = [];
        foreach (string storeKey in scope)
        {
            CorrectionPropagationActivityResult result;
            string? remoteOperationId = null;
            do
            {
                steps.SetStatus(Progress(resolvedInput, CorrectionPropagationWorkflowStatuses.Started, results.Count, CorrectionPropagationWorkflowFailureCodes.None));
                result = await steps
                    .CallStoreAsync(new CorrectionPropagationStoreActivityInput(
                        resolvedInput,
                        storeKey,
                        steps.CurrentUtc,
                        remoteOperationId))
                    .ConfigureAwait(true);
                remoteOperationId = result.RemoteOperationId;
                if (result.IsPending)
                {
                    // A healthy pending poll carries no failure: report it as propagation pending, not as a
                    // store outage. Only an explicit store failure code reaches the status sink as a failure.
                    await WaitForRetryAsync(resolvedInput, steps, 0,
                        result.FailureReasonCode ?? CorrectionPropagationWorkflowFailureCodes.None,
                        results.Count).ConfigureAwait(true);
                }
            }
            while (result.IsPending);
            results.Add(result);
        }

        if (results.All(static result => result.IsSuccessful))
        {
            await steps.CallCompleteAsync(resolvedInput).ConfigureAwait(true);
            steps.SetStatus(Progress(resolvedInput, CorrectionPropagationWorkflowStatuses.Completed, results.Count, CorrectionPropagationWorkflowFailureCodes.None));
            return new CorrectionPropagationWorkflowResult(
                CorrectionPropagationWorkflowStatuses.Completed,
                results.Count,
                null,
                scope);
        }

        string delayReason = results
            .FirstOrDefault(static result => !result.IsSuccessful)?.FailureReasonCode
            ?? DaprCorrectionPropagationCoordinator.DefaultDelayReasonCode;
        steps.SetStatus(Progress(resolvedInput, CorrectionPropagationWorkflowStatuses.Delayed, results.Count, delayReason));
        string delayOutcome = await steps
            .CallDelayAsync(new CorrectionPropagationDelayInput(resolvedInput, delayReason))
            .ConfigureAwait(true);
        if (delayOutcome != CorrectionPropagationWorkflowStatuses.Delayed)
        {
            throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.AuditUnavailable);
        }

        return new CorrectionPropagationWorkflowResult(
            CorrectionPropagationWorkflowStatuses.Delayed,
            results.Count,
            delayReason,
            scope);
    }

    private static async Task<CorrectionPropagationWorkflowResult> RunManifestAsync(
        CorrectionPropagationRequest input, ICorrectionPropagationWorkflowSteps steps)
    {
        CorrectionPropagationRetryProfile profile = input.ResolveRetryProfile();
        int maxAttempts = profile.MaxTotalAttempts;
        var scope = input.RequireManifest().StoreKeys;
        HashSet<string> confirmed = new(StringComparer.Ordinal);
        HashSet<string> permanentlyFailed = new(StringComparer.Ordinal);
        Dictionary<string, string> pending = new(StringComparer.Ordinal);
        bool started = false;
        bool delayed = false;
        bool sloYielded = false;
        int round = 0;
        int totalAttempts = 0;
        int retries = 0;
        string reason = CorrectionPropagationWorkflowFailureCodes.None;
        string? permanentReason = null;
        DateTimeOffset deadline = input.EstimatedCompletionAtUtc;
        string[] Remaining() => scope.Where(key => !confirmed.Contains(key)).ToArray();

        while (true)
        {
            // The shared UTC clock is recorded in history. Only deterministic workflow time
            // advances it between activities in this pass.
            DateTimeOffset now = await steps.ReadUtcAsync().ConfigureAwait(true);
            DateTimeOffset basis = steps.CurrentUtc;
            DateTimeOffset ObservedUtc() => now + (steps.CurrentUtc - basis);
            if (!delayed && CorrectionPropagationSlo.IsBreached(deadline, now))
            {
                // Keep the first observed breach and incident identity across retries, including
                // an activity whose precommit audit is unavailable without throwing.
                CorrectionPropagationDelayInput breach = new(input, CorrectionPropagationWorkflowFailureCodes.SloExceeded, now);
                string delayOutcome;
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        delayOutcome = await steps.CallDelayAsync(breach).ConfigureAwait(true);
                        if (delayOutcome is CorrectionPropagationWorkflowStatuses.Delayed or CorrectionPropagationWorkflowStatuses.Completed)
                        {
                            break;
                        }
                        reason = CorrectionPropagationWorkflowFailureCodes.AuditUnavailable;
                    }
                    catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException or StackOverflowException))
                    {
                        reason = CorrectionPropagationWorkflowFailureCodes.Unconfirmed;
                    }
                    if (attempt >= maxAttempts)
                    {
                        string[] remainingAtExhaustion = Remaining();
                        int recordedAttempts = Math.Max(attempt, totalAttempts);
                        steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Failed, confirmed.Count, reason, remainingAtExhaustion, profile.Version)
                            with { RetryCount = retries });
                        await PublishRetryStatusSafelyAsync(steps, new(input, retries, reason, CorrectionPropagationWorkflowStatuses.Failed))
                            .ConfigureAwait(true);
                        await PublishDeadLetterSafelyAsync(steps, new(input, profile.Version, recordedAttempts, reason, remainingAtExhaustion, CorrectionPropagationWorkflowStatuses.Failed, retries))
                            .ConfigureAwait(true);
                        return new(CorrectionPropagationWorkflowStatuses.Failed, retries, reason, scope);
                    }
                    DateTimeOffset delayBackoff = ObservedUtc() + profile.ComputeBackoff(input.WorkflowInstanceId, ++retries);
                    await WaitForRetryAsync(input, steps, retries, reason, confirmed.Count, delayBackoff, Remaining(), profile.Version).ConfigureAwait(true);
                }

                if (delayOutcome == CorrectionPropagationWorkflowStatuses.Completed)
                {
                    await steps.CallCompleteAsync(input).ConfigureAwait(true);
                    steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Completed, scope.Count,
                        CorrectionPropagationWorkflowFailureCodes.None, [], profile.Version));
                    return new(CorrectionPropagationWorkflowStatuses.Completed, retries, null, scope);
                }

                delayed = true;
                sloYielded = false;
                round = 0;
                steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Delayed, confirmed.Count,
                    CorrectionPropagationWorkflowFailureCodes.SloExceeded, Remaining(), profile.Version));

                // A stricter profile with MaxAutomaticRetries == 0 allows zero automatic retries even after delay.
                if (profile.MaxAutomaticRetries == 0 && totalAttempts >= maxAttempts)
                {
                    string[] remainingZeroRetry = Remaining();
                    await PublishDeadLetterSafelyAsync(steps, new(input, profile.Version, Math.Max(1, totalAttempts),
                        CorrectionPropagationWorkflowFailureCodes.SloExceeded, remainingZeroRetry, CorrectionPropagationWorkflowStatuses.Delayed, retries))
                        .ConfigureAwait(true);
                    return new(CorrectionPropagationWorkflowStatuses.Delayed, retries, CorrectionPropagationWorkflowFailureCodes.SloExceeded, scope);
                }
            }

            string roundReason = CorrectionPropagationWorkflowFailureCodes.None;
            bool sloExceeded = false;
            if (!started)
            {
                try
                {
                    await steps.CallStartAsync(new(input, scope)).ConfigureAwait(true);
                    started = true;
                }
                catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException or StackOverflowException))
                {
                    // An unconfirmed start cannot authorize dispatch. Keep the deadline timer alive.
                    roundReason = CorrectionPropagationWorkflowFailureCodes.Unconfirmed;
                }
            }

            if (started || delayed)
            {
                round++;
                totalAttempts++;
            }

            if (started)
            {
                foreach (string key in scope)
                {
                    if (confirmed.Contains(key) || permanentlyFailed.Contains(key) || (!delayed && round > maxAttempts && !pending.ContainsKey(key))) { continue; }
                    if (!delayed && CorrectionPropagationSlo.IsBreached(deadline, ObservedUtc())) { break; }

                    CorrectionPropagationActivityResult result;
                    try
                    {
                        result = await steps.CallStoreAsync(new(input, key, ObservedUtc(),
                            pending.GetValueOrDefault(key), retries + 1)).ConfigureAwait(true);
                    }
                    catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException or StackOverflowException))
                    {
                        // Exhaustion of the Dapr activity retry policy is local to this obligation.
                        result = new(key, "failed", CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, ObservedUtc());
                    }

                    if (result.StoreKey == key && result.IsSuccessful && result.Confirmed)
                    {
                        confirmed.Add(key);
                        pending.Remove(key);
                    }
                    else if (result.StoreKey == key && result.IsPending && result.RemoteOperationId is { } remote)
                    {
                        pending[key] = remote;
                    }
                    else
                    {
                        string failureCode = result.FailureReasonCode ?? CorrectionPropagationWorkflowFailureCodes.Unconfirmed;
                        roundReason = failureCode;
                        if (failureCode == CorrectionPropagationWorkflowFailureCodes.SloExceeded)
                        {
                            sloExceeded = true;
                            break;
                        }
                        if (profile.IsTerminal(failureCode))
                        {
                            // Always-terminal, unrecognized, and stricter-profile non-retryable reasons never blind-retry.
                            permanentlyFailed.Add(key);
                            pending.Remove(key);
                            permanentReason ??= failureCode;
                        }
                    }
                }
            }

            reason = roundReason;

            if (confirmed.Count == scope.Count)
            {
                await steps.CallCompleteAsync(input).ConfigureAwait(true);
                steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Completed, confirmed.Count,
                    CorrectionPropagationWorkflowFailureCodes.None, [], profile.Version));
                return new(CorrectionPropagationWorkflowStatuses.Completed, retries, null, scope);
            }

            if (permanentlyFailed.Count > 0 && confirmed.Count + permanentlyFailed.Count == scope.Count)
            {
                string terminalCode = permanentReason ?? CorrectionPropagationWorkflowFailureCodes.PermanentFailure;
                string[] remainingPermanent = Remaining();
                steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Failed, confirmed.Count,
                    terminalCode, remainingPermanent, profile.Version) with { RetryCount = retries });
                await PublishRetryStatusSafelyAsync(steps, new(input, retries, terminalCode, CorrectionPropagationWorkflowStatuses.Failed))
                    .ConfigureAwait(true);
                await PublishDeadLetterSafelyAsync(steps, new(input, profile.Version, Math.Max(1, totalAttempts), terminalCode, remainingPermanent, CorrectionPropagationWorkflowStatuses.Failed, retries))
                    .ConfigureAwait(true);
                return new(CorrectionPropagationWorkflowStatuses.Failed, retries, terminalCode, scope);
            }

            if (delayed && round >= maxAttempts)
            {
                // A late owner receipt can still complete the same aggregate after automatic retries stop.
                string[] remainingAtDelayExhaustion = Remaining();
                steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Delayed, confirmed.Count,
                    CorrectionPropagationWorkflowFailureCodes.SloExceeded, remainingAtDelayExhaustion, profile.Version) with { RetryCount = retries });
                await PublishDeadLetterSafelyAsync(steps, new(input, profile.Version, Math.Max(1, totalAttempts),
                    CorrectionPropagationWorkflowFailureCodes.SloExceeded, remainingAtDelayExhaustion, CorrectionPropagationWorkflowStatuses.Delayed, retries))
                    .ConfigureAwait(true);
                return new(CorrectionPropagationWorkflowStatuses.Delayed, retries, CorrectionPropagationWorkflowFailureCodes.SloExceeded, scope);
            }

            if (!delayed && (CorrectionPropagationSlo.IsBreached(deadline, ObservedUtc()) || (sloExceeded && !sloYielded)))
            {
                sloYielded = sloExceeded;
                retries++;
                continue;
            }
            sloYielded = false;

            retries++;
            // Pending remote work polls independently; retryable failures use Retry Profile v1 deterministic
            // exponential full-jitter backoff. Once automatic retries exhaust their budget, wake just after
            // the inclusive deadline for a durable P2 and bounded late retries.
            TimeSpan retryDelay = pending.Count > 0 && reason == CorrectionPropagationWorkflowFailureCodes.None
                ? RemoteStatusPollDelay
                : profile.ComputeBackoff(input.WorkflowInstanceId, retries);
            DateTimeOffset due = ObservedUtc() + retryDelay;
            if (!delayed && (due > deadline || (started && round >= maxAttempts && pending.Count == 0)))
            {
                due = deadline.AddMilliseconds(1);
            }
            if (delayed)
            {
                await steps.CreateTimerAtAsync(due).ConfigureAwait(true);
            }
            else
            {
                await WaitForRetryAsync(input, steps, retries, reason, confirmed.Count, due, Remaining(), profile.Version).ConfigureAwait(true);
            }
        }
    }

    private static async Task<string> ResolveCorrectedCaseAsync(
        CorrectionPropagationRequest input,
        ICorrectionPropagationWorkflowSteps steps)
    {
        int retryCount = 0;
        while (true)
        {
            try
            {
                string correctedCaseId = await steps.CallResolveCorrectedCaseAsync(input).ConfigureAwait(true);
                ArgumentException.ThrowIfNullOrWhiteSpace(correctedCaseId);
                return correctedCaseId;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                retryCount++;
                if (retryCount >= MaxCaseResolutionAttempts)
                {
                    steps.SetStatus(Progress(
                        input,
                        CorrectionPropagationWorkflowStatuses.Failed,
                        0,
                        CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable) with { RetryCount = retryCount });
                    await PublishRetryStatusSafelyAsync(steps, new CorrectionPropagationRetryStatusInput(
                        input, retryCount, CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable,
                        CorrectionPropagationWorkflowStatuses.Failed)).ConfigureAwait(true);
                    throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, exception);
                }

                steps.SetStatus(Progress(
                    input,
                    CorrectionPropagationWorkflowStatuses.Retrying,
                    0,
                    CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable) with { RetryCount = retryCount });
                await WaitForRetryAsync(input, steps, retryCount,
                    CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, 0).ConfigureAwait(true);
            }
        }
    }

    private static async Task WaitForRetryAsync(
        CorrectionPropagationRequest input,
        ICorrectionPropagationWorkflowSteps steps,
        int retryCount,
        string failureCode,
        int storesCompleted,
        DateTimeOffset? scheduledAt = null,
        IReadOnlyList<string>? remainingStores = null,
        string? retryProfileVersion = null)
    {
        // ISystemClock is the observable UTC authority. Reading it in an activity records
        // the result in workflow history; replay never reads wall time directly.
        DateTimeOffset dueAt = scheduledAt ?? (await steps.ReadUtcAsync().ConfigureAwait(true)).Add(RemoteStatusPollDelay);
        Task timer = steps.CreateTimerAtAsync(dueAt);
        steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Retrying, storesCompleted, failureCode, remainingStores, retryProfileVersion)
            with { RetryCount = retryCount, RetryDueAt = dueAt });
        await PublishRetryStatusSafelyAsync(steps, new CorrectionPropagationRetryStatusInput(
            input, retryCount, failureCode, RetryDueAt: dueAt)).ConfigureAwait(true);
        await timer.ConfigureAwait(true);
        // Custom workflow status is authoritative if publishing the projection is unavailable.
        steps.SetStatus(Progress(input, CorrectionPropagationWorkflowStatuses.Started, storesCompleted, failureCode, remainingStores, retryProfileVersion)
            with { RetryCount = retryCount });
        await PublishRetryStatusSafelyAsync(steps, new CorrectionPropagationRetryStatusInput(
            input, retryCount, failureCode, CorrectionPropagationWorkflowStatuses.Started)).ConfigureAwait(true);
    }

    private static async Task PublishRetryStatusSafelyAsync(
        ICorrectionPropagationWorkflowSteps steps,
        CorrectionPropagationRetryStatusInput input)
    {
        try
        {
            await steps.CallRetryStatusAsync(input).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Status is a projection. Publication exhaustion cannot abandon a scheduled timer.
        }
    }

    private static async Task PublishDeadLetterSafelyAsync(
        ICorrectionPropagationWorkflowSteps steps,
        CorrectionPropagationDeadLetterInput input)
    {
        try
        {
            _ = await steps.CallDeadLetterAsync(input).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Dead-lettering is fail-closed via pre-commit audit; an unavailable sink cannot turn exhaustion into success.
        }
    }

    private static CorrectionPropagationWorkflowProgress Progress(
        CorrectionPropagationRequest request,
        string status,
        int storesCompleted,
        string failureCode,
        IReadOnlyList<string>? remainingStores = null,
        string? retryProfileVersion = null)
        => new(
            status,
            request.WorkflowInstanceId,
            request.TenantId,
            request.CorrectionId,
            request.SourceVersion,
            storesCompleted,
            failureCode,
            request.CorrelationId,
            RemainingStores: remainingStores,
            RetryProfileVersion: retryProfileVersion);
}
