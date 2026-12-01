using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Gateway.Status;

/// <summary>Shared policy evaluated inside each atomic update, including every SDK ETag retry.</summary>
internal static class OperationStatusUpdatePolicy
{
    /// <summary>Validates the addressed key as well as the immutable stored identity.</summary>
    public static OperationStatusRecord ApplyUpdate(string tenantId, string operationId, OperationStatusRecord? current, OperationStatusRecord incoming)
    {
        if (incoming.TenantId != tenantId || incoming.OperationId != operationId)
        {
            throw new OperationStatusUpdateConflictException();
        }
        return Apply(current, incoming);
    }

    /// <summary>Merges acceptance proof into status already initialized by a replay.</summary>
    public static OperationStatusRecord MergeAcceptance(OperationStatusRecord? current, OperationStatusRecord receipt)
    {
        OperationStatusRecord validated = Apply(current, receipt);
        return current is null ? validated : current with
        {
            AuditStatus = validated.AuditStatus,
            LastUpdatedAt = current.LastUpdatedAt < receipt.LastUpdatedAt ? receipt.LastUpdatedAt : current.LastUpdatedAt,
        };
    }

    /// <summary>Preserves immutable identity and monotonic canonical state; rejects conflicting equal revisions.</summary>
    public static OperationStatusRecord Apply(OperationStatusRecord? current, OperationStatusRecord incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        incoming = Snapshot(incoming);
        ValidateCanonical(incoming);
        if (current is null)
        {
            return incoming;
        }
        // A corrupted persisted record (legacy or canonical) cannot be silently overwritten: fail closed.
        ValidateCanonical(current);
        if (current.TenantId != incoming.TenantId || current.OperationId != incoming.OperationId ||
            current.CommandId != incoming.CommandId || current.CorrelationId != incoming.CorrelationId ||
            current.AcceptedAt != incoming.AcceptedAt || current.OperationClass != incoming.OperationClass ||
            current.Origin != incoming.Origin || current.CreatedAt != incoming.CreatedAt ||
            current.EquivalenceVersion != incoming.EquivalenceVersion || current.PredecessorOperationId != incoming.PredecessorOperationId ||
            !(current.ResourceIds ?? []).SequenceEqual(incoming.ResourceIds ?? []))
        {
            throw new OperationStatusUpdateConflictException();
        }
        // Legacy workflow receipts did not carry canonical revisions and may restart an old workflow. Keep that
        // compatibility explicit: never upgrade them implicitly or let them overwrite a canonical fold.
        if (current.CanonicalRevision is null && incoming.CanonicalRevision is null)
        {
            OperationStatusRecord latest = incoming.LastUpdatedAt < current.LastUpdatedAt ? current : incoming;
            return latest with
            {
                // A receipt-proven commit is stronger than replay's conservative reconciliation inference.
                AuditStatus = current.AuditStatus == OperationStatusRecord.AuditCommitted || incoming.AuditStatus == OperationStatusRecord.AuditCommitted
                    ? OperationStatusRecord.AuditCommitted : latest.AuditStatus,
                DuplicateAttemptCount = Math.Max(current.DuplicateAttemptCount, incoming.DuplicateAttemptCount),
                PriorOutcome = latest.PriorOutcome ?? current.PriorOutcome ?? incoming.PriorOutcome,
            };
        }
        if (current.CanonicalRevision is null || incoming.CanonicalRevision is null ||
            current.ExpectedRevision != incoming.ExpectedRevision || current.MaxAttempts != incoming.MaxAttempts ||
            current.RetryCount != incoming.RetryCount || current.OriginalOperationId != incoming.OriginalOperationId ||
            JsonSerializer.Serialize(current.PriorOutcome) != JsonSerializer.Serialize(incoming.PriorOutcome))
        {
            throw new OperationStatusUpdateConflictException();
        }
        if (incoming.CanonicalRevision < current.CanonicalRevision)
        {
            return current;
        }
        if (incoming.CanonicalRevision == current.CanonicalRevision)
        {
            if (JsonSerializer.Serialize(current) != JsonSerializer.Serialize(incoming))
            {
                throw new OperationStatusUpdateConflictException();
            }
            return current;
        }
        bool terminal = current.ExecutionState is CommandExecutionState.Committed or CommandExecutionState.Rejected or CommandExecutionState.Failed;
        bool projectionAdvances = current.ExecutionState == CommandExecutionState.Committed &&
            current.ProjectionState != CommandProjectionState.Projected &&
            (incoming.ProjectionState == CommandProjectionState.Projected ||
                (current.ProjectionState == CommandProjectionState.ProjectionPending && incoming.ProjectionState == CommandProjectionState.ProjectionLagging));
        bool executionAdvances = !terminal && current.ExecutionState != incoming.ExecutionState &&
            (incoming.ExecutionState != CommandExecutionState.Received) &&
            (current.ExecutionState != CommandExecutionState.Received || incoming.ExecutionState == CommandExecutionState.Admitted || incoming.CanonicalRevision - current.CanonicalRevision >= 2);
        // Every declared step costs one revision: Received -> Admitted -> outcome -> projection progress. A gap smaller
        // than the folded steps between the two snapshots (for example a single-revision Admitted -> Committed+Projected
        // jump) cannot come from the reducer.
        bool revisionCoversSteps = incoming.CanonicalRevision - current.CanonicalRevision >=
            Math.Max(1, MinimumRevision(incoming) - MinimumRevision(current));
        if ((!projectionAdvances && !executionAdvances) || !revisionCoversSteps ||
            incoming.LastUpdatedAt < current.LastUpdatedAt ||
            incoming.DuplicateAttemptCount < current.DuplicateAttemptCount ||
            (current.CommittedRevision is not null && current.CommittedRevision != incoming.CommittedRevision) ||
            (current.ProjectionState == CommandProjectionState.Projected && incoming.ProjectionState != CommandProjectionState.Projected) ||
            (current.ExecutionState == CommandExecutionState.Admitted && incoming.ExecutionState == CommandExecutionState.Received) ||
            (terminal && (current.ExecutionState != incoming.ExecutionState || current.TerminalReason != incoming.TerminalReason ||
                current.TerminalReasonCode != incoming.TerminalReasonCode || current.FailureReasonCode != incoming.FailureReasonCode ||
                current.ReasonCode != incoming.ReasonCode || current.LifecycleState != incoming.LifecycleState ||
                current.OwnerRole != incoming.OwnerRole || current.DuplicateSafetyNote != incoming.DuplicateSafetyNote ||
                !current.SafeNextActions.SequenceEqual(incoming.SafeNextActions))) ||
            (current.PartialOutputCodes ?? []).Except(incoming.PartialOutputCodes ?? []).Any())
        {
            throw new OperationStatusUpdateConflictException();
        }
        return incoming;
    }

