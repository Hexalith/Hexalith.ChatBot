namespace Hexalith.ChatBot.Server.Projections;

internal interface IAssociationProjectionStore
{
    Task<AssociationCandidateView?> GetAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssociationCandidateView>> ListByProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AssociationCandidateView>>([]);

    Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default);
}
