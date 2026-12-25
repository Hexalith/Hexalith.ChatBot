namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Active correction in the tenant index. Both endpoints change in one conditional write.</summary>
/// <param name="AssociationId">Workflow identity.</param>
/// <param name="SourceVersion">Workflow revision protecting a newer block from earlier deliveries.</param>
/// <param name="ProjectIds">Affected current, prior and destination Projects.</param>
/// <param name="Status">Current propagation status.</param>
/// <param name="PendingStores">Outstanding acknowledgements for this generation.</param>
internal sealed record ProjectCorrectionBlock(
    string AssociationId, long SourceVersion, string[] ProjectIds, string Status, string[] PendingStores)
{
    /// <summary>Collects only identifiers and status for the readiness check.</summary>
    internal static ProjectCorrectionBlock From(AssociationCandidateView view)
        => new(view.AssociationId, view.SourceVersion,
            [.. new[] { view.ProjectId, view.PriorProjectId, view.CorrectedProjectId }
                .OfType<string>().Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)],
            view.PropagationStatus ?? Association.CorrectionPropagationStatuses.Correcting,
            [.. (view.RequiredStoreKeys ?? Association.CorrectionPropagationStoreKeys.RequiredM0)
                .Except(view.CompletedStoreKeys ?? [], StringComparer.Ordinal)]);
}
