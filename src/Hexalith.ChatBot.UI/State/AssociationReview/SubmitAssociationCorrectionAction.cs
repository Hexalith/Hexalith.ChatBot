namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Begins a single correction operation for the current review round.</summary>
public sealed record SubmitAssociationCorrectionAction
{
    /// <summary>Stable identity shared by the submission and its reconciliation guard.</summary>
    internal string CommandId { get; } = Contracts.Identities.ChatBotCommandId.New().Value;
}
