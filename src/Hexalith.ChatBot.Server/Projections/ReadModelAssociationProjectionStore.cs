using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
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

    public async Task<IReadOnlyList<ProjectCorrectionBlock>> ListByProjectAsync(
        string tenantId, string projectId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        var active = await store.GetAsync<ProjectCorrectionBlock[]>(ChatBotReadModelStoreNames.StateStoreName,
            ProjectIndexKeyFor(tenantId), cancellationToken).ConfigureAwait(false);
        return (active.Value ?? []).Where(block => block.ProjectIds.Contains(projectId, StringComparer.Ordinal)).ToArray();
    }

    public async Task SaveAsync(AssociationCandidateView view, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        bool blocking = ProjectionCorrectedContextReadinessPolicy.IsCorrectionBlocking(view);
        var context = new ReadModelWriteContext(Category: nameof(AssociationCandidateView),
            ProjectionType: nameof(AssociationProjectionHandler), CorrelationId: view.CorrelationId);

        // A single tenant-scoped index holds only active corrections. Publish both endpoints
        // before the view. A partial write can delay readiness but cannot expose a usable view.
        if (blocking)
        {
            await UpdateBlocksAsync(view, true, context, cancellationToken).ConfigureAwait(false);
        }

        var saved = await ReadModelWritePolicy.UpdateAsync<AssociationCandidateView>(store,
            ChatBotReadModelStoreNames.StateStoreName, AssociationCandidateView.KeyFor(view.TenantId, view.AssociationId),
            current => MergeDecisionLinks(current, view), context, cancellationToken: cancellationToken).ConfigureAwait(false);

        // Clear only after persisting completion, including an older writer overtaken by completion.
        // The projection's same-version redelivery repeats this idempotent cleanup.
        if ((blocking || saved.CorrectionId is not null || saved.LifecycleState == Contracts.Enums.LifecycleState.Corrected) &&
            !ProjectionCorrectedContextReadinessPolicy.IsCorrectionBlocking(saved))
        {
            await UpdateBlocksAsync(saved, false, context, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<ProjectCorrectionBlock[]> UpdateBlocksAsync(AssociationCandidateView view, bool blocking,
        ReadModelWriteContext context, CancellationToken token)
        => ReadModelWritePolicy.UpdateAsync<ProjectCorrectionBlock[]>(store, ChatBotReadModelStoreNames.StateStoreName,
            ProjectIndexKeyFor(view.TenantId), current =>
            {
                current ??= [];
                if (current.Any(item => item.AssociationId == view.AssociationId && item.SourceVersion > view.SourceVersion))
                {
                    return current;
                }

                var others = current.Where(item => item.AssociationId != view.AssociationId);
                return blocking ? [.. others, ProjectCorrectionBlock.From(view)] : [.. others];
            }, context, cancellationToken: token);

    private static string ProjectIndexKeyFor(string tenantId)
        => $"{Uri.EscapeDataString(tenantId)}:association-active-corrections";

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

        // Preserve immutable predecessor/successor lineage across concurrent annotation or back-link writes.
        if ((latest.SupersededByAssociationId is null && earlier.SupersededByAssociationId is not null) ||
            (latest.SuccessorAssociationId is null && earlier.SuccessorAssociationId is not null) ||
            (latest.PredecessorAssociationId is null && earlier.PredecessorAssociationId is not null) ||
            (latest.SupersedesAssociationId is null && earlier.SupersedesAssociationId is not null))
        {
            latest = latest with
            {
                PredecessorAssociationId = latest.PredecessorAssociationId ?? earlier.PredecessorAssociationId,
                SupersedesAssociationId = latest.SupersedesAssociationId ?? earlier.SupersedesAssociationId,
                SupersededByAssociationId = latest.SupersededByAssociationId ?? earlier.SupersededByAssociationId,
                SuccessorAssociationId = latest.SuccessorAssociationId ?? earlier.SuccessorAssociationId,
            };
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
