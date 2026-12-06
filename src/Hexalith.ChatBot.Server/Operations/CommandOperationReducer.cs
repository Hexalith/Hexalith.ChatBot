using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts;
using Hexalith.ChatBot.Server.Gateway.Idempotency;

namespace Hexalith.ChatBot.Server.Operations;

/// <summary>
/// Pure canonical contract evaluation for synthetic evidence. Not registered with a live execution or persistence
/// service: A6/A13 owner/protection acceptance and retry-profile approval remain required before runtime use.
/// </summary>
internal static class CommandOperationReducer
{
    /// <summary>Creates an attempt or returns its exact stored fold for equivalent lifetime replay.</summary>
    public static CommandOperationResult Receive(CommandOperationIdentity identity, JsonElement input,
        long? expectedRevision, string? decisionSlotId = null, CommandOperationState? current = null,
        CommandOperationState? occupiedDecision = null, int maxAttempts = 1)
        => ReceiveCore(identity, input, expectedRevision, decisionSlotId, current, occupiedDecision, maxAttempts, allowPredecessor: false);

    private static CommandOperationResult ReceiveCore(CommandOperationIdentity identity, JsonElement input,
        long? expectedRevision, string? decisionSlotId, CommandOperationState? current,
        CommandOperationState? occupiedDecision, int maxAttempts, bool allowPredecessor)
    {
        ArgumentNullException.ThrowIfNull(identity);
        // Validate guards independently of replay, before comparing semantic input.
        if (expectedRevision is null or < 0 || maxAttempts < 1 ||
            (decisionSlotId is not null && !CommandOperationMetadataValidation.IsValidResourceId(decisionSlotId)))
        {
            return new(current, CommandOperationConflict.InvalidConcurrency);
        }
        if (!TryHashInput(input, out string? hash))
        {
            return new(current, CommandOperationConflict.OperationConflict);
        }
        if (current is not null)
        {
            bool equivalent = current.Identity.TenantId == identity.TenantId &&
                current.Identity.OperationId == identity.OperationId && current.Identity.CommandType == identity.CommandType && current.Identity.ActorId == identity.ActorId &&
                current.Identity.OperationClass == identity.OperationClass &&
                current.Identity.EquivalenceVersion == identity.EquivalenceVersion &&
                current.Identity.ResourceIds.SequenceEqual(identity.ResourceIds, StringComparer.Ordinal) &&
                current.Identity.PredecessorOperationId == identity.PredecessorOperationId &&
                current.CanonicalInputHash == hash && current.Concurrency.ExpectedRevision == expectedRevision &&
                current.Concurrency.DecisionSlotId == decisionSlotId;
            if (!equivalent)
            {
                return new(current, CommandOperationConflict.OperationConflict);
            }

            return new(current, IsReplay: true)
            {
                ReplayReasonCode = current.IsTerminal
                    ? current.Transitions.First(transition => transition.State == current.ExecutionState).ReasonCode
                    : null,
            };
        }
        // An existing linked attempt has the same lifetime replay contract as the first attempt.
        // Only creation of a new predecessor-linked attempt must pass through Retry.
        if (!allowPredecessor && identity.PredecessorOperationId is not null)
        {
            return new(current, CommandOperationConflict.RetryNotEligible);
        }
        if (decisionSlotId is not null && occupiedDecision is not null &&
            occupiedDecision.Identity.TenantId == identity.TenantId && occupiedDecision.Concurrency.DecisionSlotId == decisionSlotId)
        {
            return new(null, CommandOperationConflict.DecisionConflict);
        }
        CommandOperationTransition received = new(0, CommandExecutionState.Received, CommandProjectionState.ProjectionPending,
            identity.ActorId, identity.CreatedAt, ChatBotMessageCodes.CommandAccepted, identity.CorrelationId);
        return new(new(identity, hash, new(expectedRevision, decisionSlotId), Array.AsReadOnly(new[] { received }), MaxAttempts: maxAttempts));
    }

