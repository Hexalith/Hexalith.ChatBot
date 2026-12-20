namespace Hexalith.ChatBot.UI.State.AssociationReview;

/// <summary>Requests an authorized association review read.</summary>
/// <param name="AssociationId">Opaque association workflow identifier.</param>
/// <param name="IntakeId">Optional intake identifier for revision-zero Received review before an association stream exists.</param>
/// <param name="PreserveContentWhileRefreshing">When true, refreshes in place without unmounting the active review.</param>
public sealed record LoadAssociationReviewAction(
    string AssociationId,
    string? IntakeId = null,
    bool PreserveContentWhileRefreshing = false);
