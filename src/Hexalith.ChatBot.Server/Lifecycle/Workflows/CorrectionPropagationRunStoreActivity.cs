using Dapr.Workflow;

using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Observability;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed class CorrectionPropagationRunStoreActivity(
    ICorrectionPropagationActivityCatalog activityCatalog,
    ICorrectionPropagationCommandWriter writer,
    IChatBotMetrics? metrics = null,
    IAuditWriter? audit = null,
    IMemoriesCaseResolver? caseResolver = null,
    ISystemClock? clock = null)
    : WorkflowActivity<CorrectionPropagationStoreActivityInput, CorrectionPropagationActivityResult>
{
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    public override async Task<CorrectionPropagationActivityResult> RunAsync(
        WorkflowActivityContext context,
        CorrectionPropagationStoreActivityInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Request);
        CorrectionPropagationRequest request = input.Request;
        if (request.ImpactManifest is not null)
        {
            return await RunManifestItemAsync(input).ConfigureAwait(false);
        }

        CorrectionPropagationActivityResult result;

        // Old workflow histories can replay recorded results, but a fresh vector mutation
        // requires a frozen item and its authenticated owner.
        if (!activityCatalog.TryGet(input.StoreKey, out ICorrectionPropagationStoreActivity? storeActivity) ||
            storeActivity is VectorReindexCorrectionPropagationStoreActivity)
        {
            result = new CorrectionPropagationActivityResult(
                input.StoreKey,
                "failed",
                CorrectionPropagationWorkflowFailureCodes.StoreUnavailable,
                input.StartedAtUtc);
        }
        else
        {
            CorrectionPropagationActivityRequest activityRequest = new(
                request.TenantId,
                request.AssociationId,
                request.IntakeId,
                request.CorrectionId,
                request.WorkflowInstanceId,
                input.StoreKey,
                request.SourceVersion,
                request.PriorProjectId,
                request.CorrectedProjectId,
                request.CorrectedCaseId,
                input.StartedAtUtc,
                request.CorrelationId,
                input.RemoteOperationId);
            result = await storeActivity
                .InvalidateAndRebuildAsync(activityRequest, CancellationToken.None)
                .ConfigureAwait(false);
        }

        if (!result.IsPending)
        {
            await writer.SubmitAsync(
                request,
                nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated),
                new AcknowledgeMailboxAssociationCorrectionStoreInvalidated(
                    request.AssociationId,
                    request.CorrectionId,
                    request.WorkflowInstanceId,
                    input.StoreKey,
                    request.SourceVersion,
                    request.PriorProjectId,
                    request.CorrectedProjectId,
                    input.StartedAtUtc,
                    result.CompletedAtUtc,
                    result.Outcome,
                    result.FailureReasonCode,
                    "metadata_only",
                    "collaboration_input",
                    DaprCorrectionPropagationCoordinator.SchemaVersion),
                CancellationToken.None)
                .ConfigureAwait(false);

            _metrics.RecordWorkflowLifecycle(
                request.TenantId,
                result.IsSuccessful ? "store-completed" : CorrectionPropagationWorkflowStatuses.Failed,
                result.FailureReasonCode ?? CorrectionPropagationWorkflowFailureCodes.None);
        }

        return result;
    }

    private async Task<CorrectionPropagationActivityResult> RunManifestItemAsync(CorrectionPropagationStoreActivityInput input)
    {
        CorrectionPropagationRequest request = input.Request;
        GovernedOperationState state = await request.ReadCurrentAsync(writer).ConfigureAwait(false);
        var manifest = state.CorrectionImpactManifest!;
        var item = manifest.Items.SingleOrDefault(candidate => candidate.StoreKey == input.StoreKey);
        if (item is null || input.StartedAtUtc < manifest.StartedAtUtc || input.Attempt < 1)
        {
            throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }

        string attemptId = AssociationRoutingAudit.Digest(new { manifest.InventoryDigest, item.ItemId, input.Attempt });
        if (Receipt(state, item, attemptId) is { } priorReceipt) { return priorReceipt; }
        if (state.CorrectionPropagationStores.TryGetValue(item.StoreKey, out var previous) &&
            previous.CompletedAtUtc > input.StartedAtUtc)
        {
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.Unconfirmed, input.StartedAtUtc);
        }
        if (state.CorrectionIncident is null && CorrectionPropagationSlo.IsBreached(manifest.EstimatedCompletionAtUtc,
            clock?.UtcNow ?? input.StartedAtUtc))
        {
            // A timer may have expired while the worker was offline. Record the P2 before any late work.
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.SloExceeded, input.StartedAtUtc);
        }

        long revision = state.LastAppliedSourceVersion;
        CorrectionPropagationRetryProfile profile = request.ResolveRetryProfile();
        AuditEnvelope envelope = new(request.TenantId, CorrectionImpactManifest.Coordinator, "system",
            nameof(CorrectionPropagationRunStoreActivity), request.AssociationId, "dispatch", "correction_propagation_attempt",
            request.CorrelationId, input.StartedAtUtc, request.PolicySnapshotVersion ?? "chatbot.gateway.policy-snapshot.v1",
            [$"operation:{manifest.OperationId}", $"correction:{manifest.CorrectionId}", $"item:{item.ItemId}",
                $"expected-revision:{revision}", $"attempt:{input.Attempt}", $"retry-profile:{profile.Version}"],
            attemptId, "Propagating", CoarseUserFacingRedactionStage.MetadataOnlyDecision, "dispatch",
            AuditCommitPhase.PreCommit, "chatbot.audit-envelope.v1", null, "worker");
        if (audit is null || !(await audit.RecordPreCommitAsync(envelope, CancellationToken.None).ConfigureAwait(false)).Succeeded)
        {
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.AuditUnavailable, input.StartedAtUtc);
        }

        CorrectionPropagationActivityResult response;
        using CancellationTokenSource lease = new(profile.ActivityLeaseDuration);
        try
        {
            response = await DispatchOwnerAsync(input, item, revision, attemptId, state.CorrectionIncident?.IncidentId, lease.Token)
                .AsTask().WaitAsync(lease.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lease.IsCancellationRequested)
        {
            // Bounded activity lease expired before the owner confirmed its effect.
            response = new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.LeaseExpired, input.StartedAtUtc);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            // An owner timeout or poison response cannot abandon the independent remaining items.
            response = new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, input.StartedAtUtc);
        }

        // Even a successful owner call or timeout may have raced an append. Only the authoritative
        // fold can establish a receipt. A coordinator cannot submit any positive outcome.
        state = await request.ReadCurrentAsync(writer).ConfigureAwait(false);
        if (Receipt(state, item, attemptId) is { } committed) { return committed; }
        var observed = clock?.UtcNow ?? input.StartedAtUtc;
        DateTimeOffset completed = observed < input.StartedAtUtc ? input.StartedAtUtc : observed;
        if (state.CorrectionIncident is null && CorrectionPropagationSlo.IsBreached(manifest.EstimatedCompletionAtUtc, completed))
        {
            // Dispatch or the confirmation read can cross the deadline. The coordinator must
            // yield to the incident before it appends a late failure or requests another poll.
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.SloExceeded, completed);
        }
        if (response.StoreKey == input.StoreKey && response.IsPending &&
            response.RemoteOperationId is { } remote && AuditMetadata.IsSafeStableIdentifier(remote) && !remote.Contains('@') &&
            (input.RemoteOperationId is null || input.RemoteOperationId == remote))
        {
            return new(input.StoreKey, "awaiting-completion", null, input.StartedAtUtc, remote);
        }
        if (state.LastAppliedSourceVersion != revision)
        {
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.Unconfirmed, input.StartedAtUtc);
        }

        string reason = response.StoreKey == input.StoreKey && response.Outcome == "failed"
            ? (CorrectionImpactProof.ValidReason(response.FailureReasonCode) &&
                (profile.IsRetryable(response.FailureReasonCode) || profile.IsTerminal(response.FailureReasonCode))
                    ? response.FailureReasonCode!
                    : CorrectionPropagationWorkflowFailureCodes.PermanentFailure)
            : CorrectionPropagationWorkflowFailureCodes.Unconfirmed;
        AcknowledgeMailboxAssociationCorrectionStoreInvalidated failure = new(
            request.AssociationId, request.CorrectionId, request.WorkflowInstanceId, item.StoreKey,
            request.SourceVersion, request.PriorProjectId, request.CorrectedProjectId, input.StartedAtUtc,
            completed, "failed", reason, "metadata_only", "collaboration_input",
            DaprCorrectionPropagationCoordinator.SchemaVersion);
        CorrectionImpactProof proof = new(item.ItemId, manifest.OperationId, revision, item.SourceVersion, item.SourceVersion,
            CorrectionImpactManifest.Coordinator, attemptId, string.Empty) { ObservedAtUtc = completed };
        var recorded = await proof.RecordAsync(audit, manifest, failure, CancellationToken.None).ConfigureAwait(false);
        if (recorded is null)
        {
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.AuditUnavailable, completed);
        }
        await writer.SubmitAsync(request, nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated),
            failure with { ImpactProof = recorded }, CancellationToken.None).ConfigureAwait(false);
        state = await request.WaitForCommitAsync(writer, current => Receipt(current, item, attemptId) is not null).ConfigureAwait(false);
        return Receipt(state, item, attemptId)
            ?? new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.Unconfirmed, input.StartedAtUtc);
    }

    private static CorrectionPropagationActivityResult? Receipt(
        GovernedOperationState state, CorrectionImpactItem item, string attemptId)
    {
        if (state.CorrectionPropagationStores.TryGetValue(item.StoreKey, out var receipt) && receipt.IsSuccessful &&
            receipt.ImpactProof is { } proof && proof.ActorId == item.ActorId && proof.ItemId == item.ItemId)
        {
            return new(item.StoreKey, "success", null, receipt.CompletedAtUtc, Confirmed: true);
        }

        var failure = state.CorrectionAttempts.FirstOrDefault(entry => entry.StoreKey == item.StoreKey &&
            entry.Outcome == "failed" && entry.ImpactProof?.EvidenceDigest == attemptId);
        return failure is null ? null : new(item.StoreKey, "failed", failure.FailureReasonCode, failure.CompletedAtUtc);
    }

    private async ValueTask<CorrectionPropagationActivityResult> DispatchOwnerAsync(CorrectionPropagationStoreActivityInput input,
        CorrectionImpactItem item, long revision, string attemptId, string? incidentId, CancellationToken cancellationToken)
    {
        if (!activityCatalog.TryGet(item, out var owner))
        {
            return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, input.StartedAtUtc);
        }

        var request = input.Request;
        string caseId = string.Empty;
        if (item.Kind == CorrectionPropagationStoreKeys.VectorReindex)
        {
            if (caseResolver is not null)
            {
                caseId = await caseResolver.ResolveCaseIdAsync(request.TenantId, request.CorrectedProjectId,
                    request.CorrelationId, cancellationToken).ConfigureAwait(false);
            }
            if (string.IsNullOrWhiteSpace(caseId))
            {
                return new(input.StoreKey, "failed", CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, input.StartedAtUtc);
            }
        }

        return await owner.InvalidateAndRebuildAsync(new(request.TenantId, request.AssociationId, request.IntakeId,
            request.CorrectionId, request.WorkflowInstanceId, input.StoreKey, request.SourceVersion,
            request.PriorProjectId, request.CorrectedProjectId, caseId, input.StartedAtUtc,
            request.CorrelationId, input.RemoteOperationId, item, request.OperationId, revision, attemptId,
            request.StartedAtUtc, incidentId), cancellationToken).ConfigureAwait(false);
    }
}
