using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class ProjectionCorrectedContextReadinessPolicy(
    IAssociationProjectionStore associationProjectionStore) : ICorrectedContextReadinessPolicy
{
    public async ValueTask<CorrectedContextReadiness> EvaluateAsync(
        string tenantId,
        string associationId,
        long sourceVersion,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);

        AssociationCandidateView? view = await associationProjectionStore
            .GetAsync(tenantId, associationId, cancellationToken)
            .ConfigureAwait(false);
        if (view is null || view.SourceVersion < sourceVersion)
        {
            return new CorrectedContextReadiness(
                false,
                CorrectionPropagationStatuses.Pending,
                "association_correction_stale_source_version",
                CorrectionPropagationStoreKeys.RequiredM0);
        }

        if (view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            !string.Equals(view.DownstreamImpactStatus, CorrectionPropagationStatuses.Complete, StringComparison.Ordinal) ||
            view.IsCorrectedContextStale)
        {
            return Blocked(view);
        }

        return new CorrectedContextReadiness(true, CorrectionPropagationStatuses.Complete, "none", []);
    }

    public async ValueTask<CorrectedContextReadiness> EvaluateAssociationContextAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);

        AssociationCandidateView? view = await associationProjectionStore
            .GetAsync(tenantId, associationId, cancellationToken)
            .ConfigureAwait(false);
        return view is not null && IsCorrectionBlocking(view)
            ? Blocked(view)
            : new CorrectedContextReadiness(true, CorrectionPropagationStatuses.Complete, "none", []);
    }

    public async ValueTask<CorrectedContextReadiness> EvaluateProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);

        IReadOnlyList<ProjectCorrectionBlock> views = await associationProjectionStore
            .ListByProjectAsync(tenantId, projectId, cancellationToken)
            .ConfigureAwait(false);
        ProjectCorrectionBlock? blocking = views.FirstOrDefault();
        return blocking is not null
            ? new CorrectedContextReadiness(false, blocking.Status, "association_ai_context_blocked", blocking.PendingStores)
            : new CorrectedContextReadiness(true, CorrectionPropagationStatuses.Complete, "none", []);
    }

    internal static bool IsCorrectionBlocking(AssociationCandidateView view)
        => view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            view.IsCorrectedContextStale ||
            (!string.IsNullOrWhiteSpace(view.CorrectionId) &&
             !string.Equals(view.DownstreamImpactStatus, CorrectionPropagationStatuses.Complete, StringComparison.Ordinal));

    private static CorrectedContextReadiness Blocked(AssociationCandidateView view)
    {
        string[] completed = view.CompletedStoreKeys?.ToArray() ?? [];
        string[] pending = (view.RequiredStoreKeys ?? CorrectionPropagationStoreKeys.RequiredM0)
            .Where(storeKey => !completed.Contains(storeKey, StringComparer.Ordinal))
            .ToArray();
        return new CorrectedContextReadiness(
            false,
            view.PropagationStatus ?? CorrectionPropagationStatuses.Correcting,
            "association_ai_context_blocked",
            pending);
    }
}
