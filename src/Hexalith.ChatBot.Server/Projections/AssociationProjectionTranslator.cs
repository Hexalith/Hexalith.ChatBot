using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Projections;

internal static class AssociationProjectionTranslator
{
    public static readonly string CandidatesGeneratedEventType = typeof(MailboxAssociationCandidatesGenerated).FullName!;
    public static readonly string AutoAssociatedEventType = typeof(MailboxEmailAssociatedToProject).FullName!;
    public static readonly string FailedClosedEventType = typeof(MailboxAssociationScoringFailedClosed).FullName!;
    public static readonly string DecisionConfirmedEventType = typeof(MailboxEmailAssociationConfirmed).FullName!;
    public static readonly string DecisionRejectedEventType = typeof(MailboxEmailAssociationRejected).FullName!;
    public static readonly string DecisionDeferredEventType = typeof(MailboxEmailAssociationDeferred).FullName!;
    public static readonly string DecisionResumedEventType = typeof(MailboxEmailAssociationResumed).FullName!;
    public static readonly string DecisionSkippedEventType = typeof(MailboxEmailAssociationSkipped).FullName!;
    public static readonly string DecisionFailedEventType = typeof(MailboxEmailAssociationFailed).FullName!;
    public static readonly string AssociationReprocessedEventType = typeof(MailboxEmailAssociationReprocessed).FullName!;
    public static readonly string AnnotationEventType = typeof(MailboxAssociationAnnotated).FullName!;
    public static readonly string DecisionNeedsReviewEventType = typeof(MailboxEmailAssociationMarkedNeedsReview).FullName!;
    public static readonly string CorrectionAcceptedEventType = typeof(MailboxEmailAssociationCorrected).FullName!;
    public static readonly string CorrectionPropagationStartedEventType = typeof(MailboxAssociationCorrectionPropagationStarted).FullName!;
    public static readonly string CorrectionStoreInvalidatedEventType = typeof(MailboxAssociationCorrectionStoreInvalidated).FullName!;
    public static readonly string CorrectionPropagationCompletedEventType = typeof(MailboxAssociationCorrectionPropagationCompleted).FullName!;
    public static readonly string CorrectionPropagationDelayedEventType = typeof(MailboxAssociationCorrectionPropagationDelayed).FullName!;

