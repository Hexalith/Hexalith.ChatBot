using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed class AssociationProjectionHandler
{
    private readonly IAssociationProjectionStore _store;
    private readonly ISystemClock _clock;
    private readonly IProjectConversationProjectionStore? _conversationStore;
    private readonly IAttachmentCaptureCoordinator? _attachmentCaptureCoordinator;
    private readonly IAiActionProposalInvalidationCoordinator? _aiActionProposalInvalidationCoordinator;
    private readonly ICorrectionLearnedSignalStore? _learnedSignalStore;
    private readonly OperationStatusWorkflowStatusSink? _workflowStatus;

    public AssociationProjectionHandler(
        IAssociationProjectionStore store,
        ISystemClock clock,
        IProjectConversationProjectionStore? conversationStore = null,
        IAttachmentCaptureCoordinator? attachmentCaptureCoordinator = null,
        IAiActionProposalInvalidationCoordinator? aiActionProposalInvalidationCoordinator = null,
        ICorrectionLearnedSignalStore? learnedSignalStore = null,
        IOperationStatusStore? operationStatus = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _conversationStore = conversationStore;
        _attachmentCaptureCoordinator = attachmentCaptureCoordinator;
        _aiActionProposalInvalidationCoordinator = aiActionProposalInvalidationCoordinator;
        _learnedSignalStore = learnedSignalStore;
        _workflowStatus = operationStatus is null ? null : new(operationStatus, clock);
    }

    public enum ProjectionOutcome
    {
        Applied,
        Ignored,
    }

    /// <summary>Creates a request-local fold so SDK replay can reconstruct earlier correction generations.</summary>
    internal AssociationProjectionHandler CreateReplay() => new(new InMemoryAssociationProjectionStore(), _clock);

    /// <summary>Keeps the local correction cursor aligned after the durable handler validates a note.</summary>
    internal async Task AdvanceReplayAnnotationAsync(PublishedAssociationEvent note, CancellationToken token)
    {
        var prior = await _store.GetAsync(note.TenantId!, note.AggregateId!, token).ConfigureAwait(false);
        if (prior?.CorrectionProgress is not null && prior.SourceVersion == note.SequenceNumber - 1 &&
            prior.IntakeId == note.IntakeId && prior.DecisionEvidenceFingerprint == note.DecisionAudit?.CaptureDigest)
        {
            await _store.SaveAsync(prior with { SourceVersion = note.SequenceNumber }, token).ConfigureAwait(false);
        }
    }

    /// <summary>Advances the revision of an existing decision without producing another queue or Project item.</summary>
    internal async Task<bool> ApplyAnnotationAsync(PublishedAssociationEvent note, CancellationToken cancellationToken)
    {
        if (note.EventTypeName != AssociationProjectionTranslator.AnnotationEventType ||
            note.Domain != ChatBotEventStore.DomainName || note.TenantId is not { } tenant ||
            note.AggregateId is not { } association || association != note.PayloadAssociationId ||
            note.SequenceNumber < 2 || note.PayloadSourceVersion != note.SequenceNumber ||
            note.DecisionAudit is not { ActorType: "human", Origin: "ui" } proof ||
            !AssociationDecisionAudit.Digest(proof.CaptureDigest) ||
            !ChatBotOperationId.TryParse(proof.EnvelopeId, out var delivery) || delivery.Value != proof.EnvelopeId ||
            note.EnvelopeId is not { } target || !ChatBotOperationId.TryParse(target, out var link) || link.Value != target ||
            !AuditMetadata.IsSafeStableIdentifier(note.NoteReference) ||
            proof.NoteReference != note.NoteReference || proof.ActorId != note.ActorId ||
            proof.CheckedAt != note.AnnotatedAt || proof.CheckedAt >= proof.ExpiresAt ||
            proof.CorrelationId != note.CorrelationId ||
            proof.DecisionSlotId != AssociationDecisionSlot.ForRound(association, proof.ExpectedRevision))
        {
            return false;
        }

        bool inline = proof.EnvelopeId == target;
        if (inline ? proof.ExpectedRevision != note.SequenceNumber - 2 || proof.NoteReference != $"annotation:{target}"
            : proof.ExpectedRevision != note.SequenceNumber - 1 || proof.NextAction != "view-history")
        {
            return false;
        }

        var prior = await _store.GetAsync(tenant, association, cancellationToken).ConfigureAwait(false);
        if (prior is not null && (prior.IntakeId != note.IntakeId || prior.RetentionClass != note.RetentionClass ||
            prior.RedactionState != note.RedactionState ||
            prior.DecisionEvidenceFingerprint is { } digest && digest != proof.CaptureDigest))
        {
            return false;
        }
        // A later disposition can arrive first. Its cursor alone does not establish that the
        // earlier envelope has been folded. Leave coverage open and request redelivery.
        if (prior is null || note.SequenceNumber - 1 > prior.SourceVersion)
        {
            throw new InvalidOperationException("Association decision projection is pending.");
        }

        if (inline && prior.SourceVersion < note.SequenceNumber && (prior.DecisionEnvelopeId != target ||
            prior.DecisionActorId != proof.ActorId || prior.DecidedAt != proof.CheckedAt || prior.CorrelationId != note.CorrelationId))
        {
            return false;
        }
        if (prior.DecisionEnvelopeId != target && prior.DecisionEnvelopeIds?.Contains(target) != true)
        {
            throw new InvalidOperationException("Association decision envelope is pending.");
        }
        if (prior.DecisionEvidenceFingerprint is null)
        {
            return false;
        }
        if (prior.SourceVersion < note.SequenceNumber)
        {
            await _store.SaveAsync(prior with { SourceVersion = note.SequenceNumber }, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>Restores scoring and correction evidence omitted by workflow progress events.</summary>
    internal async Task<AssociationNotification?> TranslateAsync(
        PublishedAssociationEvent published,
        bool requireConsecutive,
        CancellationToken cancellationToken,
        AssociationProjectionHandler? fallback = null)
    {
        if (published.EventTypeName == AssociationProjectionTranslator.AnnotationEventType)
        {
            _ = await (fallback ?? this).ApplyAnnotationAsync(published, cancellationToken).ConfigureAwait(false);
            return null;
        }

        AssociationNotification? complete = AssociationProjectionTranslator.TryCreateNotification(published);
        if (!AssociationProjectionTranslator.IsPropagationEvent(published.EventTypeName))
        {
            return complete;
        }

        if (published.Domain != ChatBotEventStore.DomainName || published.SequenceNumber <= 0
            || string.IsNullOrWhiteSpace(published.TenantId) || string.IsNullOrWhiteSpace(published.AggregateId)
            || string.IsNullOrWhiteSpace(published.IntakeId))
        {
            return null;
        }

        AssociationCandidateView? existing = await _store.GetAsync(published.TenantId, published.AggregateId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null && fallback is not null)
        {
            existing = await fallback._store.GetAsync(published.TenantId, published.AggregateId, cancellationToken)
                .ConfigureAwait(false);
            if (existing?.CorrectionProgress is not null)
            {
                // A request starting mid-correction can contain a note between receipts.
                // Carry the complete verified predecessor into the request-local fold.
                await _store.SaveAsync(existing, cancellationToken).ConfigureAwait(false);
            }
        }

        // A self-contained historical event can be projected alone. A flattened set of
        // scores or store keys must never bypass the frozen membership of a newer correction.
        if (existing?.CorrectionProgress is null)
        {
            if (published.ImpactProof is not null || published.IncidentId is not null || published.ImpactManifest is not null ||
                published.SchemaVersion == DaprCorrectionPropagationCoordinator.SchemaVersion &&
                published.PayloadSourceVersion is > 0 && (existing?.CorrectionId is null || existing.CorrectionId != published.CorrectionId))
            {
                if (existing is null || published.SequenceNumber - existing.SourceVersion > 1)
                {
                    throw new InvalidOperationException("The correction manifest projection is pending.");
                }
                return null;
            }
            if (complete is not null || !AssociationProjectionTranslator.IsSparsePropagation(published)) { return complete; }
        }

        if (string.IsNullOrWhiteSpace(published.CorrectionId) || string.IsNullOrWhiteSpace(published.WorkflowInstanceId))
        {
            return null;
        }
        if (existing is null || (requireConsecutive || existing.CorrectionProgress is not null) &&
            published.SequenceNumber - existing.SourceVersion > 1)
        {
            // A retry can see the prerequisite revision after the subscription or SDK projects it.
            throw new InvalidOperationException("The association correction projection has not reached the preceding revision.");
        }

        if (published.SourceMailboxId is null || published.SourceConversationId is null ||
            existing.CorrectionProgress is not null && published.SourceThreadId != existing.SourceThreadId ||
            published.RetentionClass is null || published.RedactionState is null ||
            !existing.IsCompatibleSource(published.TenantId, published.AggregateId, published.IntakeId,
                published.SourceMailboxId, published.SourceConversationId, published.SourceThreadId ?? existing.SourceThreadId,
                published.RetentionClass, published.RedactionState, published.RoutingAudit?.CaptureDigest)
            || existing.PriorProjectId is null || existing.PriorProjectId != published.PriorProjectId
            || existing.CorrectedProjectId is null || existing.CorrectedProjectId != published.CorrectedProjectId
            || (existing.CorrectionId is not null && existing.CorrectionId != published.CorrectionId)
            || (existing.WorkflowInstanceId is not null && existing.WorkflowInstanceId != published.WorkflowInstanceId))
        {
            return null;
        }

        var enriched = AssociationProjectionTranslator.TryCreateNotification(published with
        {
            SourceThreadId = existing.SourceThreadId,
            ProjectId = existing.ProjectId,
            ProjectDisplayName = existing.ProjectDisplayName,
            Candidates = existing.Candidates,
            Exclusions = existing.Exclusions,
            ReasonCodes = existing.ReasonCodes,
            ConfidenceScore = existing.ConfidenceScore,
            ThresholdBand = existing.ThresholdBand,
            Outcome = existing.Outcome,
            ThresholdPolicyVersion = existing.ThresholdPolicyVersion,
            DerivationKernelVersion = existing.DerivationKernelVersion,
            DetectedAt = existing.DetectedAt,
            DecisionKind = existing.DecisionKind,
            ActorId = existing.DecisionActorId,
            ActorType = existing.DecisionActorType,
            DecidedAt = existing.DecidedAt,
            DecisionNote = existing.DecisionNote,
            DecisionNoteRedactionState = existing.DecisionNoteRedactionState,
            SurfaceOrigin = existing.SurfaceOrigin,
            PolicySnapshotVersion = existing.PolicySnapshotVersion,
            CorrectionKind = existing.CorrectionKind,
            PredecessorAssociationId = existing.PredecessorAssociationId,
            SupersedesAssociationId = existing.SupersedesAssociationId,
            SupersededByAssociationId = existing.SupersededByAssociationId,
            CorrectionRationale = null,
            CorrectionRationaleRedactionState = existing.CorrectionRationaleRedactionState,
            CorrectionActorId = existing.CorrectionActorId,
            CorrectionActorType = existing.CorrectionActorType,
            CorrectedAt = existing.CorrectedAt,
            LearnedSignalEvaluations = existing.LearnedSignalEvaluations,
            CorrectionEvidenceEnabled = existing.CorrectionEvidenceEnabled,
            EvidenceRefs = null,
            ConfidenceInputs = null,
            ExternalSender = existing.ExternalSender,
            StrictnessPolicy = existing.StrictnessPolicy,
            RoutingReason = existing.RoutingReason,
            ActiveHighThreshold = existing.ActiveHighThreshold,
            RequiredEvidenceClasses = existing.RequiredEvidenceClasses,
        });
        return enriched is not null && existing.CorrectionProgress is { } progress
            ? progress.Advance(existing, published, enriched)
            : enriched;
    }

    public Task<ProjectionOutcome> HandleAsync(
        AssociationNotification notification,
        CancellationToken cancellationToken = default)
        => HandleAsync(notification, runSideEffects: true, cancellationToken);

    /// <summary>Updates association read models and optionally runs the owner projection's side effects.</summary>
    internal async Task<ProjectionOutcome> HandleAsync(
        AssociationNotification notification,
        bool runSideEffects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        AssociationCandidateView? existing = await _store
            .GetAsync(notification.TenantId, notification.AssociationId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null && !existing.IsCompatibleSource(notification.TenantId, notification.AssociationId,
            notification.IntakeId, notification.SourceMailboxId, notification.SourceConversationId, notification.SourceThreadId,
            notification.RetentionClass, notification.RedactionState, notification.DecisionEvidenceFingerprint))
        {
            // A newer self-contained delivery can replace the head, but cannot inherit its links or progress.
            if (existing.CorrectionProgress is not null || existing.SourceVersion >= notification.SourceVersion)
            {
                return ProjectionOutcome.Ignored;
            }
            existing = null;
        }
        if (existing is not null && existing.SourceVersion == notification.SourceVersion &&
            existing.ProjectSourceVersion is { } projectVersion && projectVersion != existing.SourceVersion)
        {
            // This revision belongs to an annotation and cannot also be a Project write.
            return ProjectionOutcome.Ignored;
        }
        if (existing is not null && (existing.ProjectSourceVersion ?? existing.SourceVersion) == notification.SourceVersion &&
            (existing.SourceVersion > notification.SourceVersion ||
                existing.PropagationGeneration is not null || notification.PropagationGeneration is not null ||
                notification.PropagationStatus is null or CorrectionPropagationStatuses.Pending))
        {
            // A retry can follow a successful association save and a failed Project write. Repair only
            // from the stored view, never from a conflicting delivery at the same revision.
            if (MatchesProjectWrite(existing, notification))
            {
                if (existing.CorrectionId is not null)
                {
                    // A previous attempt may have persisted the view without finishing the readiness indexes.
                    await _store.SaveAsync(existing, cancellationToken).ConfigureAwait(false);
                }
                var repair = existing with { SourceVersion = notification.SourceVersion };
                if (repair.LifecycleState is LifecycleState.Correcting or LifecycleState.Corrected)
                {
                    repair = repair with
                    {
                        CorrectionActorId = repair.CorrectionActorId ?? repair.DecisionActorId,
                        CorrectionActorType = repair.CorrectionActorType ?? repair.DecisionActorType,
                    };
                }
                await ProjectConversationAsync(repair, runSideEffects, cancellationToken).ConfigureAwait(false);
                await ReconcileCompletionAsync(repair, cancellationToken).ConfigureAwait(false);
            }

            return ProjectionOutcome.Ignored;
        }

        if (existing is not null && existing.SourceVersion > notification.SourceVersion)
        {
            // Backfill only missing identities. Earlier rounds remain valid annotation targets,
            // but never replace the latest decision, membership, or correction progress.
            AssociationCandidateView updated = existing;
            if (existing.OperationId is null && notification.OperationId is not null)
            {
                updated = updated with { OperationId = notification.OperationId };
            }

            if (notification.DecisionEnvelopeId is { } earlier &&
                AssociationDecisionAudit.Digest(notification.DecisionEvidenceFingerprint) &&
                (existing.DecisionEvidenceFingerprint is null || existing.DecisionEvidenceFingerprint == notification.DecisionEvidenceFingerprint) &&
                existing.DecisionEnvelopeIds?.Contains(earlier) != true)
            {
                bool latestDecision = notification.DecisionKind == AssociationDecisionKind.Associate &&
                    (existing.DecisionEnvelopeRevision ?? 0) < notification.SourceVersion;
                updated = updated with
                {
                    DecisionEnvelopeIds = latestDecision ? [.. existing.DecisionEnvelopeIds ?? [], earlier]
                        : [earlier, .. existing.DecisionEnvelopeIds ?? []],
                    DecisionEnvelopeId = latestDecision ? earlier : existing.DecisionEnvelopeId,
                    DecisionSlotId = latestDecision ? notification.DecisionSlotId : existing.DecisionSlotId,
                    DecisionEnvelopeRevision = latestDecision ? notification.SourceVersion : existing.DecisionEnvelopeRevision,
                    DecisionEvidenceFingerprint = existing.DecisionEvidenceFingerprint ?? notification.DecisionEvidenceFingerprint,
                };
            }

            if (updated != existing)
            {
                await _store.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            }

            // The fan-out projection can be several events ahead of the SDK owner. Replay
            // only the two idempotent correction effects from the original audited delivery.
            // Never use a later generation's endpoints, timestamps or policy consent.
            if (runSideEffects && notification.PropagationStatus == CorrectionPropagationStatuses.Pending &&
                notification.DecisionEnvelopeId is not null && notification.CorrectionId is not null &&
                notification.DecisionEvidenceFingerprint == updated.DecisionEvidenceFingerprint &&
                updated.DecisionEnvelopeIds?.Contains(notification.DecisionEnvelopeId) == true &&
                (existing.CorrectionId != notification.CorrectionId ||
                    existing.PriorProjectId == notification.PriorProjectId && existing.CorrectedProjectId == notification.CorrectedProjectId &&
                    existing.CorrectionEvidenceEnabled == notification.CorrectionEvidenceEnabled))
            {
                var original = BuildStrippedPriorProjectView(notification) with
                {
                    ProjectId = notification.ProjectId,
                    CorrectedProjectId = notification.CorrectedProjectId,
                    CorrectionEvidenceEnabled = notification.CorrectionEvidenceEnabled,
                };
                await ApplyCorrectionEffectsAsync(original, cancellationToken).ConfigureAwait(false);
            }

            // If an earlier correction (e.g. A -> B) missed writing its superseded prior-Project copy
            // before a later correction (B -> C) advanced the association head, repair only the missed
            // prior-Project copy with stripped destination metadata and zero repeated side effects.
            if (_conversationStore is not null &&
                notification.LifecycleState is LifecycleState.Corrected or LifecycleState.Correcting or LifecycleState.CorrectionDelayed &&
                notification.CorrectionKind is not null &&
                !string.IsNullOrWhiteSpace(notification.PriorProjectId) &&
                !string.Equals(notification.PriorProjectId, notification.ProjectId, StringComparison.Ordinal) &&
                !string.Equals(notification.PriorProjectId, existing.ProjectId, StringComparison.Ordinal) &&
                !string.Equals(notification.PriorProjectId, existing.PriorProjectId, StringComparison.Ordinal))
            {
                AssociationCandidateView priorProjectView = BuildStrippedPriorProjectView(notification);
                if (priorProjectView.CanProject)
                {
                    ProjectConversationSourceEmailView? source = await _conversationStore
                        .GetSourceEmailAsync(priorProjectView.TenantId, priorProjectView.IntakeId, cancellationToken)
                        .ConfigureAwait(false);
                    await ProjectPriorProjectAsync(priorProjectView, source, cancellationToken).ConfigureAwait(false);
                }
            }

            return ProjectionOutcome.Ignored;
        }

        if (existing is not null &&
            existing.SourceVersion == notification.SourceVersion &&
            string.Equals(existing.PropagationStatus, Association.CorrectionPropagationStatuses.Complete, StringComparison.Ordinal) &&
            !string.Equals(notification.PropagationStatus, Association.CorrectionPropagationStatuses.Complete, StringComparison.Ordinal))
        {
            return ProjectionOutcome.Ignored;
        }

        bool startsNewCorrection = notification.PropagationStatus == Association.CorrectionPropagationStatuses.Pending
            && (existing is null || existing.SourceVersion < notification.SourceVersion);
        if (existing?.CorrectionProgress is { } frozen && notification.SourceVersion > existing.SourceVersion &&
            (notification.CorrectionProgress is not { } next ||
                (startsNewCorrection ? frozen.Progress.CompletedAtUtc is null :
                    existing.SourceVersion != notification.SourceVersion - 1 || frozen.ManifestDigest != next.ManifestDigest)))
        {
            return ProjectionOutcome.Ignored;
        }
        AssociationCandidateView? priorPropagation = startsNewCorrection ? null : existing;
        PropagationProjectionState propagation = PropagationProjectionState.Merge(priorPropagation, notification);

        AssociationCandidateView view = new(
            notification.TenantId,
            notification.AssociationId,
            notification.IntakeId,
            notification.SourceMailboxId,
            notification.SourceConversationId,
            notification.SourceThreadId,
            notification.ProjectId,
            notification.ProjectDisplayName,
            notification.LifecycleState,
            notification.Outcome,
            notification.ThresholdBand,
            notification.ConfidenceScore,
            notification.Candidates,
            notification.Exclusions,
            notification.ThresholdPolicyVersion,
            AssociationCandidateView.CurrentSchemaVersion,
            AssociationCandidateView.MailboxSourceProvenance,
            notification.DerivationKernelVersion,
            notification.RedactionState,
            notification.RetentionClass,
            notification.SourceVersion,
            notification.CorrelationId,
            notification.DetectedAt,
            _clock.UtcNow,
            notification.DecisionKind,
            notification.DecisionActorId,
            notification.DecisionActorType,
            notification.DecidedAt,
            notification.DecisionNote,
            notification.DecisionNoteRedactionState,
            notification.SurfaceOrigin,
            notification.PolicySnapshotVersion,
            notification.CorrectionKind,
            notification.PriorProjectId,
            notification.CorrectedProjectId,
            notification.PredecessorAssociationId ?? existing?.PredecessorAssociationId,
            notification.SupersedesAssociationId ?? existing?.SupersedesAssociationId,
            notification.SupersededByAssociationId ?? existing?.SupersededByAssociationId,
            null,
            notification.CorrectionRationaleRedactionState,
            notification.CorrectionActorId,
            notification.CorrectionActorType,
            notification.CorrectedAt,
            notification.DownstreamImpactStatus ?? existing?.DownstreamImpactStatus,
            notification.CorrectionId ?? priorPropagation?.CorrectionId,
            notification.WorkflowInstanceId ?? priorPropagation?.WorkflowInstanceId,
            propagation.RequiredStoreKeys,
            propagation.CompletedStoreKeys,
            propagation.FailedStoreKeys,
            propagation.ProgressNumerator,
            propagation.ProgressDenominator,
            propagation.StartedAtUtc,
            propagation.CompletedAtUtc,
            propagation.EstimatedCompletionAtUtc,
            propagation.PropagationStatus,
            propagation.IsCorrectedContextStale,
            notification.ResponsibleOwnerRole ?? (existing?.ScoringPending == true || propagation.PropagationStatus == CorrectionPropagationStatuses.Complete
                ? null : priorPropagation?.ResponsibleOwnerRole),
            notification.SafeNextAction ?? (existing?.ScoringPending == true || propagation.PropagationStatus == CorrectionPropagationStatuses.Complete
                ? null : priorPropagation?.SafeNextAction),
            notification.ExternalSender ?? existing?.ExternalSender,
            notification.StrictnessPolicy ?? existing?.StrictnessPolicy,
            notification.RoutingReason ?? (existing?.ScoringPending == true || notification.DecisionKind == AssociationDecisionKind.Associate
                ? null : existing?.RoutingReason),
            notification.ReasonCodes ?? (notification.DecisionKind == AssociationDecisionKind.Associate ? [] : existing?.ReasonCodes),
            notification.OperationId ?? existing?.OperationId,
            notification.ScoringPending,
            notification.DecisionEnvelopeId ?? existing?.DecisionEnvelopeId,
            notification.DecisionEvidenceFingerprint ?? existing?.DecisionEvidenceFingerprint,
            notification.ReviewOwnerId,
            notification.RevisitAt,
            notification.DecisionEnvelopeId is { } envelope
                ? [.. existing?.DecisionEnvelopeIds ?? [], envelope] : existing?.DecisionEnvelopeIds)
        {
            ProjectSourceVersion = notification.SourceVersion,
            PropagationGeneration = notification.PropagationGeneration,
            PropagationDeliveryDigest = ProgressDigest(notification),
            CorrectionProgress = notification.CorrectionProgress,
            DecisionSlotId = notification.DecisionEnvelopeId is null ? priorPropagation?.DecisionSlotId : notification.DecisionSlotId,
            DecisionEnvelopeRevision = notification.DecisionEnvelopeId is null
                ? existing?.DecisionEnvelopeRevision : notification.SourceVersion,
            CorrectionEvidenceEnabled = startsNewCorrection ? notification.CorrectionEvidenceEnabled : priorPropagation?.CorrectionEvidenceEnabled == true,
            LearnedSignalEvaluations = startsNewCorrection || notification.DecisionKind is not null &&
                notification.Outcome != AssociationScoringOutcome.AutoAssociated
                ? null : notification.LearnedSignalEvaluations ?? priorPropagation?.LearnedSignalEvaluations,
            SuccessorAssociationId = notification.SuccessorAssociationId ?? existing?.SuccessorAssociationId,
            FailureReasonCode = notification.FailureReasonCode ?? (notification.LifecycleState == LifecycleState.Failed ? existing?.FailureReasonCode : null),
            AttemptCount = notification.AttemptCount ?? (notification.LifecycleState == LifecycleState.Failed ? existing?.AttemptCount : null),
            RetryProfileVersion = notification.RetryProfileVersion ?? (notification.LifecycleState == LifecycleState.Failed ? existing?.RetryProfileVersion : null),
            RescoredOnResume = notification.RescoredOnResume,
            ActiveHighThreshold = notification.ActiveHighThreshold ?? existing?.ActiveHighThreshold,
            RequiredEvidenceClasses = notification.RequiredEvidenceClasses is { Count: > 0 }
                ? notification.RequiredEvidenceClasses
                : existing?.RequiredEvidenceClasses,
            OriginalDecisionSummary = ResolveOriginalDecisionSummary(existing, notification, startsNewCorrection),
        };
        if (!view.CanProject)
        {
            view = view with { ProjectId = null, ProjectDisplayName = null };
        }

        await _store.SaveAsync(view, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(view.SupersedesAssociationId) &&
            !string.Equals(view.SupersedesAssociationId, view.AssociationId, StringComparison.Ordinal))
        {
            AssociationCandidateView? predecessor = await _store
                .GetAsync(view.TenantId, view.SupersedesAssociationId, cancellationToken)
                .ConfigureAwait(false);
            if (predecessor is not null &&
                string.Equals(predecessor.IntakeId, view.IntakeId, StringComparison.Ordinal) &&
                predecessor.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped &&
                string.IsNullOrWhiteSpace(predecessor.SupersededByAssociationId))
            {
                await _store.SaveAsync(
                    predecessor with
                    {
                        SupersededByAssociationId = view.AssociationId,
                        SuccessorAssociationId = view.AssociationId,
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }

        await ProjectConversationAsync(view, runSideEffects, cancellationToken).ConfigureAwait(false);
        await ReconcileCompletionAsync(view, cancellationToken).ConfigureAwait(false);
        return ProjectionOutcome.Applied;
    }

    private static Contracts.Queries.AssociationDecisionSummary? ResolveOriginalDecisionSummary(
        AssociationCandidateView? existing,
        AssociationNotification notification,
        bool startsNewCorrection)
    {
        if (existing is null)
        {
            return null;
        }

        if (existing.OriginalDecisionSummary is not null)
        {
            return existing.OriginalDecisionSummary;
        }

        bool isLaterDecisionOrCorrection = startsNewCorrection ||
            (notification.DecisionKind is not null &&
             existing.CanProject &&
             (!string.Equals(existing.DecisionEnvelopeId, notification.DecisionEnvelopeId, StringComparison.Ordinal) ||
              existing.SourceVersion < notification.SourceVersion));
        if (!isLaterDecisionOrCorrection || !existing.CanProject)
        {
            return null;
        }

        return new Contracts.Queries.AssociationDecisionSummary(
            existing.Outcome,
            existing.ThresholdBand,
            existing.ConfidenceScore,
            existing.ThresholdPolicyVersion,
            existing.DerivationKernelVersion,
            existing.DecidedAt ?? existing.CorrectedAt ?? existing.DetectedAt,
            existing.RedactionState,
            existing.ReasonCodes is { Count: > 0 } reasons ? reasons : [AssociationReasonCode.NoAuthorizedCandidate],
            existing.DecisionKind,
            existing.DecisionActorId,
            existing.DecisionActorType,
            existing.DecisionEnvelopeId,
            existing.ProjectId);
    }

    private async Task ReconcileCompletionAsync(AssociationCandidateView view, CancellationToken token)
    {
        if (_workflowStatus is null || view.LifecycleState != LifecycleState.Corrected ||
            view.PropagationStatus != CorrectionPropagationStatuses.Complete || view.IsCorrectedContextStale ||
            view.CorrectionProgress is not { Progress.CompletedAtUtc: not null, EventDigest: not null } terminal ||
            view.OperationId is null || view.WorkflowInstanceId is null || view.CorrectionId is null ||
            view.WorkflowInstanceId != DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(
                view.TenantId, view.AssociationId, view.CorrectionId, terminal.Progress.SourceVersion))
        {
            return;
        }

        // A concurrent save may have advanced to a different generation. Only the persisted,
        // verified terminal view can reconcile a receipt, including redelivery after a failed write.
        var saved = await _store.GetAsync(view.TenantId, view.AssociationId, token).ConfigureAwait(false);
        if (saved?.CorrectionProgress?.EventDigest == terminal.EventDigest &&
            saved.OperationId == view.OperationId && saved.WorkflowInstanceId == view.WorkflowInstanceId &&
            saved.CorrelationId == view.CorrelationId && saved.TenantId == view.TenantId &&
            saved.AssociationId == view.AssociationId && saved.ProjectSourceVersion == view.ProjectSourceVersion)
        {
            await _workflowStatus.ReconcileCompletionAsync(view.TenantId, view.OperationId, view.CorrelationId,
                view.WorkflowInstanceId, token).ConfigureAwait(false);
        }
    }

    private async Task RecordCorrectionLearnedSignalAsync(AssociationCandidateView view, CancellationToken cancellationToken)
    {
        if (_learnedSignalStore is null ||
            !view.CorrectionEvidenceEnabled || !view.CanProject || view.ProjectId != view.CorrectedProjectId ||
            view.CorrectionKind != AssociationCorrectionKind.ProjectReassignment ||
            view.LifecycleState != LifecycleState.Correcting || view.PropagationStatus != CorrectionPropagationStatuses.Pending ||
            view.CorrectedAt is not { } correctedAt || correctedAt > DateTimeOffset.MaxValue.AddDays(-90) ||
            view.CorrectionActorType != "human" || view.SurfaceOrigin != "ui" ||
            string.IsNullOrWhiteSpace(view.DecisionEnvelopeId) || !AssociationDecisionAudit.Digest(view.DecisionEvidenceFingerprint) ||
            string.IsNullOrWhiteSpace(view.CorrectionId) ||
            string.IsNullOrWhiteSpace(view.PriorProjectId) ||
            string.IsNullOrWhiteSpace(view.CorrectedProjectId))
        {
            return;
        }

        string? policySnapshot = view.PolicySnapshotVersion;
        if (string.IsNullOrWhiteSpace(policySnapshot))
        {
            return;
        }

        bool useThreadFeature = !string.IsNullOrWhiteSpace(view.SourceThreadId) &&
            AuditMetadata.IsSafeStableIdentifier(view.SourceThreadId) &&
            !view.SourceThreadId.Contains('@');
        string featureKind = useThreadFeature ? "conversation-thread-correction" : "mailbox-source-correction";
        string featureKey = useThreadFeature ? view.SourceThreadId! : view.SourceMailboxId;
        DateTimeOffset recordedAtUtc = correctedAt.ToUniversalTime();
        DateTimeOffset expiresAtUtc = recordedAtUtc.AddDays(90);
        string authorizationEvidenceRef = $"correction-decision:{view.DecisionEnvelopeId}";
        string fingerprint = AssociationRoutingAudit.Digest(new
        {
            view.TenantId,
            view.CorrectionId,
            view.AssociationId,
            view.PriorProjectId,
            view.CorrectedProjectId,
            featureKind,
            featureKey,
            policySnapshot,
        });

        CorrectionLearnedSignalRecord record = new(
            $"learned:{view.CorrectionId}",
            view.TenantId,
            view.CorrectedProjectId,
            view.PriorProjectId,
            view.CorrectionId,
            view.AssociationId,
            view.SourceMailboxId,
            useThreadFeature ? view.SourceThreadId : null,
            CorrectionLearnedSignalRecord.CurrentDatasetVersion,
            policySnapshot,
            authorizationEvidenceRef,
            featureKind,
            featureKey,
            "bounded-m1-candidate",
            0.15,
            CalibrationRunReference: null,
            IsCalibrated: false,
            DeterministicAssociationScorer.MetadataOnlyRedactionState,
            "human-project-reassignment",
            recordedAtUtc,
            expiresAtUtc,
            fingerprint);

        if (!record.HasValidProvenance())
        {
            return;
        }

        await _learnedSignalStore.RecordAsync(record, cancellationToken).ConfigureAwait(false);
    }

    // Sparse events are enriched from the current view. Bind the actual transition and
    // endpoints independently of fields inherited from an earlier projection.
    private static string? ProgressDigest(AssociationNotification delivery)
        => delivery.PropagationStatus is null or CorrectionPropagationStatuses.Pending ? null : AssociationRoutingAudit.Digest(new
        {
            delivery.PropagationGeneration, delivery.PropagationEventDigest, delivery.PropagationStatus,
            delivery.CorrectionId, delivery.WorkflowInstanceId, delivery.PriorProjectId, delivery.CorrectedProjectId,
            delivery.CorrectionKind, delivery.CorrectionActorId, delivery.CorrectionActorType, delivery.CorrectedAt,
            delivery.RequiredStoreKeys, delivery.CompletedStoreKeys, delivery.FailedStoreKeys,
            delivery.PropagationProgressNumerator, delivery.PropagationProgressDenominator,
            delivery.PropagationStartedAtUtc, delivery.PropagationCompletedAtUtc, delivery.PropagationEstimatedCompletionAtUtc,
            delivery.DownstreamImpactStatus, delivery.IsCorrectedContextStale, delivery.ResponsibleOwnerRole, delivery.SafeNextAction,
        });

    private static bool MatchesProjectWrite(AssociationCandidateView view, AssociationNotification delivery)
    {
        if (!view.CanProject || view.ProjectId != delivery.ProjectId || view.IntakeId != delivery.IntakeId ||
            view.LifecycleState != delivery.LifecycleState || view.CorrelationId != delivery.CorrelationId ||
            delivery.OperationId is not null && view.OperationId != delivery.OperationId)
        {
            return false;
        }

        if (view.PropagationStatus != delivery.PropagationStatus ||
            view.CorrectionProgress?.ManifestDigest != delivery.CorrectionProgress?.ManifestDigest) { return false; }
        if (delivery.PropagationStatus is not (null or CorrectionPropagationStatuses.Pending))
        {
            // The merged sets cannot identify which store changed at this revision.
            return view.PropagationDeliveryDigest == ProgressDigest(delivery);
        }

        if (view.LifecycleState is LifecycleState.Correcting or LifecycleState.Corrected)
        {
            return view.CorrectionId == delivery.CorrectionId && view.WorkflowInstanceId == delivery.WorkflowInstanceId &&
                view.CorrectionKind == delivery.CorrectionKind && view.PriorProjectId == delivery.PriorProjectId &&
                view.CorrectionEvidenceEnabled == delivery.CorrectionEvidenceEnabled &&
                (delivery.DecisionEnvelopeId is null || view.DecisionEnvelopeId == delivery.DecisionEnvelopeId &&
                    view.DecisionEvidenceFingerprint == delivery.DecisionEvidenceFingerprint &&
                    view.PolicySnapshotVersion == delivery.PolicySnapshotVersion) &&
                view.CorrectedProjectId == delivery.CorrectedProjectId && view.CorrectedAt == delivery.CorrectedAt &&
                // Older views stored the correcting actor only in the generic actor fields.
                (view.CorrectionActorId ?? view.DecisionActorId) == delivery.CorrectionActorId &&
                (view.CorrectionActorType ?? view.DecisionActorType) == delivery.CorrectionActorType;
        }

        return view.DecisionEnvelopeId == delivery.DecisionEnvelopeId &&
            view.DecisionEvidenceFingerprint == delivery.DecisionEvidenceFingerprint &&
            view.DecisionKind == delivery.DecisionKind && view.DecisionActorType == delivery.DecisionActorType &&
            view.DecisionActorId == delivery.DecisionActorId && view.DecidedAt == delivery.DecidedAt &&
            (view.OperationId == delivery.OperationId ||
                delivery is { DecisionKind: AssociationDecisionKind.Associate, DecisionActorType: "human" });
    }

    private async Task ProjectConversationAsync(AssociationCandidateView view, bool runSideEffects, CancellationToken cancellationToken)
    {
        if (_conversationStore is not null && view.CanProject)
        {
            ProjectConversationSourceEmailView? source = await _conversationStore
                .GetSourceEmailAsync(view.TenantId, view.IntakeId, cancellationToken)
                .ConfigureAwait(false);
            if (ProjectConversationItemView.FromAssociationSourceContext(view, source) is { } conversationItem)
            {
                await _conversationStore.UpsertAsync(conversationItem, cancellationToken).ConfigureAwait(false);
            }

            if (ProjectConversationItemView.FromAssociationDecision(view, source) is { } decisionItem)
            {
                await _conversationStore.UpsertAsync(decisionItem, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(view.PriorProjectId) &&
                !string.Equals(view.PriorProjectId, view.ProjectId, StringComparison.Ordinal))
            {
                AssociationCandidateView priorProjectView = view with
                {
                    CorrectionProgress = null,
                    ProjectId = view.PriorProjectId,
                    ProjectDisplayName = null,
                    CorrectedProjectId = null,
                    Candidates = [],
                    Exclusions = [],
                    ConfidenceScore = 0,
                    ThresholdBand = AssociationThresholdBand.FailClosed,
                    ReasonCodes = [],
                    RoutingReason = null,
                    LearnedSignalEvaluations = null,
                };
                await ProjectPriorProjectAsync(priorProjectView, source, cancellationToken).ConfigureAwait(false);
            }

            if (runSideEffects)
            {
                await CaptureAttachmentsAsync(
                    view.TenantId,
                    view.IntakeId,
                    view.SourceVersion,
                    view.CorrelationId,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (runSideEffects && !string.IsNullOrWhiteSpace(view.CorrectionId))
        {
            await ApplyCorrectionEffectsAsync(view, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ApplyCorrectionEffectsAsync(AssociationCandidateView view, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Both effects are independently idempotent. Allow either to finish before redelivery repairs a failure.
        async Task InvalidateAsync()
        {
            if (_aiActionProposalInvalidationCoordinator is not null)
            {
                await _aiActionProposalInvalidationCoordinator.InvalidateAsync(view, cancellationToken).ConfigureAwait(false);
            }
        }

        await Task.WhenAll(InvalidateAsync(), RecordCorrectionLearnedSignalAsync(view, cancellationToken)).ConfigureAwait(false);
    }

    private AssociationCandidateView BuildStrippedPriorProjectView(AssociationNotification notification)
        => new(
            notification.TenantId,
            notification.AssociationId,
            notification.IntakeId,
            notification.SourceMailboxId,
            notification.SourceConversationId,
            notification.SourceThreadId,
            notification.PriorProjectId,
            null,
            notification.LifecycleState,
            notification.Outcome,
            AssociationThresholdBand.FailClosed,
            0,
            [],
            [],
            notification.ThresholdPolicyVersion,
            AssociationCandidateView.CurrentSchemaVersion,
            AssociationCandidateView.MailboxSourceProvenance,
            notification.DerivationKernelVersion,
            notification.RedactionState,
            notification.RetentionClass,
            notification.SourceVersion,
            notification.CorrelationId,
            notification.DetectedAt,
            _clock.UtcNow,
            notification.DecisionKind,
            notification.DecisionActorId,
            notification.DecisionActorType,
            notification.DecidedAt,
            notification.DecisionNote,
            notification.DecisionNoteRedactionState,
            notification.SurfaceOrigin,
            notification.PolicySnapshotVersion,
            notification.CorrectionKind,
            notification.PriorProjectId,
            null,
            notification.PredecessorAssociationId,
            notification.SupersedesAssociationId,
            notification.SupersededByAssociationId,
            null,
            notification.CorrectionRationaleRedactionState,
            notification.CorrectionActorId ?? notification.DecisionActorId,
            notification.CorrectionActorType ?? notification.DecisionActorType,
            notification.CorrectedAt,
            notification.DownstreamImpactStatus,
            notification.CorrectionId,
            notification.WorkflowInstanceId,
            notification.RequiredStoreKeys,
            notification.CompletedStoreKeys,
            notification.FailedStoreKeys,
            notification.PropagationProgressNumerator,
            notification.PropagationProgressDenominator,
            notification.PropagationStartedAtUtc,
            notification.PropagationCompletedAtUtc,
            notification.PropagationEstimatedCompletionAtUtc,
            notification.PropagationStatus,
            notification.IsCorrectedContextStale,
            notification.ResponsibleOwnerRole,
            notification.SafeNextAction,
            notification.ExternalSender,
            notification.StrictnessPolicy,
            null,
            [],
            notification.OperationId,
            notification.ScoringPending,
            notification.DecisionEnvelopeId,
            notification.DecisionEvidenceFingerprint,
            notification.ReviewOwnerId,
            notification.RevisitAt)
        {
            DecisionSlotId = notification.DecisionSlotId,
        };

    private async Task ProjectPriorProjectAsync(
        AssociationCandidateView priorProjectView,
        ProjectConversationSourceEmailView? source,
        CancellationToken cancellationToken)
    {
        if (_conversationStore is null)
        {
            return;
        }

        if (ProjectConversationItemView.FromAssociationSourceContext(priorProjectView, source) is { } priorSourceItem)
        {
            await _conversationStore.UpsertAsync(priorSourceItem, cancellationToken).ConfigureAwait(false);
        }

        if (ProjectConversationItemView.FromAssociationDecision(priorProjectView, source) is { } priorDecisionItem)
        {
            await _conversationStore.UpsertAsync(priorDecisionItem, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<ProjectionOutcome> HandleAsync(
        MailboxMessageIntakeCaptured captured,
        string tenantId,
        long sourceVersion,
        string correlationId,
        CancellationToken cancellationToken = default)
        => HandleAsync(captured, tenantId, sourceVersion, correlationId, runSideEffects: true, cancellationToken);

    /// <summary>Updates intake read models and optionally runs attachment capture.</summary>
    internal async Task<ProjectionOutcome> HandleAsync(
        MailboxMessageIntakeCaptured captured,
        string tenantId,
        long sourceVersion,
        string correlationId,
        bool runSideEffects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(captured);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (_conversationStore is null ||
            sourceVersion <= 0 ||
            string.IsNullOrWhiteSpace(captured.IntakeId) ||
            string.IsNullOrWhiteSpace(captured.MailboxId) ||
            string.IsNullOrWhiteSpace(captured.ProviderMessageId) ||
            string.IsNullOrWhiteSpace(captured.ConversationId) ||
            string.IsNullOrWhiteSpace(captured.SourceProvenance) ||
            string.IsNullOrWhiteSpace(captured.RedactionState) ||
            string.IsNullOrWhiteSpace(captured.RetentionClass))
        {
            return ProjectionOutcome.Ignored;
        }

        ProjectConversationSourceEmailView source = ProjectConversationSourceEmailView.FromIntake(
            tenantId,
            captured,
            sourceVersion,
            correlationId);
        await _conversationStore.UpsertSourceEmailAsync(source, cancellationToken).ConfigureAwait(false);
        ProjectConversationAttachmentSetView attachments = ProjectConversationAttachmentSetView.FromIntake(
            tenantId,
            captured,
            sourceVersion,
            correlationId);
        await _conversationStore.UpsertAttachmentReferencesAsync(attachments, cancellationToken).ConfigureAwait(false);
        if (runSideEffects &&
            captured.IntakeOutcomeState == Contracts.Enums.MailboxIntakeOutcomeState.Captured &&
            captured.AttachmentReferences.Count > 0)
        {
            await CaptureAttachmentsAsync(
                tenantId,
                captured.IntakeId,
                sourceVersion,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        return ProjectionOutcome.Applied;
    }

    private async Task CaptureAttachmentsAsync(
        string tenantId,
        string intakeId,
        long sourceVersion,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (_attachmentCaptureCoordinator is null || sourceVersion <= 0)
        {
            return;
        }

        _ = await _attachmentCaptureCoordinator
            .CaptureAsync(
                new AttachmentCaptureCoordinatorRequest(
                    tenantId,
                    intakeId,
                    sourceVersion,
                    correlationId),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record PropagationProjectionState(
        IReadOnlyList<string> RequiredStoreKeys,
        IReadOnlyList<string> CompletedStoreKeys,
        IReadOnlyList<string> FailedStoreKeys,
        int? ProgressNumerator,
        int? ProgressDenominator,
        DateTimeOffset? StartedAtUtc,
        DateTimeOffset? CompletedAtUtc,
        DateTimeOffset? EstimatedCompletionAtUtc,
        string? PropagationStatus,
        bool IsCorrectedContextStale)
    {
        public static PropagationProjectionState Merge(AssociationCandidateView? existing, AssociationNotification notification)
        {
            if (notification.CorrectionProgress is not null)
            {
                // The validated fold already carries the complete, ordered membership. Sorting
                // or unioning it with legacy keys would break the one-to-one item correspondence.
                return new(notification.RequiredStoreKeys!, notification.CompletedStoreKeys!, notification.FailedStoreKeys!,
                    notification.PropagationProgressNumerator, notification.PropagationProgressDenominator,
                    notification.PropagationStartedAtUtc, notification.PropagationCompletedAtUtc,
                    notification.PropagationEstimatedCompletionAtUtc, notification.PropagationStatus,
                    notification.IsCorrectedContextStale);
            }
            if (string.Equals(notification.PropagationStatus, Association.CorrectionPropagationStatuses.Complete, StringComparison.Ordinal))
            {
                string[] completedOnly = MergeKeys(null, notification.CompletedStoreKeys);
                string[] requiredOnly = MergeKeys(notification.RequiredStoreKeys, completedOnly);
                int denominatorOnly = notification.PropagationProgressDenominator is > 0
                    ? notification.PropagationProgressDenominator.Value
                    : requiredOnly.Length > 0
                        ? requiredOnly.Length
                        : completedOnly.Length;

                return new PropagationProjectionState(
                    requiredOnly,
                    completedOnly,
                    [],
                    denominatorOnly == 0 ? null : completedOnly.Length,
                    denominatorOnly == 0 ? null : denominatorOnly,
                    notification.PropagationStartedAtUtc ?? existing?.PropagationStartedAtUtc,
                    notification.PropagationCompletedAtUtc ?? existing?.PropagationCompletedAtUtc,
                    notification.PropagationEstimatedCompletionAtUtc ?? existing?.PropagationEstimatedCompletionAtUtc,
                    notification.PropagationStatus,
                    false);
            }

            string[] required = MergeKeys(existing?.RequiredStoreKeys, notification.RequiredStoreKeys);
            string[] completed = MergeKeys(existing?.CompletedStoreKeys, notification.CompletedStoreKeys)
                .Except(notification.FailedStoreKeys ?? [], StringComparer.Ordinal).ToArray();
            string[] failed = MergeKeys(existing?.FailedStoreKeys, notification.FailedStoreKeys)
                .Except(notification.CompletedStoreKeys ?? [], StringComparer.Ordinal).ToArray();
            int denominator = notification.PropagationProgressDenominator is > 0
                ? notification.PropagationProgressDenominator.Value
                : required.Length > 0
                    ? required.Length
                    : existing?.PropagationProgressDenominator ?? 0;
            int numerator = notification.PropagationProgressNumerator is > 0
                ? Math.Max(notification.PropagationProgressNumerator.Value, completed.Length)
                : completed.Length;

            return new PropagationProjectionState(
                required,
                completed,
                failed,
                denominator == 0 ? null : numerator,
                denominator == 0 ? null : denominator,
                notification.PropagationStartedAtUtc ?? existing?.PropagationStartedAtUtc,
                notification.PropagationCompletedAtUtc ?? existing?.PropagationCompletedAtUtc,
                notification.PropagationEstimatedCompletionAtUtc ?? existing?.PropagationEstimatedCompletionAtUtc,
                notification.PropagationStatus ?? existing?.PropagationStatus,
                string.Equals(notification.PropagationStatus, Hexalith.ChatBot.Server.Association.CorrectionPropagationStatuses.Complete, StringComparison.Ordinal)
                    ? false
                    : notification.IsCorrectedContextStale || (existing?.IsCorrectedContextStale ?? false));
        }

        private static string[] MergeKeys(IReadOnlyList<string>? existing, IReadOnlyList<string>? incoming)
            => (existing ?? [])
                .Concat(incoming ?? [])
                .Where(static key => !string.IsNullOrWhiteSpace(key))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
    }
}
