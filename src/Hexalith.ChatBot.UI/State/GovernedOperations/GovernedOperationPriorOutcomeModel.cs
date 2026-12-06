namespace Hexalith.ChatBot.UI.State.GovernedOperations;

/// <summary>Authorized prior outcome metadata, without its legacy retry flag.</summary>
/// <param name="OperationId">The recorded operation identifier.</param>
/// <param name="CommandId">The recorded command identifier.</param>
/// <param name="CorrelationId">The recorded correlation identifier.</param>
/// <param name="LifecycleState">The recorded lifecycle token.</param>
/// <param name="ReasonCode">The recorded catalog reason code.</param>
internal sealed record GovernedOperationPriorOutcomeModel(
    string OperationId,
    string CommandId,
    string CorrelationId,
    string LifecycleState,
    string ReasonCode);
