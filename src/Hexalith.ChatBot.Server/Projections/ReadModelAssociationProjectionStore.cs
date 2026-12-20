using Hexalith.ChatBot.Server.Association;
using Hexalith.EventStore.Client.Projections;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>
/// Production association routing/progress projection store backed by the platform read-model store.
/// </summary>
internal sealed class ReadModelAssociationProjectionStore(IReadModelStore store) : IAssociationProjectionStore
{
    public async Task<AssociationCandidateView?> GetAsync(
        string tenantId,
        string associationId,
        CancellationToken cancellationToken = default)
        => (await store
            .GetAsync<AssociationCandidateView>(
                ChatBotReadModelStoreNames.StateStoreName,
                AssociationCandidateView.KeyFor(tenantId, associationId),
                cancellationToken)
            .ConfigureAwait(false)).Value;

    public async Task<IReadOnlyList<AssociationCandidateView>> ListByProjectAsync(
        string tenantId,
        string projectId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);

        string[]? associationIds = (await store
            .GetAsync<string[]>(
                ChatBotReadModelStoreNames.StateStoreName,
                ProjectIndexKeyFor(tenantId, projectId),
                cancellationToken)
            .ConfigureAwait(false)).Value;
        if (associationIds is not { Length: > 0 })
        {
            return [];
        }

        List<AssociationCandidateView> views = [];
        foreach (string associationId in associationIds)
        {
            AssociationCandidateView? view = await GetAsync(tenantId, associationId, cancellationToken).ConfigureAwait(false);
            if (view is not null &&
                string.Equals(view.TenantId, tenantId, StringComparison.Ordinal) &&
                (string.Equals(view.ProjectId, projectId, StringComparison.Ordinal) ||
                 string.Equals(view.PriorProjectId, projectId, StringComparison.Ordinal) ||
                 string.Equals(view.CorrectedProjectId, projectId, StringComparison.Ordinal)))
            {
                views.Add(view);
            }
        }

        return views;
    }

    public async Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        _ = await ReadModelWritePolicy
            .UpdateAsync<AssociationCandidateView>(
                store,
                ChatBotReadModelStoreNames.StateStoreName,
                AssociationCandidateView.KeyFor(view.TenantId, view.AssociationId),
                current => MergeDecisionLinks(current, view),
                new ReadModelWriteContext(Category: nameof(AssociationCandidateView), ProjectionType: nameof(AssociationProjectionHandler), CorrelationId: view.CorrelationId),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        string[] projectIds = new[] { view.ProjectId, view.PriorProjectId, view.CorrectedProjectId }
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (string projectId in projectIds)
        {
            _ = await ReadModelWritePolicy
                .UpdateAsync<string[]>(
                    store,
                    ChatBotReadModelStoreNames.StateStoreName,
                    ProjectIndexKeyFor(view.TenantId, projectId),
                    current => current is null
                        ? [view.AssociationId]
                        : current.Contains(view.AssociationId, StringComparer.Ordinal)
                            ? current
                            : [.. current, view.AssociationId],
                    new ReadModelWriteContext(Category: nameof(AssociationCandidateView), ProjectionType: nameof(AssociationProjectionHandler), CorrelationId: view.CorrelationId),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static string ProjectIndexKeyFor(string tenantId, string projectId)
        => $"{tenantId}:association-project-index:{projectId}";

    private static AssociationCandidateView MergeDecisionLinks(AssociationCandidateView? current, AssociationCandidateView incoming)
    {
        if (current is null) { return incoming; }

        // A backfill and a note can both have read the same predecessor. Merge inside the
        // conditional write so every retry uses the latest persisted decision history.
        var (earlier, latest) = current.SourceVersion > incoming.SourceVersion ? (incoming, current) : (current, incoming);
        if (!earlier.IsCompatibleSource(latest.TenantId, latest.AssociationId, latest.IntakeId, latest.SourceMailboxId,
            latest.SourceConversationId, latest.SourceThreadId, latest.RetentionClass, latest.RedactionState, latest.DecisionEvidenceFingerprint))
        {
            return latest;
        }

        // Scoring establishes the operation before there is any decision envelope to merge.
        if (latest.OperationId is null && earlier.OperationId is not null)
        {
            latest = latest with { OperationId = earlier.OperationId };
        }

        if (!AssociationDecisionAudit.Digest(earlier.DecisionEvidenceFingerprint) ||
            latest.DecisionEvidenceFingerprint is null && (latest.DecisionEnvelopeId is not null || latest.DecisionEnvelopeIds is { Count: > 0 }) ||
            earlier.DecisionEnvelopeIds is not { Count: > 0 } links)
        {
            return latest;
        }

        // A later cursor may belong to a correction or note that never saw the confirmation.
        // Select the annotation target by decision revision, keeping all other state at the head.
        bool newerDecision = earlier.DecisionEnvelopeRevision is > 0 &&
            earlier.DecisionEnvelopeRevision <= earlier.SourceVersion &&
            earlier.DecisionEnvelopeRevision > (latest.DecisionEnvelopeRevision ?? 0) &&
            earlier.DecisionEnvelopeId is { } target && links.Contains(target, StringComparer.Ordinal);
        var (older, newer) = newerDecision ? (latest, earlier) : (earlier, latest);
        var known = newer.DecisionEnvelopeIds ?? [];
        return latest with
        {
            DecisionEnvelopeId = newer.DecisionEnvelopeId,
            DecisionEnvelopeRevision = newer.DecisionEnvelopeRevision,
            DecisionEvidenceFingerprint = earlier.DecisionEvidenceFingerprint,
            DecisionEnvelopeIds = [.. (older.DecisionEnvelopeIds ?? []).Except(known, StringComparer.Ordinal), .. known],
        };
    }
}
