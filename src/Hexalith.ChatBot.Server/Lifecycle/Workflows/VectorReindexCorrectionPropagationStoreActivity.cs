using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Projections.DerivedStores;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Performs the named vector reindex operation. A mapped owner adapter may use this work result
/// when preparing its own receipt. A remote operation or version skip alone cannot prove completion.
/// The governed association, intake and Projects-resolved destination case are distinct identities.
/// </summary>
internal sealed class VectorReindexCorrectionPropagationStoreActivity(IVectorReindexer reindexer)
    : ICorrectionPropagationStoreActivity
{
    /// <summary>The reason code surfaced when a completed reindex exceeded the M2 SLO deadline (NFR17a, P2 incident).</summary>
    public const string SloExceededReasonCode = "vector_reindex_slo_exceeded";

    public string StoreKey => CorrectionPropagationStoreKeys.VectorReindex;

    public async ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
        CorrectionPropagationActivityRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        VectorReindexOutcome outcome = reindexer is ICanonicalVectorReindexer canonical
            ? await canonical
                .ReindexCanonicalVectorsAsync(
                    request.TenantId,
                    request.AssociationId,
                    request.IntakeId,
                    request.CorrectionId,
                    request.SourceVersion,
                    request.CorrectedCaseId,
                    request.RemoteOperationId,
                    request.CorrectionStartedAtUtc ?? request.StartedAtUtc,
                    cancellationToken)
                .ConfigureAwait(false)
            : await reindexer
                .ReindexVectorsAsync(
                    request.TenantId,
                    request.CorrectionId,
                    request.SourceVersion,
                    [request.ImpactItem?.ResourceId ?? request.AssociationId],
                    request.CorrectionStartedAtUtc ?? request.StartedAtUtc,
                    cancellationToken)
                .ConfigureAwait(false);

        // Preserve the breach on historical work and the first late result. After the committed P2
        // the owner may verify a terminal rebuild. This result never acknowledges the obligation.
        bool recovering = outcome.IsTerminal && request.ImpactItem?.Kind == StoreKey &&
            request.OperationId is { } operation && request.CommittedIncidentId ==
                CorrectionImpactManifest.IncidentIdFor(request.TenantId, request.CorrectionId, operation);
        string? reasonCode = outcome.FailureReasonCode
            ?? (outcome.SloBreached && !recovering ? SloExceededReasonCode : null);

        return new CorrectionPropagationActivityResult(
            StoreKey,
            !outcome.IsTerminal ? "awaiting-completion" : reasonCode is null ? "success" : "failed",
            reasonCode,
            outcome.CompletedAtUtc,
            outcome.RemoteOperationId);
    }
}