    /// <summary>Prevents mutable generated outcomes and arrays from changing stored identity outside the policy.</summary>
    public static OperationStatusRecord Snapshot(OperationStatusRecord record)
        => record with
        {
            ResourceIds = record.ResourceIds?.ToArray(),
            PartialOutputCodes = record.PartialOutputCodes?.ToArray(),
            // Retain a persisted null so validation fails closed instead of throwing while copying.
            SafeNextActions = record.SafeNextActions?.ToArray()!,
            PriorOutcome = record.PriorOutcome is not { } previous ? null : new()
            {
                CommandId = previous.CommandId, OperationId = previous.OperationId, TaskId = previous.TaskId,
                CorrelationId = previous.CorrelationId, AcceptedAt = previous.AcceptedAt, LifecycleState = previous.LifecycleState,
                ReasonCode = previous.ReasonCode, RetryEligible = previous.RetryEligible,
                PriorOutcome = previous.PriorOutcome is not { } prior ? null : new()
                {
                    CommandId = prior.CommandId, OperationId = prior.OperationId, TaskId = prior.TaskId,
                    CorrelationId = prior.CorrelationId, AcceptedAt = prior.AcceptedAt, LifecycleState = prior.LifecycleState,
                    ReasonCode = prior.ReasonCode, RetryEligible = prior.RetryEligible,
                },
            },
        };

    /// <summary>Checks persisted metadata before exposing it, including legacy records which must stay legacy.</summary>
    public static bool HasValidMetadata(OperationStatusRecord record)
    {
        try
        {
            ValidateCanonical(record);
            return true;
        }
        catch (OperationStatusUpdateConflictException)
        {
            return false;
        }
    }