    /// <summary>Evaluates and folds an execution transition at the expected canonical revision.</summary>
    public static CommandOperationResult Transition(CommandOperationState current, long? expectedRevision,
        CommandExecutionState target, string actorId, DateTimeOffset serverUtc, string reasonCode, string correlationId,
        long? committedRevision = null, bool preEffectFailure = false)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (expectedRevision is null or < 0)
        {
            return new(current, CommandOperationConflict.InvalidConcurrency);
        }
        if (expectedRevision != current.Revision || current.Revision == long.MaxValue)
        {
            return new(current, CommandOperationConflict.RevisionConflict);
        }
        return Apply(current, new(current.Revision + 1, target, current.ProjectionState, actorId,
            serverUtc.ToUniversalTime(), reasonCode, correlationId, committedRevision, preEffectFailure));
    }

    /// <summary>Folds projection progress without changing or reopening a committed execution outcome.</summary>
    public static CommandOperationResult Project(CommandOperationState current, long? expectedRevision,
        CommandProjectionState projection, string actorId, DateTimeOffset serverUtc, string reasonCode, string correlationId)
    {
        ArgumentNullException.ThrowIfNull(current);
        return expectedRevision is null or < 0
            ? new(current, CommandOperationConflict.InvalidConcurrency)
            : expectedRevision != current.Revision || current.Revision == long.MaxValue ? new(current, CommandOperationConflict.RevisionConflict)
            : Apply(current, new(current.Revision + 1, current.ExecutionState, projection, actorId,
                serverUtc.ToUniversalTime(), reasonCode, correlationId, current.CommittedRevision));
    }

    /// <summary>Replays one declared event; invalid or incompatible events leave the fold unchanged.</summary>
    public static CommandOperationResult Apply(CommandOperationState current, CommandOperationTransition transition)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(transition);
        if (ChatBotCorrelationId.TryParse(transition.CorrelationId, out ChatBotCorrelationId correlation))
        {
            transition = transition with { CorrelationId = correlation.Value };
        }
        // DateTimeOffset equality compares instants, so a non-UTC spelling of a stored event must not match as replay.
        if (transition.OccurredAt.Offset != TimeSpan.Zero)
        {
            return new(current, CommandOperationConflict.InvalidTransition);
        }
        if (current.Transitions.Contains(transition))
        {
            return new(current, IsReplay: true) { ReplayReasonCode = transition.ReasonCode };
        }
        if (current.Revision == long.MaxValue || transition.Revision != current.Revision + 1)
        {
            return new(current, CommandOperationConflict.RevisionConflict);
        }
        bool projectionChange = transition.State == current.ExecutionState &&
            current.ExecutionState == CommandExecutionState.Committed &&
            transition.ProjectionState != current.ProjectionState &&
            (transition.ProjectionState == CommandProjectionState.Projected ||
                (current.ProjectionState == CommandProjectionState.ProjectionPending && transition.ProjectionState == CommandProjectionState.ProjectionLagging)) &&
            current.ProjectionState != CommandProjectionState.Projected &&
            transition.CommittedRevision == current.CommittedRevision;
        bool executionChange = !current.IsTerminal && transition.ProjectionState == current.ProjectionState &&
            ((current.ExecutionState == CommandExecutionState.Received && transition.State == CommandExecutionState.Admitted) ||
            (current.ExecutionState == CommandExecutionState.Admitted && transition.State is CommandExecutionState.Committed or CommandExecutionState.Rejected or CommandExecutionState.Failed));
        bool commitValid = transition.State == CommandExecutionState.Committed
            ? transition.CommittedRevision is >= 0 &&
                (projectionChange || (current.Concurrency.ExpectedRevision < long.MaxValue && transition.CommittedRevision == current.Concurrency.ExpectedRevision + 1))
            : transition.CommittedRevision is null;
        if ((!projectionChange && !executionChange) || !commitValid || !Enum.IsDefined(transition.State) ||
            !Enum.IsDefined(transition.ProjectionState) || !CommandOperationMetadataValidation.IsValidActorId(transition.ActorId) ||
            transition.OccurredAt < current.Transitions[^1].OccurredAt ||
            !ChatBotIdentity.IsValidUlid(transition.CorrelationId) || !ChatBotMessageCatalog.IsKnown(transition.ReasonCode) ||
            transition.ReasonCode == ChatBotMessageCodes.GenericDenial ||
            (transition.PreEffectFailure && transition.State != CommandExecutionState.Failed))
        {
            return new(current, CommandOperationConflict.InvalidTransition);
        }
        return new(current with { Transitions = Array.AsReadOnly(current.Transitions.Append(transition).ToArray()) });
    }

    /// <summary>Creates a distinct predecessor-linked attempt only after an eligible failure before any effect.</summary>
    /// <remarks>The optional occupant of the inherited decision slot rejects the retry unless it is an earlier attempt of
    /// the same retry chain.</remarks>
    public static CommandOperationResult Retry(CommandOperationState previous, CommandOperationIdentity identity,
        JsonElement input, long? expectedRevision, CommandOperationState? occupiedDecision = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(identity);
        if (expectedRevision is null or < 0)
        {
            return new(previous, CommandOperationConflict.InvalidConcurrency);
        }
        if (!previous.RetryEligible || identity.CommandType != previous.Identity.CommandType ||
            identity.EquivalenceVersion != previous.Identity.EquivalenceVersion ||
            !TryHashInput(input, out string? hash) || hash != previous.CanonicalInputHash || identity.OperationId == previous.Identity.OperationId ||
            identity.OperationId == previous.OriginalOperationId ||
            identity.OperationId == previous.Identity.PredecessorOperationId ||
            (previous.PriorOperationIds is not null && previous.PriorOperationIds.Contains(identity.OperationId, StringComparer.Ordinal)) ||
            identity.PredecessorOperationId != previous.Identity.OperationId || identity.TenantId != previous.Identity.TenantId ||
            identity.ActorId != previous.Identity.ActorId || !identity.ResourceIds.SequenceEqual(previous.Identity.ResourceIds) ||
            identity.OperationClass != previous.Identity.OperationClass || identity.CreatedAt < previous.Transitions[^1].OccurredAt)
        {
            return new(previous, CommandOperationConflict.RetryNotEligible);
        }
        string[] priorIds = CollectPriorOperationIds(previous);
        CommandOperationState? occupant = occupiedDecision is not null && priorIds.Contains(occupiedDecision.Identity.OperationId, StringComparer.Ordinal)
            ? null
            : occupiedDecision;
        CommandOperationResult result = ReceiveCore(identity, input, expectedRevision, previous.Concurrency.DecisionSlotId, null, occupant, previous.MaxAttempts, allowPredecessor: true);
        if (!result.Succeeded)
        {
            return result with { State = previous };
        }
        return result with
        {
            State = result.State! with
            {
                Attempt = previous.Attempt + 1,
                OriginalOperationId = priorIds[0],
                PriorOperationIds = Array.AsReadOnly(priorIds),
                PriorOutcome = new(previous.Identity.OperationId, previous.Identity.CorrelationId, previous.Identity.CreatedAt,
                    previous.ExecutionState, previous.Transitions[^1].ReasonCode, previous.CommittedRevision),
            },
        };
    }

    private static bool TryHashInput(JsonElement input, [NotNullWhen(true)] out string? hash)
    {
        hash = null;
        if (input.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            hash = CoarseIdempotencyCanonicalizer.HashCanonicalJson(input);
            return true;
        }
        catch (InvalidOperationException exception) when (exception is not ObjectDisposedException)
        {
            // JSON strings and property names can fail Unicode decoding after the document has parsed.
            return false;
        }
    }

    private static string[] CollectPriorOperationIds(CommandOperationState previous)
    {
        List<string> priorIds = [];
        AddIfMissing(priorIds, previous.OriginalOperationId);
        if (previous.PriorOperationIds is not null)
        {
            foreach (string id in previous.PriorOperationIds)
            {
                AddIfMissing(priorIds, id);
            }
        }
        AddIfMissing(priorIds, previous.Identity.PredecessorOperationId);
        AddIfMissing(priorIds, previous.Identity.OperationId);
        return priorIds.ToArray();
    }

    private static void AddIfMissing(List<string> priorIds, string? id)
    {
        if (id is not null && !priorIds.Contains(id, StringComparer.Ordinal))
        {
            priorIds.Add(id);
        }
    }
}
