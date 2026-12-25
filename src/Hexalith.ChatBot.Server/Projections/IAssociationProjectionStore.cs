namespace Hexalith.ChatBot.Server.Projections;

internal interface IAssociationProjectionStore
{
    Task<AssociationCandidateView?> GetAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists active correction blocks for one Project, including provisional blocks during a partial write.</summary>
    Task<IReadOnlyList<ProjectCorrectionBlock>> ListByProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default);
}
