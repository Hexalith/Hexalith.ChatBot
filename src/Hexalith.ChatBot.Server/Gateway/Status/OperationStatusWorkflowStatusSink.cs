using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Gateway.Status;

internal sealed class OperationStatusWorkflowStatusSink(
    IOperationStatusStore statusStore,
    ISystemClock clock) : ICorrectionPropagationWorkflowStatusSink
{
    /// <summary>Completes only the matching outstanding correction receipt, including after workflow exhaustion.</summary>
    internal ValueTask ReconcileCompletionAsync(string tenant, string operation, string correlation, string workflow,
        CancellationToken token)
    {
        var now = clock.UtcNow;
        return statusStore.UpdateAsync(tenant, operation, correlation, current =>
        {
            if (current is null || current.CanonicalRevision is not null ||
                current.OperationClass != Idempotency.CoarseIdempotencyOperationClass.Correction.Code ||
                current.TenantId != tenant || current.OperationId != operation || current.CommandId != operation ||
                current.CorrelationId != correlation || current.WorkflowInstanceId != workflow ||
                current.WorkflowStatus is not (CorrectionPropagationWorkflowStatuses.Started or
                    CorrectionPropagationWorkflowStatuses.Retrying or CorrectionPropagationWorkflowStatuses.Delayed) ||
                current.CompletionStatus is OperationStatusRecord.Failed or OperationStatusRecord.Completed)
            {
                return null;
            }

            const string reason = ChatBotMessageCodes.AssociationCorrectionPropagationComplete;
            return current with
            {
                WorkflowStatus = CorrectionPropagationWorkflowStatuses.Completed,
                WorkflowLastFailureCode = null,
                FailureReasonCode = null,
                NextRetryAt = null,
                ReasonCode = reason,
                SafeNextActions = [ChatBotMessageCatalog.Resolve(reason).NextAction],
                CompletionStatus = OperationStatusRecord.Completed,
                LastUpdatedAt = now < current.LastUpdatedAt ? current.LastUpdatedAt : now,
            };
        }, token);
    }

    public async ValueTask ReportAsync(
        CorrectionPropagationRequest request,
        string workflowStatus,
        int workflowRetryCount,
        string? workflowLastFailureCode,
        CancellationToken cancellationToken,
        DateTimeOffset? retryDueAt = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.TenantId) || string.IsNullOrWhiteSpace(request.OperationId))
        {
            return;
        }

        string? currentFailure = string.IsNullOrWhiteSpace(workflowLastFailureCode)
            || string.Equals(workflowLastFailureCode, CorrectionPropagationWorkflowFailureCodes.None, StringComparison.Ordinal)
            ? null
            : workflowLastFailureCode switch
            {
                CorrectionPropagationWorkflowFailureCodes.Unconfirmed => ChatBotMessageCodes.AssociationCorrectionStoreUnavailable,
                CorrectionPropagationWorkflowFailureCodes.LeaseExpired => ChatBotMessageCodes.AssociationCorrectionStoreUnavailable,
                CorrectionPropagationWorkflowFailureCodes.SloExceeded => ChatBotMessageCodes.AssociationCorrectionPropagationDelayed,
                CorrectionPropagationWorkflowFailureCodes.PermanentFailure => ChatBotMessageCodes.AssociationCorrectionPropagationFailed,
                _ when ChatBotMessageCatalog.IsKnown(workflowLastFailureCode) => workflowLastFailureCode,
                _ => ChatBotMessageCodes.AssociationCorrectionPropagationFailed,
            };
        bool delayed = string.Equals(workflowStatus, CorrectionPropagationWorkflowStatuses.Delayed, StringComparison.Ordinal);
        bool failed = string.Equals(workflowStatus, CorrectionPropagationWorkflowStatuses.Failed, StringComparison.Ordinal);
        bool retrying = string.Equals(workflowStatus, CorrectionPropagationWorkflowStatuses.Retrying, StringComparison.Ordinal);
        bool completed = string.Equals(workflowStatus, CorrectionPropagationWorkflowStatuses.Completed, StringComparison.Ordinal);
        DateTimeOffset now = clock.UtcNow;
        string reason = failed ? ChatBotMessageCodes.AssociationCorrectionPropagationFailed
            : currentFailure is not null && ChatBotMessageCodes.All.Contains(currentFailure)
                ? currentFailure
            : delayed ? ChatBotMessageCodes.AssociationCorrectionPropagationDelayed
            : completed
                ? ChatBotMessageCodes.AssociationCorrectionPropagationComplete
                : ChatBotMessageCodes.AssociationCorrectionPropagationPending;
        await statusStore.UpdateAsync(request.TenantId, request.OperationId, request.CorrelationId, existing =>
        {
            if (request.OperationAcceptedAtUtc is { } acceptedAt && !string.IsNullOrWhiteSpace(request.OperationClass))
            {
                if (existing is not null &&
                    (existing.CommandId != request.OperationId || existing.CorrelationId != request.CorrelationId ||
                        existing.AcceptedAt != acceptedAt || existing.OperationClass != request.OperationClass))
                {
                    return null;
                }

                // The dispatcher attaches the prepared receipt only after SDK submission returns. The gateway
                // will merge its final audit status into this same record when it finishes accepting the command.
                // A skewed clock cannot record an update earlier than the prepared acceptance.
                existing ??= OperationStatusRecord.Accepted(request.TenantId, new CommandSubmissionResponse
                {
                    CommandId = request.OperationId,
                    OperationId = request.OperationId,
                    CorrelationId = request.CorrelationId,
                    AcceptedAt = acceptedAt,
                    LifecycleState = LifecycleState.Proposed,
                }, auditReconciliationRequired: true, now < acceptedAt ? acceptedAt : now, request.OperationClass);
            }

            if (existing is null || existing.CanonicalRevision is not null)
            {
                return null;
            }
            // Completion is final for this instance. Started after Failed still applies because it is the supported
            // restart, so a stale Started can also reopen Failed. A same-instance Retrying or Delayed report cannot
            // reopen Failed, and a lower Retrying count cannot rewind Retrying. Other stale reports can still reopen
            // Failed or Delayed or rewind counts and due times; that ordering is tracked as deferred work.
            if (string.Equals(existing.WorkflowInstanceId, request.WorkflowInstanceId, StringComparison.Ordinal) &&
                (existing.WorkflowStatus == CorrectionPropagationWorkflowStatuses.Completed ||
                    (existing.WorkflowStatus == CorrectionPropagationWorkflowStatuses.Failed && (retrying || delayed)) ||
                    (existing.WorkflowStatus == CorrectionPropagationWorkflowStatuses.Retrying && retrying &&
                        workflowRetryCount < existing.WorkflowRetryCount)))
            {
                return null;
            }
            int maxAttempts = request.ResolveRetryProfile().MaxTotalAttempts;
            return existing with
            {
                WorkflowInstanceId = request.WorkflowInstanceId,
                WorkflowStatus = workflowStatus,
                WorkflowRetryCount = workflowRetryCount,
                WorkflowLastFailureCode = currentFailure,
                FailureReasonCode = currentFailure,
                OwnerRole = delayed || failed || retrying
                    ? DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole
                    : existing.OwnerRole,
                TerminalReason = failed ? ChatBotMessageCodes.AssociationCorrectionPropagationFailed : null,
                TerminalReasonCode = failed ? ChatBotMessageCodes.AssociationCorrectionPropagationFailed : null,
                ReasonCode = reason,
                SafeNextActions = [ChatBotMessageCatalog.Resolve(reason).NextAction],
                CompletionStatus = failed ? OperationStatusRecord.Failed
                    : completed ? OperationStatusRecord.Completed
                    : existing.CompletionStatus == OperationStatusRecord.Failed
                        ? OperationStatusRecord.AcceptedProjectionPending
                        : existing.CompletionStatus,
                MaxAttempts = retrying || failed ? Math.Max(existing.MaxAttempts, maxAttempts) : existing.MaxAttempts,
                RetryCount = retrying || failed ? workflowRetryCount : existing.RetryCount,
                NextRetryAt = retrying ? retryDueAt : null,
                LastUpdatedAt = now < existing.LastUpdatedAt ? existing.LastUpdatedAt : now,
            };
        }, cancellationToken).ConfigureAwait(false);
    }
}
