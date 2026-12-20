namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Clears private association review state when leaving the review route.</summary>
/// <param name="AssociationId">The association route being left, when known.</param>
public sealed record LeaveAssociationReviewAction(string? AssociationId = null);