    /// <summary>Returns the fewest folded revisions that can produce the snapshot's execution and projection state.</summary>
    private static long MinimumRevision(OperationStatusRecord record)
        => record.ExecutionState switch
        {
            CommandExecutionState.Received => 0,
            CommandExecutionState.Admitted => 1,
            CommandExecutionState.Committed when record.ProjectionState is CommandProjectionState.Projected or CommandProjectionState.ProjectionLagging => 3,
            _ => 2,
        };

    private static void ValidateCanonical(OperationStatusRecord record)
    {
        if (record.SafeNextActions is null || record.DuplicateAttemptCount < 0)
        {
            throw new OperationStatusUpdateConflictException();
        }
        if (record.CanonicalRevision is null)
        {
            if (record.ExecutionState is not null || record.ProjectionState is not null || record.ExpectedRevision is not null ||
                record.CommittedRevision is not null || record.LastTransition is not null || record.Origin is not null ||
                record.ResourceIds is not null || record.CreatedAt is not null || record.EquivalenceVersion is not null ||
                record.PredecessorOperationId is not null)
            {
                throw new OperationStatusUpdateConflictException();
            }
            return;
        }
        // Legacy workflow reconciliation never writes canonical folds, so its fields cannot appear on one.
        if (record.WorkflowInstanceId is not null || record.WorkflowStatus is not null || record.WorkflowRetryCount != 0 ||
            record.WorkflowLastFailureCode is not null)
        {
            throw new OperationStatusUpdateConflictException();
        }
        bool committed = record.ExecutionState == CommandExecutionState.Committed;
        string expectedCompletion = record.ExecutionState is CommandExecutionState.Rejected or CommandExecutionState.Failed ? OperationStatusRecord.Failed
            : committed && record.ProjectionState == CommandProjectionState.Projected ? OperationStatusRecord.Completed : OperationStatusRecord.AcceptedProjectionPending;
        Hexalith.ChatBot.Client.Generated.LifecycleState expectedLifecycle = record.ExecutionState switch
        {
            CommandExecutionState.Received => Hexalith.ChatBot.Client.Generated.LifecycleState.Received,
            CommandExecutionState.Rejected => Hexalith.ChatBot.Client.Generated.LifecycleState.Rejected,
            CommandExecutionState.Failed => Hexalith.ChatBot.Client.Generated.LifecycleState.Failed,
            _ => Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
        };
        bool validCommit = committed
            ? record.ExpectedRevision is >= 0 and < long.MaxValue && record.CommittedRevision == record.ExpectedRevision + 1
            : record.CommittedRevision is null;
        bool failedOutcome = record.ExecutionState is CommandExecutionState.Rejected or CommandExecutionState.Failed;
        if (record.CanonicalRevision < MinimumRevision(record) || record.ExpectedRevision is null or < 0 ||
            record.MaxAttempts < 1 || record.RetryCount < 0 || record.RetryCount >= record.MaxAttempts ||
            record.AuditStatus != (record.CommittedRevision is null ? OperationStatusRecord.AuditReconciling : OperationStatusRecord.AuditCommitted) ||
            (failedOutcome ? record.FailureReasonCode != record.ReasonCode : record.FailureReasonCode is not null) ||
            record.OperationClass is not { Length: > 0 and <= 80 } || record.OperationClass[0] is not (>= 'a' and <= 'z') ||
            record.OperationClass.Any(character => character is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')) ||
            !ChatBotOperationId.TryParse(record.OperationId, out ChatBotOperationId operationId) || operationId.Value != record.OperationId || record.OperationId != record.CommandId ||
            (record.RetryCount == 0) != (record.PredecessorOperationId is null) ||
            !ChatBotOperationId.TryParse(record.OriginalOperationId, out ChatBotOperationId originalId) || originalId.Value != record.OriginalOperationId ||
            !ChatBotCorrelationId.TryParse(record.CorrelationId, out ChatBotCorrelationId correlationId) || correlationId.Value != record.CorrelationId ||
            (record.PredecessorOperationId is { } predecessor &&
                (!ChatBotOperationId.TryParse(predecessor, out ChatBotOperationId previousId) || previousId.Value != predecessor || predecessor == record.OperationId)) ||
            !HasValidPriorOutcome(record) ||
            (record.RetryCount == 0
                ? originalId.Value != record.OperationId
                : originalId.Value == record.OperationId || (record.RetryCount == 1 ? originalId.Value != record.PredecessorOperationId : originalId.Value == record.PredecessorOperationId)) ||
            record.ExecutionState is not { } execution || !Enum.IsDefined(execution) ||
            record.ProjectionState is not { } projection || !Enum.IsDefined(projection) ||
            record.Origin is null || ChatBotSurfaceOrigins.ToWireValue(ChatBotSurfaceOrigins.FromWireValueOrDefault(record.Origin)) != record.Origin ||
            record.ResourceIds is null || record.ResourceIds.Any(resource => !Hexalith.ChatBot.Server.Operations.CommandOperationMetadataValidation.IsValidResourceId(resource)) ||
            record.CreatedAt is null || record.CreatedAt.Value.Offset != TimeSpan.Zero || record.EquivalenceVersion != "v1" ||
            record.AcceptedAt.Offset != TimeSpan.Zero || record.AcceptedAt != record.CreatedAt || record.AcceptedAt > record.LastUpdatedAt ||
            record.LastUpdatedAt.Offset != TimeSpan.Zero ||
            record.LastTransition is not { } transition || transition.Revision != record.CanonicalRevision ||
            (transition.PreEffectFailure && transition.State != CommandExecutionState.Failed) ||
            transition.State != record.ExecutionState || transition.ProjectionState != record.ProjectionState ||
            transition.CommittedRevision != record.CommittedRevision || transition.OccurredAt.Offset != TimeSpan.Zero ||
            transition.OccurredAt != record.LastUpdatedAt || !Hexalith.ChatBot.Server.Operations.CommandOperationMetadataValidation.IsValidActorId(transition.ActorId) ||
            !ChatBotCorrelationId.TryParse(transition.CorrelationId, out ChatBotCorrelationId transitionCorrelation) || transitionCorrelation.Value != transition.CorrelationId ||
            !ChatBotMessageCatalog.IsKnown(transition.ReasonCode) ||
            transition.ReasonCode == ChatBotMessageCodes.GenericDenial ||
            !validCommit || record.LifecycleState != expectedLifecycle ||
            !ChatBotMessageCatalog.IsKnown(record.ReasonCode) || record.ReasonCode == ChatBotMessageCodes.GenericDenial ||
            !record.SafeNextActions.SequenceEqual(new[] { ChatBotMessageCatalog.Resolve(record.ReasonCode).NextAction }) ||
            record.NextRetryAt is not null ||
            // Until projection progresses, the last transition of a committed fold is its commit outcome.
            ((record.ExecutionState != CommandExecutionState.Committed || record.ProjectionState == CommandProjectionState.ProjectionPending) &&
                record.ReasonCode != transition.ReasonCode) ||
            (record.ExecutionState is CommandExecutionState.Committed or CommandExecutionState.Rejected or CommandExecutionState.Failed
                ? record.TerminalReason != record.ReasonCode || record.TerminalReasonCode != record.ReasonCode
                : record.TerminalReason is not null || record.TerminalReasonCode is not null) ||
            (!committed && record.ProjectionState != CommandProjectionState.ProjectionPending) ||
            record.CompletionStatus != expectedCompletion ||
            (record.CompletionStatus == OperationStatusRecord.Completed && (!committed || record.ProjectionState != CommandProjectionState.Projected)))
        {
            throw new OperationStatusUpdateConflictException();
        }
    }

    private static bool HasValidPriorOutcome(OperationStatusRecord record)
        => record.PriorOutcome is { } prior
            ? record.PredecessorOperationId is { } predecessor && prior.OperationId == predecessor &&
                prior.CommandId == predecessor && prior.TaskId is null && prior.PriorOutcome is null &&
                ChatBotCorrelationId.TryParse(prior.CorrelationId, out ChatBotCorrelationId correlation) && correlation.Value == prior.CorrelationId &&
                prior.LifecycleState == Hexalith.ChatBot.Client.Generated.LifecycleState.Failed &&
                Enum.IsDefined(prior.ReasonCode) && prior.ReasonCode != Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Generic_denial &&
                prior.AcceptedAt.Offset == TimeSpan.Zero && prior.AcceptedAt <= record.AcceptedAt && !prior.RetryEligible
            : record.PredecessorOperationId is null;
}
