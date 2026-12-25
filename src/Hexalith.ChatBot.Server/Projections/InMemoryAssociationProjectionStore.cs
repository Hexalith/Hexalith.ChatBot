using System.Collections.Concurrent;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed class InMemoryAssociationProjectionStore : IAssociationProjectionStore
{
    private readonly ConcurrentDictionary<string, AssociationCandidateView> _views = new(StringComparer.Ordinal);

    public Task<AssociationCandidateView?> GetAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = _views.TryGetValue(AssociationCandidateView.KeyFor(tenantId, associationId), out AssociationCandidateView? view);
        return Task.FromResult(view);
    }

    public Task<IReadOnlyList<ProjectCorrectionBlock>> ListByProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        cancellationToken.ThrowIfCancellationRequested();

        ProjectCorrectionBlock[] matches = _views.Values
            .Where(Lifecycle.Workflows.ProjectionCorrectedContextReadinessPolicy.IsCorrectionBlocking)
            .Where(view => string.Equals(view.TenantId, tenantId, StringComparison.Ordinal) &&
                (string.Equals(view.ProjectId, projectId, StringComparison.Ordinal) ||
                 string.Equals(view.PriorProjectId, projectId, StringComparison.Ordinal) ||
                 string.Equals(view.CorrectedProjectId, projectId, StringComparison.Ordinal)))
            .Select(ProjectCorrectionBlock.From)
            .ToArray();
        return Task.FromResult<IReadOnlyList<ProjectCorrectionBlock>>(matches);
    }

    public Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        cancellationToken.ThrowIfCancellationRequested();
        _views.AddOrUpdate(AssociationCandidateView.KeyFor(view.TenantId, view.AssociationId), view,
            (_, current) => current.SourceVersion > view.SourceVersion ? current : view);
        return Task.CompletedTask;
    }
}
