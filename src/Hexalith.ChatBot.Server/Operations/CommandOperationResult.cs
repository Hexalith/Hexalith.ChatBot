using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Operations;

/// <summary>A pure evaluation result retaining the unchanged state on rejection or replay.</summary>
/// <param name="State">The resulting or unchanged state.</param>
/// <param name="Conflict">The typed metadata-only rejection.</param>
/// <param name="IsReplay">Whether the exact stored state was returned.</param>
internal sealed record CommandOperationResult(CommandOperationState? State, CommandOperationConflict Conflict = CommandOperationConflict.None, bool IsReplay = false)
{
    /// <summary>Gets whether evaluation succeeded.</summary>
    public bool Succeeded => Conflict == CommandOperationConflict.None;

    /// <summary>Gets the reason of the replayed command outcome or transition, when supplied.</summary>
    internal string? ReplayReasonCode { get; init; }

    /// <summary>Gets the safe reason for the evaluated operation or transition.</summary>
    public string ReasonCode => Conflict switch
    {
        CommandOperationConflict.None => ReplayReasonCode ?? State!.Transitions[^1].ReasonCode,
        CommandOperationConflict.InvalidConcurrency => ChatBotMessageCodes.CommandContractInvalid,
        CommandOperationConflict.InvalidTransition or CommandOperationConflict.RetryNotEligible => ChatBotMessageCodes.InvalidLifecycleTransition,
        CommandOperationConflict.OperationConflict or CommandOperationConflict.RevisionConflict or CommandOperationConflict.DecisionConflict
            => ChatBotMessageCodes.IdempotencyConflictCommandExecution,
        _ => ChatBotMessageCodes.GenericDenial,
    };
}
