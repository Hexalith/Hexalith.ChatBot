using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Projections.DerivedStores;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;

/// <summary>A controlled, version-guarded owner, with a separate worker submission path.</summary>
internal sealed class ControlledCorrectionOwner(CorrectionPropagationHarness harness, string kind, string actor)
    : ICorrectionPropagationStoreActivity
{
    /// <inheritdoc />
    public string ActorId => actor;

    /// <inheritdoc />
    public string StoreKey => kind;

    /// <inheritdoc />
    public async ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
        CorrectionPropagationActivityRequest request, CancellationToken cancellationToken)
    {
        harness.Calls.Add(request);
        if (harness.TimeoutAcrossDeadline)
        {
            harness.TimeoutAcrossDeadline = false;
            harness.UtcNow = harness.Manifest.EstimatedCompletionAtUtc.AddSeconds(1);
            throw new TimeoutException();
        }
        var item = request.ImpactItem!;
        var manifest = harness.Manifest;
        var key = (request.TenantId, item.ResourceId);
        if (harness.PoisonUntilDelayed == item.Kind && harness.Alerts.Alerts.Count == 0)
        {
            throw new InvalidOperationException("poison");
        }
        if (harness.PendingOnce == item.Kind && request.RemoteOperationId is null)
        {
            return new(item.StoreKey, "awaiting-completion", null, harness.UtcNow, "operation-one");
        }
        if (harness.FalseSuccess == item.Kind)
        {
            return new(item.StoreKey, "success", null, harness.UtcNow, Confirmed: true);
        }
        if (request.OperationId != manifest.OperationId || request.CorrelationId != manifest.CorrelationId ||
            request.CorrectionId != manifest.CorrectionId || item.ActorId != actor || item.Kind != kind ||
            !harness.Records.TryGetValue(key, out var current) || current.Version != item.SourceVersion ||
            current.Project != request.PriorProjectId)
        {
            return new(item.StoreKey, "failed", "version_conflict", harness.UtcNow);
        }

        if (kind == CorrectionPropagationStoreKeys.VectorReindex)
        {
            VectorReindexCorrectionPropagationStoreActivity rebuild = new(harness.Reindexer);
            var outcome = await rebuild.InvalidateAndRebuildAsync(request, cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccessful) { return outcome; }

            // A skipped write is safe only when every stored derivative proves this exact correction.
            string expected = FormattableString.Invariant($"reindex:{request.CorrectionId}:{request.SourceVersion}");
            foreach (var store in DerivedStorePartition.AllClasses)
            {
                var rebuilt = await harness.DerivedStore.GetAsync(store, request.TenantId, item.ResourceId, cancellationToken)
                    .ConfigureAwait(false);
                if (rebuilt?.ContentDigest != expected)
                {
                    return new(item.StoreKey, "failed", "version_conflict", harness.UtcNow);
                }
            }
        }

        bool disposition = item.RequiredOutcome == "disposition";
        long version = disposition ? current.Version : current.Version + 1;
        string evidence = AssociationRoutingAudit.Digest(new
        {
            request.AttemptId, item.ItemId, NewVersion = version, OldVersion = current.Version,
            Project = disposition ? current.Project : request.CorrectedProjectId,
        });
        AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack = new(
            request.AssociationId, request.CorrectionId, request.WorkflowInstanceId, item.StoreKey,
            request.SourceVersion, request.PriorProjectId, request.CorrectedProjectId,
            request.StartedAtUtc, harness.UtcNow, disposition ? "contained" : "success", null,
            "metadata_only", "collaboration_input", DaprCorrectionPropagationCoordinator.SchemaVersion);
        if (!await harness.CommitOwnerAsync(ack, actor, request.ExpectedRevision, version, evidence, cancellationToken).ConfigureAwait(false))
        {
            return new(item.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.Unconfirmed, harness.UtcNow);
        }
        if (!disposition) { harness.Records[key] = (version, request.CorrectedProjectId); }
        return new(item.StoreKey, ack.Outcome, null, harness.UtcNow);
    }
}
