using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Receipt bound to an authenticated delivery and an exact correction stream head.</summary>
/// <param name="ItemId">Immutable manifest membership identity.</param>
/// <param name="OperationId">Original correction operation.</param>
/// <param name="ExpectedRevision">Stream head consumed by the attempt.</param>
/// <param name="OldSourceVersion">Affected resource version.</param>
/// <param name="NewSourceVersion">Resulting version, unchanged for a failure or disposition.</param>
/// <param name="ActorId">Authenticated actor who submitted this outcome.</param>
/// <param name="EvidenceDigest">Digest of the owner's outcome evidence.</param>
/// <param name="AuditDigest">Digest of the participating audit evidence.</param>
public sealed record CorrectionImpactProof(string ItemId, string OperationId, long ExpectedRevision,
    long OldSourceVersion, long NewSourceVersion, string ActorId, string EvidenceDigest, string AuditDigest)
{
    /// <summary>UTC admission time observed by the trusted receiver, independent of the owner's completion clock.</summary>
    public DateTimeOffset ObservedAtUtc { get; init; }

    /// <summary>Records the bound precommit outcome before a trusted submitter can carry it to admission.</summary>
    internal async ValueTask<CorrectionImpactProof?> RecordAsync(IAuditWriter writer, CorrectionImpactManifest manifest,
        AcknowledgeMailboxAssociationCorrectionStoreInvalidated delivery, CancellationToken token)
    {
        DateTimeOffset started = delivery.StartedAtUtc.ToUniversalTime();
        DateTimeOffset completed = delivery.CompletedAtUtc.ToUniversalTime();
        if (delivery.ImpactProof is not null || !string.IsNullOrEmpty(AuditDigest) ||
            ObservedAtUtc.Offset != TimeSpan.Zero || !AssociationDecisionAudit.Digest(EvidenceDigest) ||
            ObservedAtUtc < completed ||
            manifest.Items.SingleOrDefault(item => item.StoreKey == delivery.StoreKey) is not { } member ||
            member.ItemId != ItemId || OperationId != manifest.OperationId || member.SourceVersion != OldSourceVersion ||
            !(ActorId == member.ActorId || ActorId == CorrectionImpactManifest.Coordinator && delivery.Outcome == "failed"))
        {
            return null;
        }
        var envelope = OutcomeAudit(manifest.TenantId, manifest.AssociationId, manifest.CorrelationId,
            manifest.InventoryDigest, started, completed, delivery.Outcome, delivery.FailureReasonCode);
        var recorded = await writer.RecordPreCommitAsync(envelope, token).ConfigureAwait(false);
        return recorded.Succeeded ? this with { AuditDigest = AssociationRoutingAudit.Digest(envelope) } : null;
    }

    /// <summary>Builds the canonical pre-commit P2 delay audit envelope shared by delay submission, state fold, and projection.</summary>
    internal static AuditEnvelope DelayAudit(
        string tenantId,
        string associationId,
        string correctionId,
        string incidentId,
        string reasonCode,
        string correlationId,
        DateTimeOffset delayedAtUtc)
    {
        AuditEnvelope envelope = AuditEnvelopeFactory.CorrectionPropagationDelayed(
            tenantId,
            associationId,
            correctionId,
            reasonCode,
            Lifecycle.Workflows.DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole,
            Lifecycle.Workflows.DaprCorrectionPropagationCoordinator.DelayedNextSafeAction,
            correlationId,
            delayedAtUtc);
        return envelope with
        {
            IdempotencyKey = incidentId,
            SourceEvidenceRefs = [.. envelope.SourceEvidenceRefs, $"correction-incident:{incidentId}"],
        };
    }

    /// <summary>Computes the canonical digest binding a manifest P2 delay event to its pre-commit audit envelope.</summary>
    internal static string DelayAuditDigest(
        string tenantId,
        string associationId,
        string correctionId,
        string incidentId,
        string reasonCode,
        string correlationId,
        DateTimeOffset delayedAtUtc)
        => AssociationRoutingAudit.Digest(DelayAudit(
            tenantId, associationId, correctionId, incidentId, reasonCode, correlationId, delayedAtUtc));

    // Only the signed admission path establishes trust. The pure fold and projection reconstruct
    // this same precommit envelope from the frozen facts to detect substitution on delivery.
    private AuditEnvelope OutcomeAudit(string tenant, string association, string correlation, string manifestDigest,
        DateTimeOffset started, DateTimeOffset completed, string outcome, string? failureReason)
    {
        string binding = AssociationRoutingAudit.Digest(new
        {
            manifestDigest, ItemId, OperationId, ActorId, ExpectedRevision, OldSourceVersion, NewSourceVersion,
            EvidenceDigest, started, completed, ObservedAtUtc, outcome, failureReason,
        });
        return new(tenant, ActorId, ActorId == CorrectionImpactManifest.Coordinator ? "system" : "service",
            nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated), association, "allow",
            failureReason ?? "correction_owner_outcome", correlation, ObservedAtUtc, "chatbot.gateway.policy-snapshot.v1",
            [$"operation:{OperationId}", $"item:{ItemId}", $"manifest:{manifestDigest}", $"outcome:{binding}",
                $"evidence:{EvidenceDigest}", FormattableString.Invariant($"expected-revision:{ExpectedRevision}"),
                FormattableString.Invariant($"old-version:{OldSourceVersion}"), FormattableString.Invariant($"new-version:{NewSourceVersion}")],
            binding, "Propagating", CoarseUserFacingRedactionStage.MetadataOnlyDecision, outcome,
            AuditCommitPhase.PreCommit, "chatbot.audit-envelope.v1", null, "worker");
    }

    /// <summary>Validates an outcome against the safe subset of frozen facts retained in a projection.</summary>
    internal bool Matches(string itemId, string operationId, long expectedRevision, long oldSourceVersion,
        long correctionSourceVersion, string requiredOutcome, string outcome, string? failureReasonCode,
        string actorDigest, string kind, string tenant, string association, string correlation,
        string manifestDigest, DateTimeOffset started, DateTimeOffset completed)
    {
        if (ItemId != itemId || OperationId != operationId || ExpectedRevision != expectedRevision ||
            expectedRevision <= correctionSourceVersion || OldSourceVersion != oldSourceVersion ||
            ObservedAtUtc.Offset != TimeSpan.Zero || ObservedAtUtc < completed ||
            !AssociationDecisionAudit.Digest(EvidenceDigest) || !AssociationDecisionAudit.Digest(AuditDigest) ||
            AuditDigest != AssociationRoutingAudit.Digest(OutcomeAudit(tenant, association, correlation, manifestDigest,
                started, completed, outcome, failureReasonCode)))
        {
            return false;
        }
        bool owner = actorDigest == AssociationRoutingAudit.Digest(ActorId);
        if (outcome == "failed")
        {
            return (owner || ActorId == CorrectionImpactManifest.Coordinator) && NewSourceVersion == OldSourceVersion &&
                ValidReason(failureReasonCode);
        }
        return owner && failureReasonCode is null && requiredOutcome switch
        {
            "disposition" => NewSourceVersion == OldSourceVersion &&
                outcome is "contained" or "compensation-required" or "cannot-repair",
            "repair" => outcome == "success" && NewSourceVersion > OldSourceVersion,
            "rebuild" => outcome == "success" && NewSourceVersion > OldSourceVersion &&
                (kind is "conversation-index" or "folder-index" || NewSourceVersion == correctionSourceVersion),
            _ => false,
        };
    }

    /// <summary>Only bounded metadata can appear on failures and incident records.</summary>
    internal static bool ValidReason(string? reason)
        => reason is { Length: <= 100 } && Audit.AuditMetadata.IsSafeStableIdentifier(reason) && !reason.Contains('@');
}
