namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Submits the pending decision. This is the only action that writes a durable decision command.</summary>
public sealed record ConfirmAssociationDecisionAction
{
    /// <summary>Gets the additional fields for this explicit confirmation.</summary>
    public AssociationDecisionInputs Inputs { get; init; } = new();
}