    public static AssociationNotification? TryCreateNotification(PublishedAssociationEvent? published)
    {
        if (published is null ||
            !string.Equals(published.Domain, ChatBotEventStore.DomainName, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(published.TenantId) ||
            string.IsNullOrWhiteSpace(published.AggregateId) ||
            string.IsNullOrWhiteSpace(published.IntakeId) ||
            string.IsNullOrWhiteSpace(published.SourceMailboxId) ||
            string.IsNullOrWhiteSpace(published.SourceConversationId) ||
            string.IsNullOrWhiteSpace(published.ThresholdPolicyVersion) ||
            string.IsNullOrWhiteSpace(published.DerivationKernelVersion) ||
            string.IsNullOrWhiteSpace(published.RedactionState) ||
            string.IsNullOrWhiteSpace(published.RetentionClass) ||
            published.SequenceNumber <= 0 ||
            published.Candidates?.Any(static candidate => candidate is null || candidate.ReasonCodes is null ||
                candidate.EvidenceRefs is null || candidate.EvidenceRefs.Any(static item => item is null) ||
                candidate.ConfidenceInputs is null || candidate.ConfidenceInputs.Any(static item => item is null)) == true ||
            published.Exclusions?.Any(static item => item is null) == true ||
            published.EvidenceRefs?.Any(static item => item is null) == true ||
            published.ConfidenceInputs?.Any(static item => item is null) == true ||
            published.LearnedSignalEvaluations?.Any(static item => item is null) == true)
        {
            return null;
        }

        AssociationScoringOutcome? outcome = OutcomeFor(published);
        if (outcome is null)
        {
            return null;
        }

        LifecycleState lifecycleState = LifecycleFor(published, outcome.Value);
        AssociationRoutingAudit? audit = published.RoutingAudit;
        if (audit is not null && (audit.TenantId != published.TenantId || audit.CorrelationId != published.CorrelationId ||
                audit.ExpectedRevision != published.SequenceNumber - 1 ||
                audit.Pending && (published.EventTypeName != FailedClosedEventType || lifecycleState != LifecycleState.NeedsReview)))
        {
            return null;
        }

        AssociationDecisionAudit? decision = published.DecisionAudit;
        bool confirmed = published.EventTypeName == DecisionConfirmedEventType;
        bool correctionAccepted = published.EventTypeName == CorrectionAcceptedEventType;
        bool decisionFailed = published.EventTypeName == DecisionFailedEventType;
        bool reprocessed = published.EventTypeName == AssociationReprocessedEventType;
        AssociationDecisionKind? expectedKind = DecisionKindFor(published.EventTypeName);
        if (published.ImpactManifest is not null && !correctionAccepted ||
            decision is not null && expectedKind is null && !correctionAccepted && !decisionFailed ||
            correctionAccepted && !ValidCorrection(published, decision) ||
            decisionFailed && (decision is null ||
                !AssociationDecisionInput.Permitted(nameof(MarkEmailAssociationFailed), decision.ActorType, decision.Origin) ||
                decision.ExpectedRevision != published.SequenceNumber - 1 ||
                decision.DecisionSlotId != AssociationDecisionSlot.ForRound(published.AggregateId, decision.ExpectedRevision) ||
                !ChatBotOperationId.TryParse(decision.EnvelopeId, out _) ||
                !AssociationDecisionAudit.Digest(decision.CaptureDigest) ||
                published.PayloadAssociationId is not null && published.PayloadAssociationId != published.AggregateId ||
                published.PayloadSourceVersion is not null && published.PayloadSourceVersion != published.SequenceNumber ||
                published.RetentionClass != "collaboration_input" || published.RedactionState != "metadata_only" ||
                published.ActorId != decision.ActorId || published.ActorType != decision.ActorType ||
                published.CorrelationId != decision.CorrelationId || published.SurfaceOrigin != decision.Origin ||
                decision.ExpiresAt <= decision.CheckedAt ||
                !Contracts.Messages.ChatBotMessageCatalog.IsKnown(published.FailureReasonCode) ||
                published.AttemptCount is null or < 1 ||
                !string.Equals(published.RetryProfileVersion, Contracts.Recovery.RetryProfileCatalog.VersionV1, StringComparison.Ordinal)) ||
            reprocessed && (string.IsNullOrWhiteSpace(published.PredecessorAssociationId) ||
                !AssociationWorkflowId.TryParse(published.PredecessorAssociationId, out _) ||
                string.Equals(published.PredecessorAssociationId, published.AggregateId, StringComparison.Ordinal) ||
                !string.Equals(published.SupersedesAssociationId, published.PredecessorAssociationId, StringComparison.Ordinal) ||
                !AssociationDecisionAudit.Digest(published.CaptureDigest) ||
                published.PayloadAssociationId is not null && published.PayloadAssociationId != published.AggregateId ||
                published.PayloadSourceVersion is not null && published.PayloadSourceVersion != published.SequenceNumber ||
                published.RetentionClass != "collaboration_input" || published.RedactionState != "metadata_only") ||
            expectedKind is not null && (published.DecisionKind != expectedKind ||
                published.LifecycleState is { } declared && declared != lifecycleState ||
                decision is null && published.DecisionKind is AssociationDecisionKind.Skip or AssociationDecisionKind.Resume ||
                confirmed && string.IsNullOrWhiteSpace(published.ProjectId) ||
                !confirmed && (published.ProjectId is not null || outcome == AssociationScoringOutcome.AutoAssociated) ||
                decision is not null && (!ValidDecision(expectedKind.Value, decision) ||
                    decision.ExpectedRevision != published.SequenceNumber - 1 ||
                    decision.DecisionSlotId != AssociationDecisionSlot.ForRound(published.AggregateId, decision.ExpectedRevision) ||
                    !ChatBotOperationId.TryParse(decision.EnvelopeId, out _) ||
                    published.PayloadAssociationId is not null && published.PayloadAssociationId != published.AggregateId ||
                    published.PayloadSourceVersion is not null && published.PayloadSourceVersion != published.SequenceNumber ||
                    published.RetentionClass != "collaboration_input" || published.RedactionState != "metadata_only" ||
                    published.DecidedAt != decision.CheckedAt || decision.ExpiresAt <= decision.CheckedAt ||
                    published.ActorId != decision.ActorId || published.ActorType != decision.ActorType ||
                    published.CorrelationId != decision.CorrelationId || published.SurfaceOrigin != decision.Origin)))
        {
            return null;
        }

        bool review = published.EventTypeName == CandidatesGeneratedEventType || published.EventTypeName == FailedClosedEventType;
        if (review && (lifecycleState is LifecycleState.Associated or LifecycleState.Corrected or LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            outcome == AssociationScoringOutcome.AutoAssociated))
        {
            return null;
        }

        // Flattened decisions can carry the entire review set's score and reasons.
        // Only a matching candidate can establish confidence for the destination.
        if (confirmed || IsCorrectionEvent(published.EventTypeName) && published.CorrectedProjectId is not null)
        {
            string? destination = confirmed ? published.ProjectId : published.CorrectedProjectId;
            AssociationCandidate? selected = published.Candidates?.FirstOrDefault(candidate => candidate.ProjectId == destination);
            published = published with
            {
                ConfidenceScore = selected?.ConfidenceScore ?? 0,
                ThresholdBand = selected is null ? AssociationThresholdBand.FailClosed : published.ThresholdBand,
                ReasonCodes = selected?.ReasonCodes ?? [AssociationReasonCode.MissingRequiredEvidence],
                RoutingReason = null,
            };
        }

        IReadOnlyList<AssociationCandidate> candidates = published.EventTypeName == FailedClosedEventType ? [] : CandidatesFor(published);
        if ((review || published.EventTypeName == AutoAssociatedEventType) &&
            !CorrectionLearnedSignalScorer.ValidEvaluations(published.LearnedSignalEvaluations, candidates, published.TenantId))
        {
            return null;
        }
        if (decision is not null && !correctionAccepted && (confirmed && (candidates.Count != 1 || candidates[0].EvidenceRefs.Count == 0) ||
            candidates.SelectMany(candidate => candidate.EvidenceRefs).Any(reference =>
            reference.RetentionClass != published.RetentionClass || reference.RedactionState != published.RedactionState ||
            reference.VisibilityState != "available" ||
            reference.FreshnessState != "fresh" && !(expectedKind == AssociationDecisionKind.Reject && reference.FreshnessState == "unavailable") ||
            !AuditMetadata.IsSafeStableIdentifier(reference.MatchedValueDisplayToken) ||
            reference.MatchedValueDisplayToken!.Contains('@'))))
        {
            return null;
        }
        // Older rejections also retained the original signals but labeled them fresh.
        if (expectedKind == AssociationDecisionKind.Reject)
        {
            candidates = [.. candidates.Select(candidate => candidate with
            {
                EvidenceRefs = [.. candidate.EvidenceRefs.Select(reference => reference with { FreshnessState = "unavailable" })],
            })];
        }

        string? currentProjectId = review ? null : IsCorrectionEvent(published.EventTypeName)
            ? published.CorrectedProjectId ?? published.ProjectId
            : published.ProjectId;
        PropagationSnapshot propagation = PropagationFor(published);
        string? correctionId = published.CorrectionId;
        string? workflowInstanceId = published.WorkflowInstanceId;
        // The domain correction carries actorId/actorType. Historical publications may
        // supply a separate correction actor. Progress events can instead name a worker.
        bool correction = published.EventTypeName == CorrectionAcceptedEventType;
        if (correction && string.IsNullOrWhiteSpace(correctionId) && published.PayloadSourceVersion is > 0)
        {
            correctionId = DaprCorrectionPropagationCoordinator.CorrectionIdFor(published.AggregateId, published.PayloadSourceVersion.Value);
        }

        if (correction && string.IsNullOrWhiteSpace(workflowInstanceId) && !string.IsNullOrWhiteSpace(correctionId) && published.PayloadSourceVersion is > 0)
        {
            workflowInstanceId = DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(
                published.TenantId, published.AggregateId, correctionId, published.PayloadSourceVersion.Value);
        }
        return new AssociationNotification(
            published.TenantId,
            published.AggregateId,
            published.IntakeId,
            published.SourceMailboxId,
            published.SourceConversationId,
            published.SourceThreadId,
            currentProjectId,
            currentProjectId is null ? null : published.CorrectedProjectId is not null
                ? candidates.FirstOrDefault(candidate => candidate.ProjectId == currentProjectId)?.DisplayName : published.ProjectDisplayName,
            lifecycleState,
            outcome.Value,
            published.ThresholdBand,
            published.ConfidenceScore,
            candidates,
            IsDecisionEvent(published.EventTypeName) && !published.RescoredOnResume ? [] : published.Exclusions ?? [],
            published.ThresholdPolicyVersion,
            published.DerivationKernelVersion,
            published.RedactionState,
            published.RetentionClass,
            published.SequenceNumber,
            published.DetectedAt == default ? published.Timestamp : published.DetectedAt,
            published.CorrelationId ?? string.Empty,
            published.DecisionKind,
            published.ActorId,
            published.ActorType,
            published.DecidedAt ?? published.FailedAt,
            null,
            published.DecisionNoteRedactionState,
            published.SurfaceOrigin,
            published.PolicySnapshotVersion,
            published.CorrectionKind,
            published.PriorProjectId,
            published.CorrectedProjectId,
            published.PredecessorAssociationId,
            published.SupersedesAssociationId,
            published.SupersededByAssociationId,
            null,
            published.CorrectionRationaleRedactionState,
            published.CorrectionActorId ?? (correction ? published.ActorId : null),
            published.CorrectionActorType ?? (correction ? published.ActorType : null),
            published.CorrectedAt,
            published.DownstreamImpactStatus ?? propagation.DownstreamImpactStatus,
            correctionId,
            workflowInstanceId,
            propagation.RequiredStoreKeys,
            propagation.CompletedStoreKeys,
            propagation.FailedStoreKeys,
            propagation.ProgressNumerator,
            propagation.ProgressDenominator,
            propagation.StartedAtUtc,
            propagation.CompletedAtUtc,
            propagation.EstimatedCompletionAtUtc,
            propagation.PropagationStatus,
            propagation.IsStale,
            published.ImpactManifest is not null || audit?.Pending == true
                ? DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole
                : published.ResponsibleOwnerRole ?? published.OwnerRole ?? (correction ? "project-owner" : null),
            published.ImpactManifest is not null ? DaprCorrectionPropagationCoordinator.PendingNextSafeAction
                : audit?.Pending == true ? "retry-status"
                : decision?.NextAction ?? published.SafeNextAction ?? (correction ? "wait-for-propagation" : null),
            published.ExternalSender,
            published.StrictnessPolicy,
            decision?.Reason ?? published.ReprocessReason ?? published.RoutingReason ?? audit?.Reason,
            published.ReasonCodes,
            published.ImpactManifest?.OperationId ?? audit?.OperationId,
            audit?.Pending == true,
            decision?.EnvelopeId,
            decision?.CaptureDigest ?? published.CaptureDigest ?? audit?.CaptureDigest,
            decision?.OwnerId,
            decision?.RevisitAt,
            IsPropagationEvent(published.EventTypeName) ? published.PayloadSourceVersion : published.ImpactManifest?.SourceVersion,
            IsPropagationEvent(published.EventTypeName) ? AssociationRoutingAudit.Digest(new
            {
                published.EventTypeName, published.PayloadAssociationId, published.StoreKey, published.StoreOutcome,
                published.FailureReasonCode, published.PropagationStartedAtUtc, published.PropagationCompletedAtUtc,
                published.DelayedAtUtc, published.DelayReasonCode,
            }) : null,
            published.LearnedSignalEvaluations,
            published.CorrectionEvidenceEnabled,
            published.ImpactManifest is { } manifest ? CorrectionProgressProjection.Freeze(manifest) : null,
            SuccessorAssociationId: published.SuccessorAssociationId ?? decision?.SuccessorAssociationId,
            FailureReasonCode: decisionFailed ? published.FailureReasonCode : null,
            AttemptCount: decisionFailed ? published.AttemptCount : null,
            RetryProfileVersion: decisionFailed ? published.RetryProfileVersion : null,
            RescoredOnResume: published.RescoredOnResume,
            ActiveHighThreshold: published.ActiveHighThreshold ?? published.Thresholds?.THigh,
            RequiredEvidenceClasses: audit?.RequiredEvidence is { Count: > 0 } requiredAudit
                ? requiredAudit
                : published.RequiredEvidenceClasses,
            DecisionSlotId: decision?.DecisionSlotId);
    }

    private static bool ValidCorrection(PublishedAssociationEvent published, AssociationDecisionAudit? decision)
    {
        static bool Safe(string? value) => AuditMetadata.IsSafeStableIdentifier(value) && !value!.Contains('@');
        static bool SafeEvidence(AssociationEvidenceReference item)
            => Safe(item.EvidenceReference) && Safe(item.EvidenceFingerprint) && Safe(item.EvidenceKind) &&
                (item.MatchedValueDisplayToken is null || Safe(item.MatchedValueDisplayToken)) &&
                (item.SignalClass is null || Safe(item.SignalClass)) &&
                item.RetentionClass is null or "collaboration_input" && item.RedactionState is null or "metadata_only" &&
                item.VisibilityState is null or "available" && item.FreshnessState is null or "fresh";

        string id = DaprCorrectionPropagationCoordinator.CorrectionIdFor(published.AggregateId!, published.SequenceNumber);
        if (published.EvidenceRefs?.Any(item => !SafeEvidence(item)) == true ||
            published.Candidates?.Any(candidate => candidate.EvidenceRefs.Any(item => !SafeEvidence(item))) == true)
        {
            return false;
        }

        if (published.ImpactManifest is { } manifest)
        {
            if (!manifest.Matches(published.TenantId!, published.AggregateId!, published.IntakeId!, published.CorrectionId!,
                    published.PriorProjectId!, published.CorrectedProjectId!, published.SequenceNumber, published.CorrelationId!, decision) ||
                published.WorkflowInstanceId is not null && published.WorkflowInstanceId != manifest.WorkflowInstanceId ||
                published.DownstreamImpactStatus != CorrectionPropagationStatuses.Pending ||
                published.ResponsibleOwnerRole is not (null or "project-owner" or DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole) ||
                published.SupersededByAssociationId is not null ||
                published.RoutingAudit is not null || published.ImpactProof is not null || published.IncidentId is not null)
            {
                return false;
            }
        }
        else if (decision?.ImpactManifestDigest is not null)
        {
            return false;
        }

        // Historical flattened corrections predate the decision proof and can never grant learning consent.
        if (decision is null) { return !published.CorrectionEvidenceEnabled && published.CorrectionId != id; }

        return published.PayloadAssociationId == published.AggregateId && published.PayloadSourceVersion == published.SequenceNumber &&
            AssociationWorkflowId.TryParse(published.AggregateId, out _) && MailboxMessageIntakeId.TryParse(published.IntakeId, out _) &&
            published.IntakeId != published.AggregateId &&
            published.CorrectionId == id && published.PredecessorAssociationId == published.AggregateId &&
            published.SupersedesAssociationId == published.PredecessorAssociationId &&
            published.CorrectionKind == AssociationCorrectionKind.ProjectReassignment &&
            Safe(published.PriorProjectId) && Safe(published.CorrectedProjectId) &&
            AssociationScoringInput.IsTenantProject(published.PriorProjectId, published.TenantId!) &&
            AssociationScoringInput.IsTenantProject(published.CorrectedProjectId, published.TenantId!) &&
            published.PriorProjectId != published.CorrectedProjectId &&
            (published.ProjectId is null || published.ProjectId == published.CorrectedProjectId) &&
            published.CandidateProjectIds is [var prior, var target] && prior == published.PriorProjectId && target == published.CorrectedProjectId &&
            published.Candidates?.All(item => item.ProjectId == target) != false &&
            published.EvidenceRefs is [{ EvidenceReference: "association:correction", RetentionClass: "collaboration_input",
                RedactionState: "metadata_only", FreshnessState: "fresh", VisibilityState: "available" }, ..] &&
            published.RetentionClass == "collaboration_input" && published.RedactionState == "metadata_only" &&
            published.CorrectionRationaleRedactionState == "metadata_only" &&
            AssociationNotePolicy.TryNormalize(published.CorrectionRationale, out var note) && note == published.CorrectionRationale &&
            decision.NoteReference == (note is null ? null : $"correction-rationale:{decision.EnvelopeId}") &&
            decision.ActorType == "human" && decision.Origin == "ui" && Safe(decision.ActorId) &&
            published.ActorId == decision.ActorId && published.ActorType == decision.ActorType &&
            (published.CorrectionActorId is null || published.CorrectionActorId == decision.ActorId) &&
            (published.CorrectionActorType is null || published.CorrectionActorType == decision.ActorType) &&
            published.SurfaceOrigin == decision.Origin && published.CorrelationId == decision.CorrelationId &&
            ChatBotCorrelationId.TryParse(decision.CorrelationId, out _) && ChatBotOperationId.TryParse(decision.EnvelopeId, out _) &&
            decision.ExpectedRevision > 0 && decision.ExpectedRevision == published.SequenceNumber - 1 &&
            decision.DecisionSlotId == AssociationDecisionSlot.ForRound(published.AggregateId!, decision.ExpectedRevision) &&
            decision.Reason == "project-reassignment" && decision.NextAction == "wait-for-propagation" &&
            published.CorrectedAt == decision.CheckedAt && decision.CheckedAt != default &&
            decision.CheckedAt >= published.DetectedAt && decision.CheckedAt < decision.ExpiresAt &&
            decision.CaptureVersion > 0 && AssociationDecisionAudit.Digest(decision.CaptureDigest) &&
            AssociationDecisionAudit.Digest(decision.EnvelopeDigest) && AssociationDecisionAudit.Digest(decision.InputDigest) &&
            AssociationDecisionAudit.Digest(decision.AuthorityDigest) && AssociationDecisionAudit.Digest(decision.SourceDigest) &&
            AssociationDecisionAudit.Digest(decision.PolicyDigest) && Safe(published.PolicySnapshotVersion) &&
            published.CorrectionEvidenceEnabled == decision.CorrectionEvidenceEnabled &&
            (!published.CorrectionEvidenceEnabled || decision.CorrectionPolicyVersion is not null) &&
            published.PolicySnapshotVersion == (decision.CorrectionPolicyVersion ?? published.ThresholdPolicyVersion) &&
            (decision.CorrectionPolicyVersion is null || decision.InputDigest == AssociationRoutingAudit.Digest(
                new CorrectEmailProjectAssociation(published.AggregateId!, published.IntakeId!, prior, target,
                    AssociationCorrectionKind.ProjectReassignment, note, published.PredecessorAssociationId!,
                    published.EvidenceRefs[0].EvidenceFingerprint, decision.ExpectedRevision, "chatbot.association-correction-command.v1")
                {
                    DecisionSlotId = decision.DecisionSlotId,
                    ExpectedRevision = decision.ExpectedRevision,
                }));
    }

    private static bool ValidDecision(AssociationDecisionKind kind, AssociationDecisionAudit decision)
    {
        (string operation, string nextAction) = kind switch
        {
            AssociationDecisionKind.Associate => (nameof(AssociateEmailToProject), "view-project"),
            AssociationDecisionKind.Reject => (nameof(RejectEmailProjectAssociation), "retain-source"),
            AssociationDecisionKind.Defer => (nameof(DeferEmailProjectAssociation), "resume-review"),
            AssociationDecisionKind.Resume => (nameof(ResumeEmailAssociationReview), "review"),
            AssociationDecisionKind.NeedsReview => (nameof(MarkEmailAssociationNeedsReview), "review"),
            AssociationDecisionKind.Skip => (nameof(SkipEmailAssociation), "linked-successor"),
            _ => (string.Empty, string.Empty),
        };
        return AssociationDecisionInput.Permitted(operation, decision.ActorType, decision.Origin) &&
            AssociationDecisionAudit.Digest(decision.CaptureDigest) && decision.NextAction == nextAction &&
            AuditMetadata.IsSafeStableIdentifier(decision.Reason) && !decision.Reason.Contains('@') &&
            kind switch
            {
                AssociationDecisionKind.Skip => decision.Reason is "declared-exclusion" or "duplicate",
                AssociationDecisionKind.Defer or AssociationDecisionKind.Reject => true,
                _ => decision.Reason == operation,
            };
    }

    private static AssociationScoringOutcome? OutcomeFor(PublishedAssociationEvent published)
    {
        if (string.Equals(published.EventTypeName, CandidatesGeneratedEventType, StringComparison.Ordinal))
        {
            return published.Outcome ?? AssociationScoringOutcome.CandidatesGenerated;
        }

        if (string.Equals(published.EventTypeName, AutoAssociatedEventType, StringComparison.Ordinal))
        {
            return AssociationScoringOutcome.AutoAssociated;
        }

        if (string.Equals(published.EventTypeName, FailedClosedEventType, StringComparison.Ordinal))
        {
            return AssociationScoringOutcome.FailedClosed;
        }

        if (string.Equals(published.EventTypeName, DecisionFailedEventType, StringComparison.Ordinal))
        {
            return AssociationScoringOutcome.FailedClosed;
        }

        if (string.Equals(published.EventTypeName, AssociationReprocessedEventType, StringComparison.Ordinal))
        {
            return AssociationScoringOutcome.CandidatesGenerated;
        }

        if (IsDecisionEvent(published.EventTypeName))
        {
            return published.Outcome ?? AssociationScoringOutcome.CandidatesGenerated;
        }

        if (IsCorrectionEvent(published.EventTypeName))
        {
            return published.Outcome ?? AssociationScoringOutcome.CandidatesGenerated;
        }

        return null;
    }

    private static LifecycleState LifecycleFor(PublishedAssociationEvent published, AssociationScoringOutcome outcome)
    {
        if (published.EventTypeName == DecisionSkippedEventType) { return LifecycleState.Skipped; }
        if (published.EventTypeName == DecisionFailedEventType) { return LifecycleState.Failed; }
        if (published.EventTypeName == AssociationReprocessedEventType) { return LifecycleState.Received; }
        if (published.EventTypeName == DecisionResumedEventType) { return LifecycleState.NeedsReview; }
        if (!IsDecisionEvent(published.EventTypeName) && !IsCorrectionEvent(published.EventTypeName) &&
            published.LifecycleState is { } lifecycleState)
        {
            return lifecycleState;
        }

        if (string.Equals(published.EventTypeName, DecisionConfirmedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Associated;
        }

        if (string.Equals(published.EventTypeName, DecisionRejectedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Rejected;
        }

        if (string.Equals(published.EventTypeName, DecisionDeferredEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Deferred;
        }

        if (string.Equals(published.EventTypeName, DecisionNeedsReviewEventType, StringComparison.Ordinal))
        {
            return LifecycleState.NeedsReview;
        }

        if (string.Equals(published.EventTypeName, CorrectionAcceptedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Correcting;
        }

        if (string.Equals(published.EventTypeName, CorrectionPropagationStartedEventType, StringComparison.Ordinal) ||
            string.Equals(published.EventTypeName, CorrectionStoreInvalidatedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Correcting;
        }

        if (string.Equals(published.EventTypeName, CorrectionPropagationCompletedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.Corrected;
        }

        if (string.Equals(published.EventTypeName, CorrectionPropagationDelayedEventType, StringComparison.Ordinal))
        {
            return LifecycleState.CorrectionDelayed;
        }

        return outcome == AssociationScoringOutcome.AutoAssociated
            ? LifecycleState.Associated
            : LifecycleState.NeedsReview;
    }

    internal static bool IsAssociationEvent(string eventType)
        => eventType == AnnotationEventType || eventType == CandidatesGeneratedEventType || eventType == AutoAssociatedEventType || eventType == FailedClosedEventType ||
            eventType == DecisionFailedEventType || eventType == AssociationReprocessedEventType ||
            IsDecisionEvent(eventType) || IsCorrectionEvent(eventType);

    private static bool IsDecisionEvent(string? eventTypeName) => DecisionKindFor(eventTypeName) is not null;

    private static AssociationDecisionKind? DecisionKindFor(string? eventTypeName)
        => eventTypeName == DecisionConfirmedEventType ? AssociationDecisionKind.Associate
            : eventTypeName == DecisionRejectedEventType ? AssociationDecisionKind.Reject
            : eventTypeName == DecisionDeferredEventType ? AssociationDecisionKind.Defer
            : eventTypeName == DecisionNeedsReviewEventType ? AssociationDecisionKind.NeedsReview
            : eventTypeName == DecisionResumedEventType ? AssociationDecisionKind.Resume
            : eventTypeName == DecisionSkippedEventType ? AssociationDecisionKind.Skip
            : null;

    /// <summary>Identifies propagation events that carry only changes to a previously projected correction.</summary>
    internal static bool IsPropagationEvent(string? eventType)
        => eventType == CorrectionPropagationStartedEventType || eventType == CorrectionStoreInvalidatedEventType
            || eventType == CorrectionPropagationCompletedEventType || eventType == CorrectionPropagationDelayedEventType;

    /// <summary>Identifies a correction progress payload that relies on the preceding projection for its evidence.</summary>
    internal static bool IsSparsePropagation(PublishedAssociationEvent published)
        => IsPropagationEvent(published.EventTypeName)
            && (string.IsNullOrWhiteSpace(published.ThresholdPolicyVersion) || string.IsNullOrWhiteSpace(published.DerivationKernelVersion));

    private static bool IsCorrectionEvent(string? eventTypeName)
        => string.Equals(eventTypeName, CorrectionAcceptedEventType, StringComparison.Ordinal)
            || string.Equals(eventTypeName, CorrectionPropagationStartedEventType, StringComparison.Ordinal)
            || string.Equals(eventTypeName, CorrectionStoreInvalidatedEventType, StringComparison.Ordinal)
            || string.Equals(eventTypeName, CorrectionPropagationCompletedEventType, StringComparison.Ordinal)
            || string.Equals(eventTypeName, CorrectionPropagationDelayedEventType, StringComparison.Ordinal);

    private static IReadOnlyList<AssociationCandidate> CandidatesFor(PublishedAssociationEvent published)
    {
        if (published.EventTypeName == DecisionConfirmedEventType || published.EventTypeName == AutoAssociatedEventType)
        {
            if (published.ProjectId is not { } project) { return []; }
            AssociationCandidate? selected = published.Candidates?.FirstOrDefault(c => c.ProjectId == project);
            if (selected is not null) { return [selected with { Rank = 1 }]; }
            if (published.EvidenceRefs is not { Count: > 0 } evidence) { return []; }
            bool automatic = published.EventTypeName == AutoAssociatedEventType;
            return [new(project, published.ProjectDisplayName, published.ConfidenceScore, 1, published.ReasonCodes ?? [],
                evidence, automatic ? published.ConfidenceInputs ?? [] : MatchingInputs(published, evidence), automatic)];
        }

        if (IsCorrectionEvent(published.EventTypeName) && published.CorrectedProjectId is { } corrected)
        {
            AssociationCandidate? target = published.Candidates?.FirstOrDefault(candidate => candidate.ProjectId == corrected);
            if (published.EvidenceRefs is not { Count: > 0 } evidence) { return target is null ? [] : [target with { Rank = 1 }]; }
            // Correction events can carry confidence inputs for the original review set.
            return [new(corrected, target?.DisplayName, published.ConfidenceScore, 1, published.ReasonCodes ?? [],
                evidence, MatchingInputs(published, evidence), false)];
        }

        // Historical flattened evidence has no reliable per-candidate provenance.
        if (IsDecisionEvent(published.EventTypeName) && (published.DecisionAudit is null ||
            published.DecisionKind is AssociationDecisionKind.Skip or AssociationDecisionKind.NeedsReview)) { return []; }
        return published.Candidates ?? [];
    }

    private static AssociationConfidenceInput[] MatchingInputs(PublishedAssociationEvent published, IReadOnlyList<AssociationEvidenceReference> evidence)
        => [.. (published.ConfidenceInputs ?? []).Where(input => evidence.Any(reference =>
            input.EvidenceReference == reference.EvidenceReference && input.EvidenceFingerprint == reference.EvidenceFingerprint))];

    private static PropagationSnapshot PropagationFor(PublishedAssociationEvent published)
    {
        if (string.Equals(published.EventTypeName, CorrectionPropagationStartedEventType, StringComparison.Ordinal))
        {
            IReadOnlyList<string> required = published.RequiredStoreKeys ?? [];
            return new PropagationSnapshot(
                required,
                [],
                [],
                0,
                required.Count,
                published.PropagationStartedAtUtc,
                null,
                published.PropagationEstimatedCompletionAtUtc,
                CorrectionPropagationStatuses.Correcting,
                true,
                CorrectionPropagationStatuses.Correcting);
        }

        if (string.Equals(published.EventTypeName, CorrectionStoreInvalidatedEventType, StringComparison.Ordinal))
        {
            bool successful = string.Equals(published.StoreOutcome, "success", StringComparison.Ordinal);
            return new PropagationSnapshot(
                published.RequiredStoreKeys ?? [],
                successful && !string.IsNullOrWhiteSpace(published.StoreKey) ? [published.StoreKey] : [],
                !successful && !string.IsNullOrWhiteSpace(published.StoreKey) ? [published.StoreKey] : [],
                successful ? 1 : 0,
                0,
                null,
                null,
                null,
                successful ? CorrectionPropagationStatuses.Correcting : CorrectionPropagationStatuses.Failed,
                true,
                successful ? CorrectionPropagationStatuses.Correcting : CorrectionPropagationStatuses.Failed);
        }

        if (string.Equals(published.EventTypeName, CorrectionPropagationCompletedEventType, StringComparison.Ordinal))
        {
            IReadOnlyList<string> completed = published.CompletedStoreKeys ?? [];
            return new PropagationSnapshot(
                published.RequiredStoreKeys ?? completed,
                completed,
                [],
                completed.Count,
                completed.Count,
                published.PropagationStartedAtUtc,
                published.PropagationCompletedAtUtc,
                published.PropagationEstimatedCompletionAtUtc,
                CorrectionPropagationStatuses.Complete,
                false,
                CorrectionPropagationStatuses.Complete);
        }

        if (string.Equals(published.EventTypeName, CorrectionPropagationDelayedEventType, StringComparison.Ordinal))
        {
            return new PropagationSnapshot(
                published.RequiredStoreKeys ?? [],
                [],
                [],
                0,
                0,
                published.PropagationStartedAtUtc,
                null,
                published.PropagationEstimatedCompletionAtUtc,
                CorrectionPropagationStatuses.Delayed,
                true,
                CorrectionPropagationStatuses.Delayed);
        }

        if (string.Equals(published.EventTypeName, CorrectionAcceptedEventType, StringComparison.Ordinal))
        {
            var manifest = published.ImpactManifest;
            var required = manifest?.StoreKeys ?? CorrectionPropagationStoreKeys.RequiredM0;
            return new PropagationSnapshot(
                required,
                [],
                [],
                0,
                required.Count,
                manifest?.StartedAtUtc,
                null,
                manifest?.EstimatedCompletionAtUtc,
                CorrectionPropagationStatuses.Pending,
                true,
                CorrectionPropagationStatuses.Pending);
        }

        return PropagationSnapshot.Empty;
    }

    private sealed record PropagationSnapshot(
        IReadOnlyList<string> RequiredStoreKeys,
        IReadOnlyList<string> CompletedStoreKeys,
        IReadOnlyList<string> FailedStoreKeys,
        int ProgressNumerator,
        int ProgressDenominator,
        DateTimeOffset? StartedAtUtc,
        DateTimeOffset? CompletedAtUtc,
        DateTimeOffset? EstimatedCompletionAtUtc,
        string? PropagationStatus,
        bool IsStale,
        string? DownstreamImpactStatus)
    {
        public static PropagationSnapshot Empty { get; } = new([], [], [], 0, 0, null, null, null, null, false, null);
    }
}
