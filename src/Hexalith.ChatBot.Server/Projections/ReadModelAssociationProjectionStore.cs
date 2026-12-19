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
    }

    private static AssociationCandidateView MergeDecisionLinks(AssociationCandidateView? current, AssociationCandidateView incoming)
    {
        if (current is null) { return incoming; }

        // A backfill and a note can both have read the same predecessor. Merge inside the
        // conditional write so every retry uses the latest persisted decision history.
        var (earlier, latest) = current.SourceVersion > incoming.SourceVersion ? (incoming, current) : (current, incoming);
        if (earlier.TenantId != latest.TenantId || earlier.AssociationId != latest.AssociationId ||
            earlier.IntakeId != latest.IntakeId || earlier.DecisionEvidenceFingerprint is null ||
            earlier.DecisionEvidenceFingerprint != latest.DecisionEvidenceFingerprint ||
            earlier.DecisionEnvelopeIds is not { Count: > 0 } links)
        {
            return latest;
        }

        var known = latest.DecisionEnvelopeIds ?? [];
        string[] missing = [.. links.Except(known, StringComparer.Ordinal)];
        return missing.Length == 0 ? latest : latest with { DecisionEnvelopeIds = [.. missing, .. known] };
    }
}
