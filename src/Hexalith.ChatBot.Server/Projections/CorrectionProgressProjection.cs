using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;

using Coordinator = Hexalith.ChatBot.Server.Lifecycle.Workflows.DaprCorrectionPropagationCoordinator;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Folds committed correction facts without retaining private owner resource or actor identities.</summary>
/// <param name="Progress">Metadata available to authorized routing readers.</param>
/// <param name="ManifestDigest">Identifies the frozen generation across sparse deliveries.</param>
/// <param name="IncidentId">Expected incident reference for this correction.</param>
/// <param name="ActorDigests">Authority bindings in the same immutable order as the items and store keys.</param>
/// <param name="AttemptAuditDigests">Used receipt references, preventing reuse across retries or obligations.</param>
/// <param name="StartRevision">Workflow binding revision, which may follow a delay.</param>
/// <param name="EventDigest">Identifies the last transition independently of an annotation cursor.</param>
/// <param name="AttemptEvidence">Per-item evidence fingerprints already used by committed attempts.</param>
/// <param name="LastObservedAtUtc">Latest trusted receipt observation, including earlier failed attempts.</param>
internal sealed record CorrectionProgressProjection(
    AssociationCorrectionProgress Progress,
    string ManifestDigest,
    string IncidentId,
    IReadOnlyList<string> ActorDigests,
    IReadOnlyList<string> AttemptAuditDigests,
    IReadOnlyList<string> AttemptEvidence,
    long? StartRevision = null,
    string? EventDigest = null,
    DateTimeOffset? LastObservedAtUtc = null)
{
    /// <summary>Copies only the validated facts needed for progress and subsequent receipt checks.</summary>
    internal static CorrectionProgressProjection Freeze(CorrectionImpactManifest manifest)
        => new(new(manifest.SourceVersion, manifest.StartedAtUtc,
            [.. manifest.Items.Select(item => new AssociationCorrectionItem(
                item.ItemId, item.Kind, item.Owner, item.SourceVersion, item.RequiredOutcome, "outstanding", []))], []),
            manifest.InventoryDigest, manifest.IncidentId,
            [.. manifest.Items.Select(item => AssociationRoutingAudit.Digest(item.ActorId))], [], []);

    /// <summary>Checks one transition against the preceding view and derives all counters from frozen membership.</summary>
    internal AssociationNotification? Advance(AssociationCandidateView prior, PublishedAssociationEvent body, AssociationNotification delivery)
    {
        if (body.PayloadAssociationId != prior.AssociationId || body.PayloadSourceVersion != Progress.SourceVersion ||
            body.CorrelationId != prior.CorrelationId || body.SchemaVersion != Coordinator.SchemaVersion ||
            prior.OperationId is null || prior.RequiredStoreKeys is not { } keys || keys.Count != Progress.Items.Count ||
            ActorDigests.Count != keys.Count || prior.PropagationEstimatedCompletionAtUtc is not { } estimate ||
            body.ImpactManifest is not null || body.RoutingAudit is not null || body.DecisionAudit is not null ||
            delivery.PropagationEventDigest is null)
        {
            return null;
        }

        // Extend the historical transition identity only for manifest-bearing generations.
        string eventDigest = AssociationRoutingAudit.Digest(new
        {
            ManifestDigest, delivery.PropagationEventDigest, body.ImpactProof, body.IncidentId, body.Severity,
            body.DelayAuditDigest, body.RequiredStoreKeys, body.CompletedStoreKeys, body.ResponsibleOwnerRole,
            body.SafeNextAction, body.PropagationEstimatedCompletionAtUtc, body.DownstreamImpactStatus,
        });
        CorrectionProgressProjection? next;
        if (body.SequenceNumber == prior.ProjectSourceVersion)
        {
            // The durable association write may have succeeded before either Project write.
            if (eventDigest != EventDigest) { return null; }
            next = this;
        }
        else
        {
            if (body.SequenceNumber - 1 != prior.SourceVersion || Progress.CompletedAtUtc is not null) { return null; }
            next = Fold(body, keys, prior.OperationId, estimate);
            if (next is null) { return null; }
            next = next with { EventDigest = eventDigest };
        }

        var progress = next.Progress;
        bool complete = progress.CompletedAtUtc is not null;
        bool delayed = !complete && progress.Incidents.Count > 0;
        string status = complete ? CorrectionPropagationStatuses.Complete :
            delayed ? CorrectionPropagationStatuses.Delayed : CorrectionPropagationStatuses.Correcting;
        string[] completed = [.. keys.Where((_, index) => !Outstanding(progress.Items[index]))];
        return delivery with
        {
            CorrectionProgress = next,
            PropagationEventDigest = eventDigest,
            LifecycleState = complete ? LifecycleState.Corrected : delayed ? LifecycleState.CorrectionDelayed : LifecycleState.Correcting,
            DownstreamImpactStatus = status,
            PropagationStatus = status,
            IsCorrectedContextStale = !complete,
            ResponsibleOwnerRole = complete ? null : Coordinator.ResponsibleOwnerRole,
            SafeNextAction = complete ? null : delayed ? Coordinator.DelayedNextSafeAction : Coordinator.PendingNextSafeAction,
            RequiredStoreKeys = keys,
            CompletedStoreKeys = completed,
            FailedStoreKeys = [.. keys.Where((_, index) => progress.Items[index].State == "failed")],
            PropagationProgressNumerator = completed.Length,
            PropagationProgressDenominator = keys.Count,
            PropagationStartedAtUtc = progress.StartedAtUtc,
            PropagationCompletedAtUtc = progress.CompletedAtUtc,
            PropagationEstimatedCompletionAtUtc = estimate,
            OperationId = prior.OperationId,
        };
    }

    private static bool Outstanding(AssociationCorrectionItem item) => item.State is "outstanding" or "failed";

    private CorrectionProgressProjection? Fold(PublishedAssociationEvent body, IReadOnlyList<string> keys,
        string operation, DateTimeOffset estimate)
    {
        if (body.EventTypeName == AssociationProjectionTranslator.CorrectionPropagationStartedEventType)
        {
            return StartRevision is null && body.RequiredStoreKeys?.SequenceEqual(keys, StringComparer.Ordinal) == true &&
                body.PropagationStartedAtUtc == Progress.StartedAtUtc && body.PropagationEstimatedCompletionAtUtc == estimate &&
                body.ResponsibleOwnerRole == Coordinator.ResponsibleOwnerRole && body.SafeNextAction == Coordinator.PendingNextSafeAction
                ? this with { StartRevision = body.SequenceNumber } : null;
        }

        if (body.EventTypeName == AssociationProjectionTranslator.CorrectionPropagationDelayedEventType)
        {
            if (Progress.Incidents.Count != 0 || !Progress.Items.Any(Outstanding) ||
                body.DelayedAtUtc is not { } delayed || delayed.Offset != TimeSpan.Zero ||
                !CorrectionPropagationSlo.IsBreached(estimate, delayed) || body.IncidentId != IncidentId ||
                body.Severity != "P2" || !CorrectionImpactProof.ValidReason(body.DelayReasonCode) ||
                !AssociationDecisionAudit.Digest(body.DelayAuditDigest) ||
                string.IsNullOrWhiteSpace(body.TenantId) || string.IsNullOrWhiteSpace(body.PayloadAssociationId) ||
                string.IsNullOrWhiteSpace(body.CorrectionId) || string.IsNullOrWhiteSpace(body.CorrelationId) ||
                body.DelayAuditDigest != CorrectionImpactProof.DelayAuditDigest(
                    body.TenantId, body.PayloadAssociationId, body.CorrectionId, IncidentId,
                    body.DelayReasonCode!, body.CorrelationId, delayed) ||
                body.ResponsibleOwnerRole != Coordinator.ResponsibleOwnerRole || body.SafeNextAction != Coordinator.DelayedNextSafeAction)
            {
                return null;
            }
            AssociationCorrectionIncident incident = new(IncidentId, body.Severity, body.SequenceNumber, delayed,
                body.ResponsibleOwnerRole, body.SafeNextAction);
            return this with { Progress = Progress with { Incidents = [incident] } };
        }

        if (StartRevision is null) { return null; }
        if (body.EventTypeName == AssociationProjectionTranslator.CorrectionPropagationCompletedEventType)
        {
            // A list of keys alone cannot manufacture outcomes or release context.
            return body.DownstreamImpactStatus == CorrectionPropagationStatuses.Complete &&
                body.PropagationCompletedAtUtc is { } time && time >= Progress.StartedAtUtc && time >= LastObservedAtUtc &&
                body.CompletedStoreKeys is { } done && done.Count == keys.Count && keys.ToHashSet(StringComparer.Ordinal).SetEquals(done) &&
                Progress.Incidents.All(incident => incident.DelayedAtUtc <= time) &&
                Progress.Items.All(item => !Outstanding(item) && item.Attempts.Count > 0 && item.Attempts[^1].CompletedAtUtc <= time) &&
                Progress.Items.Any(item => item.Attempts[^1].Revision == body.SequenceNumber - 1)
                ? this with { Progress = Progress with { CompletedAtUtc = time } } : null;
        }

        if (body.EventTypeName != AssociationProjectionTranslator.CorrectionStoreInvalidatedEventType ||
            body.ImpactProof is not { } proof || body.StoreOutcome is not { } outcome ||
            body.PropagationStartedAtUtc is not { } started || started < Progress.StartedAtUtc ||
            body.PropagationCompletedAtUtc is not { } completed || completed < started ||
            (Progress.Incidents.Count == 0 ? CorrectionPropagationSlo.IsBreached(estimate, proof.ObservedAtUtc)
                : proof.ObservedAtUtc < Progress.Incidents[0].DelayedAtUtc) ||
            AttemptAuditDigests.Contains(proof.AuditDigest, StringComparer.Ordinal) ||
            AttemptEvidence is null || AttemptEvidence.Contains($"{proof.ItemId}:{proof.EvidenceDigest}", StringComparer.Ordinal))
        {
            return null;
        }

        int index = 0;
        while (index < keys.Count && keys[index] != body.StoreKey) { index++; }
        if (index == keys.Count) { return null; }
        var item = Progress.Items[index];
        if (!Outstanding(item) || item.Attempts.Count > 0 && started < item.Attempts[^1].CompletedAtUtc ||
            !proof.Matches(item.ItemId, operation, body.SequenceNumber - 1, item.SourceVersion,
            Progress.SourceVersion, item.RequiredOutcome, outcome, body.FailureReasonCode, ActorDigests[index], item.Kind,
            body.TenantId!, body.PayloadAssociationId!, body.CorrelationId!, ManifestDigest, started, completed))
        {
            return null;
        }

        AssociationCorrectionAttempt attempt = new(body.SequenceNumber, started, completed, proof.OldSourceVersion, proof.NewSourceVersion, outcome);
        var items = Progress.Items.ToArray();
        items[index] = item with { State = outcome, Attempts = [.. item.Attempts, attempt] };
        return this with
        {
            Progress = Progress with { Items = items },
            AttemptAuditDigests = [.. AttemptAuditDigests, proof.AuditDigest],
            AttemptEvidence = [.. AttemptEvidence, $"{proof.ItemId}:{proof.EvidenceDigest}"],
            LastObservedAtUtc = LastObservedAtUtc > proof.ObservedAtUtc ? LastObservedAtUtc : proof.ObservedAtUtc,
        };
    }
}
