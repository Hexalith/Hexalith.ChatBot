using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Association;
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
            published.SequenceNumber <= 0)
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
        AssociationDecisionKind? expectedKind = DecisionKindFor(published.EventTypeName);
        if (decision is not null && expectedKind is null ||
            expectedKind is not null && (published.DecisionKind != expectedKind ||
                published.LifecycleState is { } declared && declared != lifecycleState ||
                decision is null && published.DecisionKind is AssociationDecisionKind.Skip or AssociationDecisionKind.Resume ||
                confirmed && string.IsNullOrWhiteSpace(published.ProjectId) ||
                !confirmed && (published.ProjectId is not null || outcome == AssociationScoringOutcome.AutoAssociated) ||
                decision is not null && (decision.ExpectedRevision != published.SequenceNumber - 1 ||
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

        IReadOnlyList<AssociationCandidate> candidates = published.EventTypeName == FailedClosedEventType ? [] : CandidatesFor(published);
        if (decision is not null && (confirmed && (candidates.Count != 1 || candidates[0].EvidenceRefs.Count == 0) ||
            candidates.SelectMany(candidate => candidate.EvidenceRefs).Any(reference =>
            reference.RetentionClass != published.RetentionClass || reference.RedactionState != published.RedactionState ||
            reference.VisibilityState != "available" || reference.FreshnessState != "fresh" ||
            !AuditMetadata.IsSafeStableIdentifier(reference.MatchedValueDisplayToken) ||
            reference.MatchedValueDisplayToken!.Contains('@'))))
        {
            return null;
        }
        string? currentProjectId = review ? null : IsCorrectionEvent(published.EventTypeName)
            ? published.CorrectedProjectId ?? published.ProjectId
            : published.ProjectId;
        PropagationSnapshot propagation = PropagationFor(published);
        string? correctionId = published.CorrectionId;
        string? workflowInstanceId = published.WorkflowInstanceId;
        if (published.EventTypeName == CorrectionAcceptedEventType && published.PayloadSourceVersion is > 0)
        {
            correctionId = DaprCorrectionPropagationCoordinator.CorrectionIdFor(published.AggregateId, published.PayloadSourceVersion.Value);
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
            IsDecisionEvent(published.EventTypeName) ? [] : published.Exclusions ?? [],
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
            published.DecidedAt,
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
            published.CorrectionRationale,
            published.CorrectionRationaleRedactionState,
            published.CorrectionActorId,
            published.CorrectionActorType,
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
            audit?.Pending == true ? "operations" : published.ResponsibleOwnerRole,
            audit?.Pending == true ? "retry-status" : decision?.NextAction ?? published.SafeNextAction,
            published.ExternalSender,
            published.StrictnessPolicy,
            decision?.Reason ?? published.RoutingReason ?? audit?.Reason,
            published.ReasonCodes,
            audit?.OperationId,
            audit?.Pending == true,
            decision?.EnvelopeId,
            decision?.CaptureDigest ?? audit?.CaptureDigest,
            decision?.OwnerId,
            decision?.RevisitAt);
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
        if (published.EventTypeName == DecisionResumedEventType) { return LifecycleState.NeedsReview; }
        if (!IsDecisionEvent(published.EventTypeName) && published.LifecycleState is { } lifecycleState)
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
            return LifecycleState.Corrected;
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
            return [new(project, published.ProjectDisplayName, published.ConfidenceScore, 1, published.ReasonCodes ?? [],
                evidence, published.ConfidenceInputs ?? [], true)];
        }

        if (IsCorrectionEvent(published.EventTypeName) && published.CorrectedProjectId is { } corrected)
        {
            AssociationCandidate? target = published.Candidates?.FirstOrDefault(candidate => candidate.ProjectId == corrected);
            if (published.EvidenceRefs is not { Count: > 0 } evidence) { return target is null ? [] : [target with { Rank = 1 }]; }
            // Correction events can carry confidence inputs for the original review set.
            var inputs = (published.ConfidenceInputs ?? []).Where(input => evidence.Any(reference =>
                input.EvidenceReference == reference.EvidenceReference && input.EvidenceFingerprint == reference.EvidenceFingerprint));
            return [new(corrected, target?.DisplayName, published.ConfidenceScore, 1, published.ReasonCodes ?? [],
                evidence, [.. inputs], false)];
        }

        // Historical flattened evidence has no reliable per-candidate provenance.
        if (IsDecisionEvent(published.EventTypeName) && (published.DecisionAudit is null ||
            published.DecisionKind is AssociationDecisionKind.Skip or AssociationDecisionKind.NeedsReview)) { return []; }
        return published.Candidates ?? [];
    }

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
            return new PropagationSnapshot(
                CorrectionPropagationStoreKeys.RequiredM0,
                [],
                [],
                0,
                CorrectionPropagationStoreKeys.RequiredM0.Count,
                null,
                null,
                null,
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
