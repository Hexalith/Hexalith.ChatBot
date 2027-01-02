using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Conversations;

namespace Hexalith.ChatBot.Server.Projections;

internal sealed record ProjectConversationItemView(
    string TenantId,
    string ProjectId,
    string? ProjectDisplayName,
    string ItemId,
    string IntakeId,
    ProjectConversationItemKind Kind,
    ProjectConversationActorKind ActorKind,
    string ActorLabel,
    DateTimeOffset OccurredAt,
    LifecycleState LifecycleState,
    AssociationThresholdBand ThresholdBand,
    double ConfidenceScore,
    string AssociationId,
    string SourceMailboxId,
    string? SourceProviderMessageId,
    string? InternetMessageId,
    string SourceConversationId,
    string? SourceThreadId,
    DateTimeOffset? SourceReceivedAtUtc,
    DateTimeOffset? SourceSentAtUtc,
    DateTimeOffset? SourceCreatedAtUtc,
    string? SourceTimezone,
    string? SourceProvenanceDisplayToken,
    string SourceProvenance,
    string RedactionState,
    string RetentionClass,
    string SchemaVersion,
    long SourceVersion,
    string CorrelationId,
    string? DecisionLabel = null,
    string? SafeNextAction = null,
    string? ParticipantResolutionId = null,
    string? SourceParticipantId = null,
    string? PartyId = null,
    ParticipantResolutionStatus? ParticipantStatus = null,
    ParticipantResolutionBlockedReason? ParticipantBlockedReason = null,
    ProjectConversationParticipantDisplayKind? ParticipantDisplayKind = null,
    string? ParticipantEvidenceReference = null,
    string? ParticipantEvidenceFingerprint = null,
    IReadOnlyList<ParticipantReviewAction>? ParticipantAllowedReviewActions = null,
    string? ParticipantRedactionState = null,
    string? SourceProviderAttachmentId = null,
    string? AttachmentDisplayName = null,
    string? AttachmentContentType = null,
    long? AttachmentSizeInBytes = null,
    ProjectConversationAttachmentStatus? AttachmentCaptureStatus = null,
    ProjectConversationAttachmentStatus? AttachmentStorageStatus = null,
    ProjectConversationAttachmentStatus? AttachmentScanStatus = null,
    string? AttachmentFolderId = null,
    string? AttachmentFileId = null,
    string? AttachmentDuplicateState = null,
    string? AttachmentRetryState = null,
    string? AttachmentAiContextEligibility = null,
    IReadOnlyList<string>? AttachmentAllowedActions = null,
    string? AttachmentRedactionState = null,
    AssociationDecisionKind? DecisionKind = null,
    string? DecisionActorId = null,
    string? DecisionActorType = null,
    DateTimeOffset? DecidedAtUtc = null,
    string? DecisionNoteRedactionState = null,
    string? SurfaceOrigin = null,
    string? PolicySnapshotVersion = null,
    IReadOnlyList<string>? EvidenceReferenceSummary = null,
    AssociationCorrectionKind? CorrectionKind = null,
    string? PriorProjectId = null,
    string? CorrectedProjectId = null,
    string? PredecessorAssociationId = null,
    string? SupersedesAssociationId = null,
    string? SupersededByAssociationId = null,
    string? CorrectionRationaleRedactionState = null,
    string? CorrectionActorId = null,
    string? CorrectionActorType = null,
    DateTimeOffset? CorrectedAtUtc = null,
    string? DownstreamImpactStatus = null,
    string? CorrectionId = null,
    string? WorkflowInstanceId = null,
    IReadOnlyList<string>? RequiredStoreKeys = null,
    IReadOnlyList<string>? CompletedStoreKeys = null,
    IReadOnlyList<string>? FailedStoreKeys = null,
    int? PropagationProgressNumerator = null,
    int? PropagationProgressDenominator = null,
    DateTimeOffset? PropagationStartedAtUtc = null,
    DateTimeOffset? PropagationCompletedAtUtc = null,
    DateTimeOffset? PropagationEstimatedCompletionAtUtc = null,
    string? PropagationStatus = null,
    bool? IsCorrectedContextStale = null,
    string? ResponsibleOwnerRole = null,
    string? ApprovalId = null,
    ApprovalEventKind? ApprovalEventKind = null,
    ApprovalStatus? ApprovalStatus = null,
    ApprovalDecisionKind? ApprovalDecisionKind = null,
    string? ApprovalRequesterId = null,
    string? ApprovalRequesterActorType = null,
    DateTimeOffset? ApprovalRequestedAtUtc = null,
    string? ApprovalDecisionActorId = null,
    string? ApprovalDecisionActorType = null,
    DateTimeOffset? ApprovalDecidedAtUtc = null,
    DateTimeOffset? ApprovalOutcomeAtUtc = null,
    string? ApprovalProposalId = null,
    string? ApprovalSourceMessageId = null,
    string? ApprovalSourceConversationItemId = null,
    string? ApprovalCommandName = null,
    string? ApprovalCommandAllowlistVersion = null,
    RiskClass? ApprovalRiskClass = null,
    IReadOnlyList<string>? ApprovalRiskActionClasses = null,
    AiActionRiskClass? ApprovalAiRiskClass = null,
    IReadOnlyList<string>? ApprovalAiRiskActionClasses = null,
    string? ApprovalAiRiskInputTuple = null,
    string? ApprovalPolicySnapshotId = null,
    string? ApprovalPolicySnapshotVisibility = null,
    IReadOnlyList<string>? ApprovalEvidenceReferences = null,
    IReadOnlyList<ApprovalEvidenceFreshness>? ApprovalEvidenceFreshnessStates = null,
    IReadOnlyList<string>? ApprovalAffectedResourceReferences = null,
    IReadOnlyList<string>? ApprovalRecipientReferences = null,
    string? ApprovalSenderAuthorityClass = null,
    string? ApprovalExpectedPostStateRedactionState = null,
    string? ApprovalActionSummaryRedactionState = null,
    string? ApprovalDecisionRationaleRedactionState = null,
    string? ApprovalAuthorityResult = null,
    string? ApprovalDisabledReason = null,
    string? ApprovalAuditOperationId = null,
    string? ApprovalAuditStatus = null,
    string? ApprovalCommandOutcomeStatus = null,
    string? ApprovalProjectedOutcomeItemId = null,
    string? ApprovalFailureCode = null,
    string? ApprovalRetryability = null,
    string? SupersedesApprovalId = null,
    string? SupersededByApprovalId = null,
    FailureStateKind? FailureStateKind = null,
    FailureStatus? FailureStatus = null,
    string? MessageCatalogCode = null,
    string? MessageCatalogVersion = null,
    string? MessageDetailVisibility = null,
    string? FailureCategory = null,
    string? FailureScope = null,
    string? FailureReasonCode = null,
    string? BlockedReason = null,
    bool? Retryable = null,
    int? RetryCount = null,
    int? MaxRetryCount = null,
    DateTimeOffset? NextRetryAtUtc = null,
    DateTimeOffset? LastRetryAtUtc = null,
    string? RetryOperationId = null,
    string? SupersedesWorkflowInstanceId = null,
    string? SupersededByWorkflowInstanceId = null,
    string? TaskId = null,
    string? OperationId = null,
    string? AuditOperationId = null,
    string? AuditStatus = null,
    string? ClientAction = null,
    string? DuplicateSafetyState = null,
    string? DuplicateSuppressionId = null,
    string? DependencyName = null,
    DateTimeOffset? DegradedUntilUtc = null,
    string? EscalationTargetRole = null,
    string? ReprocessCreatedWorkflowInstanceId = null,
    AiOutcomeKind? AiOutcomeKind = null,
    AiOutcomeStatus? AiOutcomeStatus = null,
    string? AiActorId = null,
    string? AiActorType = null,
    string? AiProposalId = null,
    string? AiRequestId = null,
    string? AiRequesterId = null,
    string? AiSourceConversationItemId = null,
    string? AiSourceMessageId = null,
    string? AiOperationId = null,
    string? AiCorrelationId = null,
    AiActionRiskClass? AiRiskClass = null,
    IReadOnlyList<string>? AiRiskActionClasses = null,
    string? AiPolicyReasonCode = null,
    string? AiClassifierVersion = null,
    string? AiRiskInputTuple = null,
    string? AiRequesterAuthorityClass = null,
    string? AiIndeterminateReason = null,
    string? AiPolicySnapshotId = null,
    string? AiPolicySnapshotVisibility = null,
    string? AiContextPackageId = null,
    string? AiContextPackageVersion = null,
    string? AiContextRedactionState = null,
    IReadOnlyList<string>? AiAuthorizedContextReferences = null,
    IReadOnlyList<string>? AiExcludedContextReasons = null,
    string? AiGeneratedSummaryRedactionState = null,
    string? AiGeneratedContentVisibility = null,
    string? AiCommandName = null,
    string? AiCommandAllowlistVersion = null,
    string? AiApprovalId = null,
    string? AiApprovalStatus = null,
    string? AiExecutionStatus = null,
    string? AiExecutionOutcomeCode = null,
    string? AiAuditOperationId = null,
    string? AiAuditStatus = null,
    string? AiFailureCode = null,
    string? AiRetryability = null,
    string? AiSafeNextAction = null,
    string? SupersedesAiOutcomeId = null,
    string? SupersededByAiOutcomeId = null,
    long? AiResponseSequence = null,
    string? AiResponseProgressState = null,
    string? AiResponseTerminalReason = null,
    string? AiResponseVisibilityState = null,
    bool? AiResponseIsTerminal = null,
    long? AiResponseStartedSourceVersion = null,
    TaskIntentRecord? CapturedTaskIntent = null,
    MailboxAuthenticityMetadata? Authenticity = null,
    MailboxDelegatedSenderSnapshot? DelegatedSender = null,
    MailboxExternalSenderPosture? ExternalSender = null)
{
    public const string CurrentSchemaVersion = "chatbot.project-conversation-item.v1";
    public const string ClassificationKernelVersion = "chatbot.project-conversation-classification.kernel.v1";

    /// <summary>Gets the UTC timestamp when this item version was durably materialized in the projection store.</summary>
    public DateTimeOffset? ProjectedAtUtc { get; init; }

    /// <summary>Gets the immutable source intake event version, distinct from association <see cref="SourceVersion"/>.</summary>
    public long? SourceEmailVersion { get; init; }

    /// <summary>Gets the UTC timestamp when ChatBot captured the mailbox source record.</summary>
    public DateTimeOffset? SourceCapturedAtUtc { get; init; }

    /// <summary>Gets the metadata-only declared media-type essence from source content provenance.</summary>
    public string? SourceContentMediaType { get; init; }

    /// <summary>Gets the metadata-only intake outcome state from the captured source email.</summary>
    public MailboxIntakeOutcomeState? SourceIntakeOutcomeState { get; init; }

    /// <summary>Gets the metadata-only recipient count from the captured source email.</summary>
    public int? SourceRecipientCount { get; init; }

    /// <summary>Gets the participant source role captured at intake time (<c>sender</c> or <c>recipient</c>).</summary>
    public string? ParticipantSourceRole { get; init; }

    /// <summary>Gets the immutable participant resolution or owner version token.</summary>
    public string? ParticipantResolutionVersion { get; init; }

    /// <summary>Gets the immutable surface, worker, or mailbox origin token for this item.</summary>
    public string? ParticipantOrigin { get; init; }

    /// <summary>Safe reason supplied by the attachment projection.</summary>
    public string? AttachmentReasonCode { get; init; }

    /// <summary>Gets the safe AI provider identifier token persisted in metadata-only projection state.</summary>
    public string? AiProviderIdentifier { get; init; }

    /// <summary>Gets the safe AI model identifier token persisted in metadata-only projection state.</summary>
    public string? AiModelIdentifier { get; init; }

    /// <summary>Gets the safe AI model version token persisted in metadata-only projection state.</summary>
    public string? AiModelVersion { get; init; }

    /// <summary>Gets the UTC timestamp when the AI summary or outcome was generated.</summary>
    public DateTimeOffset? AiGeneratedAtUtc { get; init; }

    /// <summary>Gets the immutable metadata-only source fragments linked to this AI entry.</summary>
    public IReadOnlyList<ProjectConversationAiSourceFragment>? AiSourceFragments { get; init; }

    /// <summary>Gets the policy version or snapshot token bound to this AI entry.</summary>
    public string? AiPolicyVersion { get; init; }

    /// <summary>Gets the redaction contract version bound to this AI entry.</summary>
    public string? AiRedactionVersion { get; init; }

    /// <summary>Gets the retention policy version bound to this AI entry.</summary>
    public string? AiRetentionVersion { get; init; }

    /// <summary>Gets the explicit completion state of the AI summary or outcome.</summary>
    public AiSummaryCompletionState? AiSummaryCompletionState { get; init; }

    /// <summary>Gets whether the AI entry reflects a live invocation, A5-blocked state, or conformance fixture.</summary>
    public AiInvocationOrigin? AiInvocationOrigin { get; init; }

    /// <summary>Gets the explicit FR22 AI-outcome category.</summary>
    public AiOutcomeCategory? AiOutcomeCategory { get; init; }

    /// <summary>Gets the safe authority posture token for this AI outcome.</summary>
    public string? AiAuthorityStatus { get; init; }

    /// <summary>Gets the visibility state for model/provider details (<c>authorized</c>, <c>redacted</c>, or <c>unavailable</c>).</summary>
    public string? AiModelDetailVisibility { get; init; }

    /// <summary>Gets the optional BCP-47 language tag (<c>en</c> or <c>fr</c>) for generated summary prose.</summary>
    public string? AiSummaryLanguage { get; init; }

    /// <summary>Gets the safe remediation token when untrusted instructions require source exclusion and a new linked request.</summary>
    public string? AiRemediationAction { get; init; }

    /// <summary>Committed decision slot, unchanged by later propagation events.</summary>
    public string? DecisionSlotId { get; init; }

    /// <summary>Bounded disposition code, never the protected free-text rationale.</summary>
    public string? DecisionReasonCode { get; init; }

    /// <summary>Committed decision identity used to bind authorized annotations on read.</summary>
    public string? DecisionEnvelopeId { get; init; }

    /// <summary>Immutable transitions retained when a current-state row is replaced.</summary>
    public IReadOnlyList<ProjectConversationReviewHistoryEntry>? PreviousReviews { get; init; }

    /// <summary>Metadata-only intent classification marker projected from TaskIntentDetector.</summary>
    public TaskIntentMarkerView? IntentMarker { get; init; }

    /// <summary>Attaches or replaces a metadata-only intent marker monotonically without mutating other state.</summary>
    internal ProjectConversationItemView WithIntentMarker(TaskIntentMarkerView incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        TaskIntentMarkerView sanitized = incoming.StripExcerptTokens();
        if (IntentMarker is { } existing && !ShouldReplaceIntentMarker(existing, sanitized))
        {
            return this;
        }

        return this with { IntentMarker = sanitized };
    }

    /// <summary>Determines whether <paramref name="incoming"/> should replace <paramref name="existing"/> monotonically.</summary>
    internal static bool ShouldReplaceIntentMarker(TaskIntentMarkerView existing, TaskIntentMarkerView incoming)
    {
        if (existing.IsEquivalentTo(incoming))
        {
            return false;
        }

        return incoming.SourceVersion > existing.SourceVersion ||
            (incoming.SourceVersion == existing.SourceVersion &&
             (incoming.EvidenceVersion > existing.EvidenceVersion ||
              (incoming.EvidenceVersion == existing.EvidenceVersion &&
               incoming.EvaluatedAtUtc >= existing.EvaluatedAtUtc)));
    }

    /// <summary>Preserves the preceding metadata when a task changes on a stable conversation row.</summary>
    internal ProjectConversationItemView WithTaskIntent(TaskIntentRecord incoming)
    {
        if (CapturedTaskIntent is not { } previous || previous.SourceVersion == incoming.SourceVersion &&
            previous.TaskIntentId == incoming.TaskIntentId && previous.State == incoming.State && previous.TransitionId == incoming.TransitionId)
        {
            return this with { CapturedTaskIntent = incoming };
        }

        return this with
        {
            PreviousReviews = [.. PreviousReviews ?? [], .. ConversationWorkflowHistory.TaskEntry(previous)],
            CapturedTaskIntent = incoming,
        };
    }

    /// <summary>Retain metadata across updates to the same attachment and source row.</summary>
    internal ProjectConversationItemView PreserveReviews(ProjectConversationItemView? existing)
    {
        if (existing is null || existing.Kind != Kind || existing.IntakeId != IntakeId ||
            existing.AssociationId != AssociationId || existing.ProjectId != ProjectId || existing.TenantId != TenantId)
        {
            return this;
        }

        var history = existing.PreviousReviews;
        if (Kind == ProjectConversationItemKind.Attachment && existing.RedactionState == "metadata_only" &&
            existing.AttachmentRedactionState == "metadata_only" && existing.SourceProviderAttachmentId == SourceProviderAttachmentId &&
            (existing.SourceVersion != SourceVersion || existing.AttachmentScanStatus != AttachmentScanStatus ||
             existing.AttachmentStorageStatus != AttachmentStorageStatus || existing.AttachmentRetryState != AttachmentRetryState))
        {
            history = [.. history ?? [], .. (existing with { AuditOperationId = null }).BuildReviewHistory()];
        }

        return this with
        {
            PreviousReviews = history,
            CapturedTaskIntent = CapturedTaskIntent ?? existing.CapturedTaskIntent,
            IntentMarker = IntentMarker ?? existing.IntentMarker,
        };
    }

    /// <summary>Determines whether two item views are equivalent apart from projection materialization time.</summary>
    public bool IsEquivalentTo(ProjectConversationItemView other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return (this with { ProjectedAtUtc = null }) == (other with { ProjectedAtUtc = null });
    }

    public ProjectConversationItemView WithProjectedAt(ProjectConversationItemView? existing, ISystemClock? clock)
    {
        if (ProjectedAtUtc is not null)
        {
            return this;
        }

        if (existing is { ProjectedAtUtc: { } preserved } && existing.SourceVersion == SourceVersion)
        {
            return this with { ProjectedAtUtc = preserved };
        }

        return clock is not null
            ? this with { ProjectedAtUtc = clock.UtcNow.ToUniversalTime() }
            : this;
    }

    public static string KeyFor(string tenantId, string projectId, string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        return $"{ProjectConversationKeySegment.ProjectItemPrefix(tenantId, projectId)}{ProjectConversationKeySegment.EncodeItemId(itemId)}";
    }

    public static bool ShouldReplace(ProjectConversationItemView existing, ProjectConversationItemView incoming)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        return incoming.SourceVersion >= existing.SourceVersion;
    }

    /// <summary>
    /// Keeps the Started event's applied sequence across later cancelling/failed progress rows so Stop can
    /// compare that exact version instead of a later progress sequence.
    /// </summary>
    public ProjectConversationItemView WithPreservedStartedSourceVersion(ProjectConversationItemView? existing)
    {
        long? started = existing?.AiResponseStartedSourceVersion
            ?? (existing is not null && string.Equals(existing.AiResponseProgressState, "rendering", StringComparison.Ordinal)
                ? existing.SourceVersion
                : (long?)null)
            ?? AiResponseStartedSourceVersion
            ?? (string.Equals(AiResponseProgressState, "rendering", StringComparison.Ordinal) ? SourceVersion : (long?)null);
        return started is > 0 ? this with { AiResponseStartedSourceVersion = started } : this;
    }

    /// <summary>
    /// Returns the conversation's current item (newest by source time, then highest source version)
    /// from the full project item set. Used to derive the header conversation state so it reflects the
    /// whole conversation rather than only the items on the requested page (AC4, correction safety).
    /// </summary>
    public static ProjectConversationItemView? LatestOf(IEnumerable<ProjectConversationItemView> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items
            .OrderByDescending(static item => item.OccurredAt)
            .ThenByDescending(static item => item.SourceVersion)
            .FirstOrDefault();
    }

    public ProjectConversationItemView WithSourceEmail(ProjectConversationSourceEmailView source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!string.Equals(TenantId, source.TenantId, StringComparison.Ordinal) ||
            !string.Equals(IntakeId, source.IntakeId, StringComparison.Ordinal))
        {
            return this;
        }

        if (!IsSourceEmailEnrichableKind(Kind))
        {
            return this;
        }

        if (SourceEmailVersion is { } existingSourceVersion && source.SourceVersion < existingSourceVersion)
        {
            return this;
        }

        return this with
        {
            SourceProviderMessageId = source.SourceProviderMessageId,
            InternetMessageId = source.InternetMessageId,
            SourceReceivedAtUtc = source.SourceReceivedAtUtc,
            SourceSentAtUtc = source.SourceSentAtUtc,
            SourceCreatedAtUtc = source.SourceCreatedAtUtc,
            SourceTimezone = source.SourceTimezone,
            SourceProvenanceDisplayToken = source.SourceProvenanceDisplayToken,
            SourceEmailVersion = source.SourceVersion,
            SourceCapturedAtUtc = source.CapturedAtUtc,
            SourceContentMediaType = source.ContentProvenance?.ContentMediaType,
            SourceIntakeOutcomeState = source.IntakeOutcomeState,
            SourceRecipientCount = source.RecipientCount,
            CorrelationId = string.IsNullOrWhiteSpace(CorrelationId) ? source.CorrelationId : CorrelationId,
            Authenticity = source.Authenticity,
            DelegatedSender = source.DelegatedSender,
            ExternalSender = source.ExternalSender,
        };
    }

    public ProjectConversationItemStatusSummary BuildStatusSummary()
        => new(
        [
            BuildAssociationFacet(),
            BuildAttachmentFacet(),
            BuildTaskFacet(),
            BuildApprovalFacet(),
            BuildCommandFacet(),
            BuildFailureFacet(),
            BuildRetryFacet(),
            BuildNextActionFacet(),
        ]);

    public ProjectConversationItemClassification BuildClassification()
    {
        if (IntentMarker is { } marker)
        {
            bool isRestricted = IsRestrictedMarkerRedaction(marker.RedactionState) ||
                IsRestrictedMarkerRedaction(RedactionState) ||
                marker.EvaluationState == TaskIntentEvaluationState.Redacted;
            bool isStaleContext = IsCorrectedContextStale == true ||
                LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed;
            bool isExplicitFailure = marker.EvaluationState is TaskIntentEvaluationState.DetectorUnavailable
                or TaskIntentEvaluationState.ProviderUnavailable
                or TaskIntentEvaluationState.DetectorFailure
                or TaskIntentEvaluationState.SourceVersionMismatch
                or TaskIntentEvaluationState.MalformedOffsets;
            bool hasInvalidOffsets = !isRestricted &&
                !isExplicitFailure &&
                !Governance.IntentDetection.TaskIntentOffsetValidator.AreOffsetsStructurallyValid(marker.EvaluationState, marker.EvidenceOffsets);

            TaskIntentEvaluationState effectiveState = isRestricted
                ? TaskIntentEvaluationState.Redacted
                : hasInvalidOffsets
                    ? TaskIntentEvaluationState.MalformedOffsets
                    : !isExplicitFailure && isStaleContext
                        ? TaskIntentEvaluationState.SourceVersionMismatch
                        : marker.EvaluationState;
            bool isFailureOrStale = effectiveState is TaskIntentEvaluationState.DetectorUnavailable
                or TaskIntentEvaluationState.ProviderUnavailable
                or TaskIntentEvaluationState.DetectorFailure
                or TaskIntentEvaluationState.SourceVersionMismatch
                or TaskIntentEvaluationState.MalformedOffsets;
            TaskIntentCategory? effectiveCategory = effectiveState == TaskIntentEvaluationState.Classified ? marker.Category : null;
            bool actionable = effectiveCategory is TaskIntentCategory.RequestInformation
                or TaskIntentCategory.RequestAction
                or TaskIntentCategory.RequestDecision;
            string effectiveRedaction = isRestricted
                ? "redacted"
                : isFailureOrStale
                    ? "unavailable"
                    : SafeMarkerRedaction(marker.RedactionState);
            string effectiveReasonCode = isRestricted
                ? Governance.IntentDetection.TaskIntentDetectorReasonCodes.RedactedSource
                : hasInvalidOffsets
                    ? Governance.IntentDetection.TaskIntentDetectorReasonCodes.MalformedOffsets
                    : !isExplicitFailure && isStaleContext
                        ? Governance.IntentDetection.TaskIntentDetectorReasonCodes.SourceVersionMismatch
                        : marker.ReasonCode;
            string effectiveGuidanceCode = isRestricted
                ? Governance.IntentDetection.TaskIntentSafeGuidanceCodes.RedactedSourceRestricted
                : hasInvalidOffsets || (!isExplicitFailure && isStaleContext)
                    ? Governance.IntentDetection.TaskIntentSafeGuidanceCodes.RefreshAndInspectSource
                    : marker.SafeGuidanceCode;
            ProjectConversationIntentEvidence[]? metadataOffsets = isRestricted || isFailureOrStale || marker.EvidenceOffsets.Count == 0
                ? null
                : marker.EvidenceOffsets
                    .Select(static offset => new ProjectConversationIntentEvidence(
                        offset.EvidenceReference,
                        offset.StartOffset!.Value,
                        offset.EndOffset!.Value,
                        "metadata_only"))
                    .ToArray();
            string[] evidenceIds = isRestricted || isFailureOrStale
                ? []
                : marker.EvidenceOffsets
                    .Select(static offset => offset.EvidenceReference)
                    .Where(static reference => !string.IsNullOrWhiteSpace(reference))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray();

            return new ProjectConversationItemClassification(
                actionable ? ProjectConversationClassificationKind.Actionable : ProjectConversationClassificationKind.Informational,
                marker.DetectorVersion,
                isRestricted || isFailureOrStale ? 0.0 : marker.ConfidenceScore,
                effectiveReasonCode,
                evidenceIds,
                effectiveRedaction)
            {
                IntentCategory = effectiveCategory,
                EvaluationState = effectiveState,
                DetectorVersion = marker.DetectorVersion,
                DetectorArtifactId = marker.DetectorArtifactId,
                EvaluatedAtUtc = marker.EvaluatedAtUtc,
                SourceMessageId = isRestricted ? null : marker.SourceMessageId,
                SourceMessageVersion = marker.SourceVersion,
                EvidenceVersion = marker.EvidenceVersion,
                SourceProvenance = marker.SourceProvenance,
                RetentionClass = marker.RetentionClass,
                CorrelationId = marker.CorrelationId,
                EvidenceOffsets = metadataOffsets is { Length: > 0 } ? metadataOffsets : null,
                SafeGuidanceCode = effectiveGuidanceCode,
            };
        }

        ProjectConversationClassificationKind kind = IsActionable() ? ProjectConversationClassificationKind.Actionable : ProjectConversationClassificationKind.Informational;
        return new ProjectConversationItemClassification(
            kind,
            ClassificationKernelVersion,
            ConfidenceScore,
            kind is ProjectConversationClassificationKind.Actionable
                ? "conversation_item_actionable"
                : "conversation_item_informational",
            SafeEvidenceIds(),
            SafeRedactionState());
    }

    public ProjectConversationDetectedIntent? BuildDetectedIntent()
    {
        if (CapturedTaskIntent is not null)
        {
            return new ProjectConversationDetectedIntent(
                CapturedTaskIntent.DetectedIntentSummary,
                CapturedTaskIntent.DetectedActionKind,
                CapturedTaskIntent.SourceEvidenceOffsets
                    .Select(static evidence => evidence.EvidenceReference)
                    .Where(static evidence => !string.IsNullOrWhiteSpace(evidence))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                CapturedTaskIntent.SafeNextAction ?? "review-task-intent",
                CapturedTaskIntent.ReasonCode,
                CapturedTaskIntent.RedactionState);
        }

        if (IntentMarker is { } marker)
        {
            if (IsRestrictedMarkerRedaction(marker.RedactionState) ||
                IsRestrictedMarkerRedaction(RedactionState) ||
                IsCorrectedContextStale == true ||
                LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
                marker.EvaluationState != TaskIntentEvaluationState.Classified ||
                marker.Category is null or TaskIntentCategory.Informational ||
                !Governance.IntentDetection.TaskIntentOffsetValidator.AreOffsetsStructurallyValid(marker.EvaluationState, marker.EvidenceOffsets))
            {
                return null;
            }

            ProjectConversationDetectedActionKind markerActionKind = marker.Category.Value switch
            {
                TaskIntentCategory.RequestDecision => ProjectConversationDetectedActionKind.RequestDecision,
                TaskIntentCategory.RequestInformation => ProjectConversationDetectedActionKind.RequestInformation,
                TaskIntentCategory.RequestAction => ProjectConversationDetectedActionKind.RequestAction,
                _ => ProjectConversationDetectedActionKind.InformOnly,
            };
            string[] evidenceIds = marker.EvidenceOffsets
                .Select(static offset => offset.EvidenceReference)
                .Where(static reference => !string.IsNullOrWhiteSpace(reference))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            return new ProjectConversationDetectedIntent(
                $"intent:{WireToken(markerActionKind)}",
                markerActionKind,
                evidenceIds,
                "review-intent-evidence",
                marker.ReasonCode,
                SafeMarkerRedaction(marker.RedactionState));
        }

        if (!IsActionable())
        {
            return null;
        }

        string safeNextAction = ResolvedSafeNextAction();
        ProjectConversationDetectedActionKind actionKind = DetectedActionKindFor(safeNextAction);
        return new ProjectConversationDetectedIntent(
            $"intent:{actionKind switch
            {
                ProjectConversationDetectedActionKind.RequestDecision => "review-decision",
                ProjectConversationDetectedActionKind.RequestInformation => "request-information",
                ProjectConversationDetectedActionKind.RequestAction => "perform-safe-action",
                _ => "inform-only",
            }}",
            actionKind,
            SafeEvidenceIds(),
            safeNextAction,
            $"detected_intent_{WireToken(actionKind).Replace("-", "_", StringComparison.Ordinal)}",
            SafeRedactionState());
    }

    private static bool IsRestrictedMarkerRedaction(string? state)
        => string.Equals(state, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit-only", StringComparison.OrdinalIgnoreCase);

    private static string SafeMarkerRedaction(string? state)
        => state switch
        {
            "metadata_only" => "metadata_only",
            "redacted" or "audit_only" or "audit-only" or "unauthorized" => "redacted",
            _ => "unavailable",
        };

    public ProjectConversationAiSummaryProvenance? BuildAiSummaryProvenance(
        Queries.AiSummaryReadEnrichment? enrichment = null,
        Governance.AiMediation.IA5ProviderGateEvaluator? a5GateEvaluator = null)
    {
        if (Kind is not ProjectConversationItemKind.AiOutcome)
        {
            return null;
        }

        if (enrichment is not null)
        {
            return new ProjectConversationAiSummaryProvenance(
                enrichment.GeneratedBy,
                enrichment.GeneratedAtUtc,
                enrichment.SourceEvidenceIds,
                enrichment.ContextPackageId,
                enrichment.ContextPackageVersion,
                enrichment.RedactionState)
            {
                ProviderIdentifier = enrichment.ProviderIdentifier,
                ModelIdentifier = enrichment.ModelIdentifier,
                ModelVersion = enrichment.ModelVersion,
                SourceFragments = enrichment.SourceFragments.Count > 0 ? enrichment.SourceFragments : null,
                PolicyVersion = enrichment.PolicyVersion,
                RedactionVersion = enrichment.RedactionVersion,
                RetentionVersion = enrichment.RetentionVersion,
                CompletionState = enrichment.CompletionState,
                InvocationOrigin = enrichment.InvocationOrigin,
                OutcomeCategory = enrichment.OutcomeCategory,
                AuthorityStatus = enrichment.AuthorityStatus,
                SafeReasonCode = enrichment.SafeReasonCode,
                SummaryText = enrichment.SummaryText,
                SummaryLanguage = enrichment.SummaryLanguage,
                IsCommittedProjectMessage = enrichment.IsCommittedProjectMessage,
                ReplacesSourceAuthority = enrichment.ReplacesSourceAuthority,
                RemediationAction = enrichment.RemediationAction,
            };
        }

        IReadOnlyList<string> sourceEvidenceIds = SafeEvidenceIds();
        IReadOnlyList<ProjectConversationAiSourceFragment> fragments = ResolveEffectiveSourceFragments(sourceEvidenceIds);
        bool hideModelDetail = IsUnavailableReferenceStatus(AiModelDetailVisibility) ||
            string.Equals(AiModelDetailVisibility, "restricted", StringComparison.OrdinalIgnoreCase);
        string? providerId = hideModelDetail ? null : AiProviderIdentifier;
        string? modelId = hideModelDetail ? null : AiModelIdentifier;
        string? modelVersion = hideModelDetail ? null : AiModelVersion;
        string generatedBy = FormatGeneratedBy(providerId, modelId, modelVersion);

        Governance.AiMediation.A5ProviderGateAssessment a5Assessment = (a5GateEvaluator ?? Governance.AiMediation.OpenA5ProviderGateEvaluator.Instance)
            .Evaluate(TenantId, ProjectId ?? "unavailable", OccurredAt);
        AiInvocationOrigin invocationOrigin = AiOutcomeProjectionTranslator.ResolveInvocationOrigin(
            AiInvocationOrigin,
            AiProviderIdentifier,
            AiFailureCode,
            a5Assessment);
        AiSummaryCompletionState completionState = ResolveDefaultCompletionState(invocationOrigin);
        AiOutcomeCategory outcomeCategory = ResolveDefaultOutcomeCategory();
        string redactionState = NormalizeProvenanceRedactionState(
            FirstNonBlank(AiGeneratedSummaryRedactionState, AiGeneratedContentVisibility, AiContextRedactionState, RedactionState));

        return new ProjectConversationAiSummaryProvenance(
            generatedBy,
            AiGeneratedAtUtc ?? OccurredAt,
            sourceEvidenceIds,
            IsUnavailableReferenceStatus(AiContextRedactionState) ? null : AiContextPackageId,
            IsUnavailableReferenceStatus(AiContextRedactionState) ? null : AiContextPackageVersion,
            redactionState)
        {
            ProviderIdentifier = providerId,
            ModelIdentifier = modelId,
            ModelVersion = modelVersion,
            SourceFragments = fragments.Count > 0 ? fragments : null,
            PolicyVersion = AiPolicyVersion ?? AiPolicySnapshotId,
            RedactionVersion = AiRedactionVersion ?? "chatbot.redaction.v1",
            RetentionVersion = AiRetentionVersion ?? RetentionClass,
            CompletionState = completionState,
            InvocationOrigin = invocationOrigin,
            OutcomeCategory = outcomeCategory,
            AuthorityStatus = ResolveDefaultAuthorityStatus(),
            SafeReasonCode = FirstNonBlank(AiFailureCode, AiIndeterminateReason, AiPolicyReasonCode, AiExecutionOutcomeCode),
            SummaryText = null,
            SummaryLanguage = AiSummaryLanguage,
            IsCommittedProjectMessage = false,
            ReplacesSourceAuthority = false,
            RemediationAction = AiRemediationAction ??
                (string.Equals(AiFailureCode, Contracts.Messages.ChatBotRefusalReasonCodes.UntrustedInstructionDetected, StringComparison.Ordinal)
                    ? Governance.AiMediation.UntrustedInstructionGuard.LinkedRequestRemediationToken
                    : null),
        };
    }

    internal static string FormatGeneratedBy(string? providerIdentifier, string? modelIdentifier, string? modelVersion)
    {
        string? head = !string.IsNullOrWhiteSpace(providerIdentifier) && !string.IsNullOrWhiteSpace(modelIdentifier)
            ? $"{providerIdentifier}/{modelIdentifier}"
            : FirstNonBlank(modelIdentifier, providerIdentifier);
        if (string.IsNullOrWhiteSpace(head))
        {
            return "unavailable";
        }

        return string.IsNullOrWhiteSpace(modelVersion) || string.Equals(modelVersion, "none", StringComparison.OrdinalIgnoreCase)
            ? head
            : $"{head}+{modelVersion}";
    }

    internal IReadOnlyList<ProjectConversationAiSourceFragment> ResolveEffectiveSourceFragments(IReadOnlyList<string> fallbackIds)
    {
        IReadOnlyList<ProjectConversationAiSourceFragment> enforced =
            Governance.AiMediation.UntrustedInstructionGuard.Instance.EnforceImmutableFragmentBoundaries(AiSourceFragments);
        if (enforced.Count > 0)
        {
            return enforced;
        }

        return fallbackIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(id => new ProjectConversationAiSourceFragment(
                id,
                AiContextFragmentOrigin.RetrievedProjectContext,
                AiContextTrustClass.UntrustedData,
                AiInstructionDataBoundary.DataOnly,
                NormalizeProvenanceRedactionState(AiContextRedactionState ?? RedactionState),
                "retrieved-project-context-manifest")
            {
                SourceVersion = SourceVersion,
                FreshnessState = IsCorrectedContextStale == true ? SourceEvidenceFreshness.Stale : SourceEvidenceFreshness.Fresh,
                ObservedAtUtc = OccurredAt.ToUniversalTime(),
            })
            .ToArray();
    }

    internal AiSummaryCompletionState ResolveDefaultCompletionState(AiInvocationOrigin invocationOrigin)
    {
        if (IsCorrectedContextStale == true ||
            AiOutcomeKind == Contracts.Enums.AiOutcomeKind.CorrectedContextInvalidated ||
            AiOutcomeStatus == Contracts.Enums.AiOutcomeStatus.Invalidated)
        {
            return Contracts.Enums.AiSummaryCompletionState.Stale;
        }

        if (!string.IsNullOrWhiteSpace(SupersededByAiOutcomeId))
        {
            return Contracts.Enums.AiSummaryCompletionState.Superseded;
        }

        if (string.Equals(AiGeneratedSummaryRedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(AiGeneratedContentVisibility, "redacted", StringComparison.OrdinalIgnoreCase))
        {
            return Contracts.Enums.AiSummaryCompletionState.Redacted;
        }

        if (AiSummaryCompletionState is { } explicitState && Enum.IsDefined(explicitState))
        {
            return explicitState;
        }

        if (string.Equals(AiResponseProgressState, "rendering", StringComparison.OrdinalIgnoreCase) ||
            AiResponseIsTerminal == false ||
            AiOutcomeStatus == Contracts.Enums.AiOutcomeStatus.Executing)
        {
            return Contracts.Enums.AiSummaryCompletionState.Partial;
        }

        if (AiOutcomeStatus is Contracts.Enums.AiOutcomeStatus.Failed or Contracts.Enums.AiOutcomeStatus.Denied or Contracts.Enums.AiOutcomeStatus.Blocked)
        {
            return invocationOrigin == Contracts.Enums.AiInvocationOrigin.A5Blocked &&
                string.Equals(AiFailureCode, "ai_provider_disabled", StringComparison.OrdinalIgnoreCase)
                    ? Contracts.Enums.AiSummaryCompletionState.Unavailable
                    : Contracts.Enums.AiSummaryCompletionState.Failed;
        }

        return AiOutcomeStatus == Contracts.Enums.AiOutcomeStatus.Succeeded
            ? Contracts.Enums.AiSummaryCompletionState.Complete
            : Contracts.Enums.AiSummaryCompletionState.Unavailable;
    }

    internal AiOutcomeCategory ResolveDefaultOutcomeCategory()
    {
        if (AiOutcomeCategory is { } explicitCategory && Enum.IsDefined(explicitCategory))
        {
            return explicitCategory;
        }

        if (AiOutcomeKind is Contracts.Enums.AiOutcomeKind.Denial or Contracts.Enums.AiOutcomeKind.Refusal ||
            AiOutcomeStatus is Contracts.Enums.AiOutcomeStatus.Denied or Contracts.Enums.AiOutcomeStatus.Blocked)
        {
            return Contracts.Enums.AiOutcomeCategory.DeniedRequest;
        }

        if (AiOutcomeKind == Contracts.Enums.AiOutcomeKind.ExecutionFailed ||
            AiOutcomeStatus == Contracts.Enums.AiOutcomeStatus.Failed)
        {
            return Contracts.Enums.AiOutcomeCategory.FailedRequest;
        }

        if (AiOutcomeKind is Contracts.Enums.AiOutcomeKind.Proposal or Contracts.Enums.AiOutcomeKind.ApprovalLinked ||
            AiOutcomeStatus is Contracts.Enums.AiOutcomeStatus.Proposed or Contracts.Enums.AiOutcomeStatus.PendingApproval)
        {
            return Contracts.Enums.AiOutcomeCategory.Proposal;
        }

        if (AiOutcomeKind is Contracts.Enums.AiOutcomeKind.ExecutionSucceeded or Contracts.Enums.AiOutcomeKind.OutcomeRecorded &&
            AiOutcomeStatus == Contracts.Enums.AiOutcomeStatus.Succeeded)
        {
            return AiRiskClass == AiActionRiskClass.LowRisk ||
                string.Equals(AiExecutionOutcomeCode, "low-risk-assistance-generated", StringComparison.OrdinalIgnoreCase)
                    ? Contracts.Enums.AiOutcomeCategory.AllowedResponse
                    : Contracts.Enums.AiOutcomeCategory.CompletedExecution;
        }

        return Contracts.Enums.AiOutcomeCategory.Proposal;
    }

    internal string ResolveDefaultAuthorityStatus()
        => FirstNonBlank(
            AiAuthorityStatus,
            AiApprovalStatus is not null ? $"approval:{AiApprovalStatus}" : null,
            AiOutcomeStatus switch
            {
                Contracts.Enums.AiOutcomeStatus.PendingApproval or Contracts.Enums.AiOutcomeStatus.Proposed => "awaiting-human-approval",
                Contracts.Enums.AiOutcomeStatus.Approved => "human-approved",
                Contracts.Enums.AiOutcomeStatus.Denied or Contracts.Enums.AiOutcomeStatus.Blocked => "authority-denied-or-blocked",
                Contracts.Enums.AiOutcomeStatus.Invalidated => "invalidated-by-correction",
                Contracts.Enums.AiOutcomeStatus.Succeeded when AiRiskClass == AiActionRiskClass.LowRisk => "low-risk-policy-allowed",
                Contracts.Enums.AiOutcomeStatus.Succeeded => "human-approved-execution",
                _ => "non-authoritative-ai",
            }) ?? "non-authoritative-ai";

    private static string NormalizeProvenanceRedactionState(string? raw)
        => raw?.Trim().ToLowerInvariant() switch
        {
            "metadata_only" => "metadata_only",
            "redacted" or "audit_only" or "audit-only" or "unauthorized" => "redacted",
            _ => "unavailable",
        };

    public AiResponseProgress? BuildAiResponseProgress()
    {
        if (Kind is not ProjectConversationItemKind.AiOutcome ||
            string.IsNullOrWhiteSpace(ProjectId) ||
            string.IsNullOrWhiteSpace(SourceConversationId) ||
            string.IsNullOrWhiteSpace(AiResponseProgressState) ||
            AiResponseSequence is not > 0 ||
            !Enum.TryParse(AiResponseProgressState.Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true, out AiResponseProgressState progressState))
        {
            return null;
        }

        string responseId = FirstNonBlank(AiProposalId, AiRequestId, AiOperationId, AssociationId) ?? ItemId;
        string generationId = FirstNonBlank(AiOperationId, AiRequestId, AiProposalId) ?? responseId;
        AiResponseTerminalReason terminalReason = Enum.TryParse(
            (AiResponseTerminalReason ?? "none").Replace("-", string.Empty, StringComparison.Ordinal),
            ignoreCase: true,
            out AiResponseTerminalReason parsedReason)
                ? parsedReason
                : Hexalith.ChatBot.Contracts.Enums.AiResponseTerminalReason.None;

        return new AiResponseProgress(
            ProjectId,
            SourceConversationId,
            responseId,
            generationId,
            AiCorrelationId ?? CorrelationId,
            SourceVersion,
            AiResponseSequence.Value,
            progressState,
            terminalReason,
            ResolvedSafeNextAction(),
            SafeRedactionState(),
            FirstNonBlank(AiResponseVisibilityState, AiGeneratedContentVisibility, AiContextRedactionState) ?? "metadata_only",
            AiResponseIsTerminal ?? IsTerminalAiResponse(progressState))
        {
            StateOwnerAggregateId = SourceConversationId,
            StartedSourceVersion = (AiResponseIsTerminal ?? IsTerminalAiResponse(progressState))
                ? null
                : AiResponseStartedSourceVersion ?? (progressState is Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Rendering ? SourceVersion : null),
            RecoveryDeadlineUtc = OccurredAt.AddMinutes(2).AddSeconds(5),
        };
    }

    public IReadOnlyList<ProjectConversationReviewHistoryEntry> BuildReviewHistory()
    {
        ProjectConversationReviewHistoryEntry? entry = Kind switch
        {
            ProjectConversationItemKind.SystemDecision => BuildDecisionReviewEntry(),
            ProjectConversationItemKind.ApprovalEvent => BuildApprovalReviewEntry(),
            ProjectConversationItemKind.AiOutcome => BuildAiOutcomeReviewEntry(),
            ProjectConversationItemKind.FailureState => BuildFailureReviewEntry(),
            ProjectConversationItemKind.Attachment => BuildAttachmentReviewEntry(),
            ProjectConversationItemKind.Participant => BuildParticipantReviewEntry(),
            ProjectConversationItemKind.EmailDerived => BuildEmailReviewEntry(),
            _ => null,
        };

        return entry is null ? [] : [ConversationWorkflowHistory.Describe(this, entry)];
    }

    private ProjectConversationItemStatusFacet BuildAssociationFacet()
        => new(
            "association",
            HealthFromLifecycle(LifecycleState),
            WireToken(LifecycleState),
            LifecycleState is LifecycleState.Failed ? "association_context_unavailable" : "association_decision_accepted",
            ResolvedSafeNextAction(),
            SafeMetadataIds: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["associationId"] = AssociationId,
            });

    private ProjectConversationAttachmentStatus? AttachmentState
        => AttachmentScanStatus is not (null or ProjectConversationAttachmentStatus.Pending or ProjectConversationAttachmentStatus.Captured)
            ? AttachmentScanStatus
            : AttachmentStorageStatus is not (null or ProjectConversationAttachmentStatus.Captured)
                ? AttachmentStorageStatus
                : AttachmentScanStatus ?? AttachmentStorageStatus ?? AttachmentCaptureStatus;

    private ProjectConversationItemStatusFacet BuildAttachmentFacet()
    {
        string? state = AttachmentState is { } status ? WireToken(status) : null;
        return new ProjectConversationItemStatusFacet(
            "attachment",
            state is null ? ChatBotHealthStatus.Unknown : HealthFromAttachmentState(state),
            state ?? "not-applicable",
            state is null ? "status_attachment_not_applicable" : "status_attachment_available",
            ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(
                ("attachmentId", SourceProviderAttachmentId),
                ("folderId", AttachmentFolderId),
                ("fileId", AttachmentFileId)),
            NotApplicable: state is null);
    }

    private ProjectConversationItemStatusFacet BuildTaskFacet()
    {
        if (CapturedTaskIntent is null)
        {
            return new ProjectConversationItemStatusFacet(
            "task",
            ChatBotHealthStatus.Unknown,
            "unknown",
            "status_task_unknown",
            "none");
        }

        string state = WireToken(CapturedTaskIntent.State);
        bool terminal = CapturedTaskIntent.State is TaskIntentState.Converted or
            TaskIntentState.NotActionable or
            TaskIntentState.Duplicate or
            TaskIntentState.AlreadyHandled or
            TaskIntentState.OutOfScope;
        return new ProjectConversationItemStatusFacet(
            "task",
            terminal ? ChatBotHealthStatus.Healthy : ChatBotHealthStatus.Degraded,
            state,
            CapturedTaskIntent.ReasonCode,
            CapturedTaskIntent.SafeNextAction ?? "review-task-intent",
            SafeMetadataIds: SafeIds(
                ("taskIntentId", CapturedTaskIntent.TaskIntentId),
                ("proposalId", CapturedTaskIntent.ConvertedProposalId),
                ("predecessorTaskIntentId", CapturedTaskIntent.DuplicatePredecessorTaskIntentId)),
            OperationId: CapturedTaskIntent.AuditOperationId ?? CapturedTaskIntent.TransitionId,
            AuditStatus: CapturedTaskIntent.AuditOperationId is null ? null : "recorded",
            CorrelationId: CapturedTaskIntent.CorrelationId,
            TerminalReasonCode: terminal ? CapturedTaskIntent.ReasonCode : null);
    }

    private ProjectConversationItemStatusFacet BuildApprovalFacet()
    {
        string? state = ApprovalStatus is null ? null : WireToken(ApprovalStatus.Value);
        return new ProjectConversationItemStatusFacet(
            "approval",
            state is null ? ChatBotHealthStatus.Unknown : HealthFromApprovalState(state),
            state ?? "not-applicable",
            state is null ? "status_approval_not_applicable" : "status_approval_available",
            ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(
                ("approvalId", ApprovalId),
                ("proposalId", ApprovalProposalId),
                ("projectedOutcomeItemId", ApprovalProjectedOutcomeItemId)),
            NotApplicable: state is null,
            OperationId: ApprovalAuditOperationId,
            AuditStatus: ApprovalAuditStatus,
            ResponsibleOwnerRole: ResponsibleOwnerRole);
    }

    private ProjectConversationItemStatusFacet BuildCommandFacet()
    {
        string? operationId = FirstNonBlank(OperationId, AiOperationId, ApprovalAuditOperationId, AuditOperationId);
        string? completionStatus = FirstNonBlank(ApprovalCommandOutcomeStatus, AiExecutionStatus, FailureStatus is null ? null : WireToken(FailureStatus.Value));
        string sourceState = IsCorrectedContextStale == true ? "stale"
            : SourceProvenance == "ui-composer" ? "accepted-projection-pending"
            : LifecycleState == LifecycleState.Proposed || ConversationWorkflowHistory.IsAcceptance(completionStatus)
                ? "accepted-projection-pending"
                : completionStatus ?? (operationId is null ? "not-applicable" : "waiting");
        if (sourceState is "accepted-projection-pending" or "stale")
        {
            completionStatus = sourceState;
        }

        return new ProjectConversationItemStatusFacet(
            "command",
            operationId is null ? ChatBotHealthStatus.Unknown : HealthFromCommandState(sourceState),
            sourceState,
            operationId is null ? "status_command_not_applicable" : sourceState == "accepted-projection-pending"
                ? "operation_projection_pending" : "status_command_available",
            sourceState == "accepted-projection-pending" ? "wait-for-projection" : ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(("operationId", operationId), ("taskId", TaskId)),
            NotApplicable: operationId is null,
            OperationId: operationId,
            CompletionStatus: completionStatus,
            ProjectionStatus: sourceState,
            AuditStatus: FirstNonBlank(AuditStatus, AiAuditStatus, ApprovalAuditStatus),
            CorrelationId: FirstNonBlank(AiCorrelationId, CorrelationId),
            RetryCount: RetryCount,
            TerminalReasonCode: FirstNonBlank(FailureReasonCode, ApprovalFailureCode, AiFailureCode),
            ResponsibleOwnerRole: ResponsibleOwnerRole,
            DuplicateSafetyState: DuplicateSafetyState);
    }

    private ProjectConversationItemStatusFacet BuildFailureFacet()
    {
        string? state = FailureStateKind is null
            ? FailureStatus is null ? null : WireToken(FailureStatus.Value)
            : WireToken(FailureStateKind.Value);
        string? healthState = FailureStatus is null ? state : WireToken(FailureStatus.Value);
        return new ProjectConversationItemStatusFacet(
            "failure",
            state is null ? ChatBotHealthStatus.Healthy : HealthFromFailureState(healthState ?? state),
            state ?? "none",
            state is null ? "status_failure_none" : (MessageCatalogCode ?? "failed_command"),
            ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(("operationId", OperationId), ("workflowInstanceId", WorkflowInstanceId)),
            NotApplicable: state is null,
            OperationId: OperationId,
            AuditStatus: AuditStatus,
            CorrelationId: CorrelationId,
            RetryCount: RetryCount,
            TerminalReasonCode: FailureReasonCode,
            DuplicateSafetyState: DuplicateSafetyState);
    }

    private ProjectConversationItemStatusFacet BuildRetryFacet()
    {
        string? failureRetryState = FailureStateKind is { } failureStateKind && IsFailureRetryState(failureStateKind)
            ? WireToken(failureStateKind)
            : null;
        bool hasRetry = Retryable is not null ||
            RetryCount is not null ||
            RetryOperationId is not null ||
            failureRetryState is not null ||
            !string.IsNullOrWhiteSpace(AttachmentRetryState);
        string state = FirstNonBlank(AttachmentRetryState, failureRetryState, RetryOperationId is not null ? "retry-accepted" : null, Retryable is true ? "retryable" : null) ?? "none";
        return new ProjectConversationItemStatusFacet(
            "retry",
            hasRetry ? HealthFromRetryState(state, Retryable) : ChatBotHealthStatus.Healthy,
            state,
            hasRetry ? "status_retry_available" : "status_retry_none",
            ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(("retryOperationId", RetryOperationId)),
            NotApplicable: !hasRetry,
            OperationId: RetryOperationId,
            RetryCount: RetryCount,
            DuplicateSafetyState: DuplicateSafetyState);
    }

    private ProjectConversationItemStatusFacet BuildNextActionFacet()
        => new(
            "next-action",
            string.Equals(ResolvedSafeNextAction(), "none", StringComparison.OrdinalIgnoreCase) ? ChatBotHealthStatus.Healthy : HealthFromLifecycle(LifecycleState),
            ResolvedSafeNextAction(),
            $"next_action_{ResolvedSafeNextAction().Replace("-", "_", StringComparison.Ordinal)}",
            ResolvedSafeNextAction(),
            SafeMetadataIds: SafeIds(("ownerRole", ResponsibleOwnerRole), ("escalationTargetRole", EscalationTargetRole)));

    private string ResolvedSafeNextAction()
        => FirstNonBlank(AiSafeNextAction, SafeNextAction, ClientAction) ?? "none";

    private bool IsActionable()
        => !string.Equals(ResolvedSafeNextAction(), "none", StringComparison.OrdinalIgnoreCase) ||
            LifecycleState is LifecycleState.NeedsReview or LifecycleState.Failed or LifecycleState.Deferred or LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            ApprovalStatus is Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Pending or Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.RevisionRequested ||
            FailureStateKind is not null ||
            ParticipantAllowedReviewActions is { Count: > 0 } ||
            AttachmentAllowedActions is { Count: > 0 };

    private static ProjectConversationDetectedActionKind DetectedActionKindFor(string safeNextAction)
    {
        if (string.Equals(safeNextAction, "none", StringComparison.OrdinalIgnoreCase))
        {
            return ProjectConversationDetectedActionKind.InformOnly;
        }

        if (safeNextAction.Contains("review", StringComparison.OrdinalIgnoreCase) ||
            safeNextAction.Contains("approval", StringComparison.OrdinalIgnoreCase) ||
            safeNextAction.Contains("decision", StringComparison.OrdinalIgnoreCase))
        {
            return ProjectConversationDetectedActionKind.RequestDecision;
        }

        if (safeNextAction.Contains("wait", StringComparison.OrdinalIgnoreCase) ||
            safeNextAction.Contains("inspect", StringComparison.OrdinalIgnoreCase))
        {
            return ProjectConversationDetectedActionKind.RequestInformation;
        }

        return ProjectConversationDetectedActionKind.RequestAction;
    }

    private IReadOnlyList<string> SafeEvidenceIds()
    {
        IEnumerable<string?> values = (EvidenceReferenceSummary ?? [])
            .Concat(ApprovalEvidenceReferences ?? [])
            .Concat(AiAuthorizedContextReferences ?? [])
            .Concat([ParticipantEvidenceReference, SourceProvenanceDisplayToken, SourceConversationId, SourceThreadId]);

        return values
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Select(static value => value!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private string SafeRedactionState()
    {
        string? raw = FirstNonBlank(
            DecisionNoteRedactionState,
            CorrectionRationaleRedactionState,
            ParticipantRedactionState,
            AttachmentRedactionState,
            ApprovalDecisionRationaleRedactionState,
            AiGeneratedSummaryRedactionState,
            RedactionState);

        return raw switch
        {
            "metadata_only" => "metadata_only",
            "redacted" or "audit_only" or "unauthorized" => "redacted",
            "unavailable" => "unavailable",
            _ => "unavailable",
        };
    }

    private ProjectConversationReviewHistoryEntry? BuildDecisionReviewEntry()
    {
        DateTimeOffset? reviewedAt = CorrectedAtUtc ?? DecidedAtUtc;
        if (reviewedAt is null)
        {
            return null;
        }

        return new ProjectConversationReviewHistoryEntry(
            "association",
            AssociationId,
            CorrectionKind is null ? "association-decision" : "association-correction",
            CorrectionKind is null ? DecisionKind is null ? null : WireToken(DecisionKind.Value) : WireToken(CorrectionKind.Value),
            CorrectionKind is null ? DecisionActorType : CorrectionActorType,
            CorrectionKind is null ? DecisionActorId : CorrectionActorId,
            reviewedAt.Value,
            SurfaceOrigin,
            CorrelationId,
            OperationId ?? WorkflowInstanceId,
            SafeRedactionState(),
            DecisionReasonCode ?? (CorrectionKind is null ? "association_decision_recorded" : "association_correction_recorded"));
    }

    private ProjectConversationReviewHistoryEntry BuildApprovalReviewEntry()
        => new(
            "approval",
            ApprovalId ?? AssociationId,
            ApprovalEventKind is null ? "approval-event" : WireToken(ApprovalEventKind.Value),
            ApprovalDecisionKind is null
                ? ApprovalStatus is null ? null : WireToken(ApprovalStatus.Value)
                : WireToken(ApprovalDecisionKind.Value),
            ApprovalDecisionActorType ?? ApprovalRequesterActorType,
            ApprovalDecisionActorId ?? ApprovalRequesterId,
            ApprovalEventKind switch
            {
                Contracts.Enums.ApprovalEventKind.Outcome => ApprovalOutcomeAtUtc ?? OccurredAt,
                Contracts.Enums.ApprovalEventKind.Decision => ApprovalDecidedAtUtc ?? OccurredAt,
                _ => ApprovalRequestedAtUtc ?? OccurredAt,
            },
            SurfaceOrigin,
            CorrelationId,
            ApprovalAuditOperationId,
            SafeRedactionState(),
            ApprovalFailureCode ?? "approval_review_recorded");

    private ProjectConversationReviewHistoryEntry BuildAiOutcomeReviewEntry()
        => new(
            "ai-outcome",
            AiProposalId ?? AiOperationId ?? AiRequestId ?? AssociationId,
            AiOutcomeKind is null ? "ai-outcome" : WireToken(AiOutcomeKind.Value),
            AiOutcomeStatus is null ? null : WireToken(AiOutcomeStatus.Value),
            AiActorType,
            AiActorId,
            OccurredAt,
            SurfaceOrigin,
            AiCorrelationId ?? CorrelationId,
            FirstNonBlank(AiOperationId, AiAuditOperationId),
            SafeRedactionState(),
            AiFailureCode ?? "ai_outcome_recorded");

    private ProjectConversationReviewHistoryEntry BuildFailureReviewEntry()
        => new(
            "failure-state",
            OperationId ?? WorkflowInstanceId ?? AssociationId,
            FailureStateKind is null ? "failure-state" : WireToken(FailureStateKind.Value),
            FailureStatus is null ? null : WireToken(FailureStatus.Value),
            WireToken(ActorKind),
            ActorLabel,
            OccurredAt,
            SurfaceOrigin,
            CorrelationId,
            OperationId,
            SafeRedactionState(),
            MessageCatalogCode ?? "failure_state_recorded");

    private ProjectConversationReviewHistoryEntry BuildAttachmentReviewEntry()
        => new(
            "attachment",
            SourceProviderAttachmentId ?? AttachmentFileId ?? AttachmentFolderId ?? ItemId,
            AttachmentState == AttachmentStorageStatus ? "attachment-storage" : "attachment-reviewed",
            AttachmentState is { } status ? WireToken(status) : null,
            WireToken(ActorKind),
            ActorLabel,
            ProjectedAtUtc ?? OccurredAt,
            SurfaceOrigin,
            CorrelationId,
            AuditOperationId,
            SafeRedactionState(),
            ConversationWorkflowHistory.SafeToken(AttachmentReasonCode) ??
                (AttachmentState is { } result ? $"attachment_{WireToken(result)}" : "attachment_metadata_reviewed"));

    private ProjectConversationReviewHistoryEntry BuildParticipantReviewEntry()
        => new(
            "participant",
            SourceParticipantId ?? ParticipantResolutionId ?? ItemId,
            "participant-reviewed",
            ParticipantStatus is null ? null : WireToken(ParticipantStatus.Value),
            WireToken(ActorKind),
            ActorLabel,
            OccurredAt,
            SurfaceOrigin,
            CorrelationId,
            AuditOperationId,
            SafeRedactionState(),
            ParticipantBlockedReason is null ? "participant_metadata_reviewed" : WireToken(ParticipantBlockedReason.Value));

    private ProjectConversationReviewHistoryEntry BuildEmailReviewEntry()
    {
        ProjectConversationItemClassification classification = BuildClassification();
        return new ProjectConversationReviewHistoryEntry(
            "email",
            AssociationId,
            "classification-projected",
            WireToken(classification.Kind),
            WireToken(ActorKind),
            ActorLabel,
            OccurredAt,
            SurfaceOrigin,
            CorrelationId,
            AuditOperationId,
            SafeRedactionState(),
            classification.MessageCode);
    }

    private static ChatBotHealthStatus HealthFromLifecycle(LifecycleState state)
        => state switch
        {
            LifecycleState.Failed => ChatBotHealthStatus.Failed,
            LifecycleState.NeedsReview or LifecycleState.Correcting or LifecycleState.CorrectionDelayed or LifecycleState.Deferred => ChatBotHealthStatus.Degraded,
            _ => ChatBotHealthStatus.Healthy,
        };

    private static bool IsTerminalAiResponse(Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState state)
        => state is Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Completed or
            Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Stopped or
            Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Cancelled or
            Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Failed or
            Hexalith.ChatBot.Contracts.Enums.AiResponseProgressState.Unavailable;

    private static ChatBotHealthStatus HealthFromAttachmentState(string state)
    {
        if (string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Captured), StringComparison.Ordinal))
        {
            return ChatBotHealthStatus.Healthy;
        }

        if (string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Unsafe), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Failed), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Rejected), StringComparison.Ordinal))
        {
            return ChatBotHealthStatus.Failed;
        }

        if (string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Pending), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Retryable), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(ProjectConversationAttachmentStatus.Unavailable), StringComparison.Ordinal))
        {
            return ChatBotHealthStatus.Degraded;
        }

        return ChatBotHealthStatus.Unknown;
    }

    private static ChatBotHealthStatus HealthFromApprovalState(string state)
    {
        if (string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Approved), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Executed), StringComparison.Ordinal))
        {
            return ChatBotHealthStatus.Healthy;
        }

        if (string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Failed), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Rejected), StringComparison.Ordinal) ||
            state == WireToken(Contracts.Enums.ApprovalStatus.Expired) ||
            state == WireToken(Contracts.Enums.ApprovalStatus.Invalidated) ||
            state == WireToken(Contracts.Enums.ApprovalStatus.Cancelled))
        {
            return ChatBotHealthStatus.Failed;
        }

        if (string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.Pending), StringComparison.Ordinal) ||
            string.Equals(state, WireToken(Hexalith.ChatBot.Contracts.Enums.ApprovalStatus.RevisionRequested), StringComparison.Ordinal))
        {
            return ChatBotHealthStatus.Degraded;
        }

        return ChatBotHealthStatus.Unknown;
    }

    private static ChatBotHealthStatus HealthFromCommandState(string state)
        => state switch
        {
            "completed" or "executed" => ChatBotHealthStatus.Healthy,
            "failed" or "terminal" => ChatBotHealthStatus.Failed,
            _ when state == WireToken(RecoveryFailureClassificationState.Pending) => ChatBotHealthStatus.Degraded,
            "accepted-projection-pending" or "waiting" or "partial" or "stale" or "blocked" or "retryable" => ChatBotHealthStatus.Degraded,
            _ => ChatBotHealthStatus.Unknown,
        };

    private static ChatBotHealthStatus HealthFromFailureState(string state)
        => state switch
        {
            "resolved" => ChatBotHealthStatus.Healthy,
            "terminal" or "blocked" => ChatBotHealthStatus.Failed,
            "retryable" or "degraded" => ChatBotHealthStatus.Degraded,
            _ => ChatBotHealthStatus.Unknown,
        };

    private static ChatBotHealthStatus HealthFromRetryState(string state, bool? retryable)
        => state switch
        {
            "retry-exhausted" => ChatBotHealthStatus.Failed,
            "retryable" or "retry-accepted" or "retry-queued" or "projection-retryable" or "queued" or "retryable-after-policy-window" => ChatBotHealthStatus.Degraded,
            "redacted" or "unavailable" or "unknown" => ChatBotHealthStatus.Unknown,
            _ => retryable is true ? ChatBotHealthStatus.Degraded : ChatBotHealthStatus.Healthy,
        };

    private static bool IsFailureRetryState(Hexalith.ChatBot.Contracts.Enums.FailureStateKind state)
        => state is Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryQueued or
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryAccepted or
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryExhausted or
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.ProjectionRetryable;

    private static IReadOnlyDictionary<string, string>? SafeIds(params (string Key, string? Value)[] values)
    {
        Dictionary<string, string> ids = new(StringComparer.Ordinal);
        foreach ((string key, string? value) in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                ids[key] = value;
            }
        }

        return ids.Count == 0 ? null : ids;
    }

    private static string? FirstNonBlank(params string?[] values)
        => values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value));

    internal static string WireToken<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        string? name = Enum.GetName(value);
        if (name is null)
        {
            return value.ToString();
        }

        return typeof(TEnum)
            .GetMember(name)
            .FirstOrDefault()?
            .GetCustomAttributes(typeof(System.Runtime.Serialization.EnumMemberAttribute), false)
            .OfType<System.Runtime.Serialization.EnumMemberAttribute>()
            .FirstOrDefault()?
            .Value ?? value.ToString();
    }

    public static ProjectConversationItemView? FromAssociation(
        AssociationCandidateView view,
        ProjectConversationSourceEmailView? source = null)
        => FromAssociationSourceContext(view, source);

    public static ProjectConversationItemView? FromAssociationSourceContext(
        AssociationCandidateView view,
        ProjectConversationSourceEmailView? source = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!view.CanProject || string.IsNullOrWhiteSpace(view.ProjectId))
        {
            return null;
        }

        return new ProjectConversationItemView(
            view.TenantId,
            view.ProjectId,
            view.ProjectDisplayName,
            view.AssociationId,
            view.IntakeId,
            ProjectConversationItemKind.EmailDerived,
            ProjectConversationActorKind.Mailbox,
            "Mailbox event",
            view.DetectedAt,
            view.LifecycleState,
            view.ThresholdBand,
            view.ConfidenceScore,
            view.AssociationId,
            view.SourceMailboxId,
            source?.SourceProviderMessageId,
            source?.InternetMessageId,
            view.SourceConversationId,
            view.SourceThreadId,
            source?.SourceReceivedAtUtc,
            source?.SourceSentAtUtc,
            source?.SourceCreatedAtUtc,
            source?.SourceTimezone,
            source?.SourceProvenanceDisplayToken,
            view.SourceProvenance,
            view.RedactionState,
            view.RetentionClass,
            CurrentSchemaVersion,
            view.SourceVersion,
            view.CorrelationId,
            SafeNextAction: view.SafeNextAction,
            PriorProjectId: string.Equals(view.PriorProjectId, view.ProjectId, StringComparison.Ordinal) ? view.PriorProjectId : null,
            DownstreamImpactStatus: view.DownstreamImpactStatus,
            CorrectionId: view.CorrectionId,
            PropagationStatus: view.PropagationStatus,
            IsCorrectedContextStale: view.IsCorrectedContextStale || view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed,
            ResponsibleOwnerRole: view.ResponsibleOwnerRole,
            Authenticity: source?.Authenticity,
            DelegatedSender: source?.DelegatedSender,
            ExternalSender: source?.ExternalSender)
        {
            SourceEmailVersion = source?.SourceVersion,
            SourceCapturedAtUtc = source?.CapturedAtUtc,
            SourceContentMediaType = source?.ContentProvenance?.ContentMediaType,
            SourceIntakeOutcomeState = source?.IntakeOutcomeState,
            SourceRecipientCount = source is null ? null : source.RecipientCount,
        };
    }

    public static ProjectConversationItemView? FromAssociationDecision(
        AssociationCandidateView view,
        ProjectConversationSourceEmailView? source = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!view.CanProject || string.IsNullOrWhiteSpace(view.ProjectId) ||
            (view.DecisionKind is null && view.CorrectionKind is null))
        {
            return null;
        }

        // A legacy correction can retain the previous disposition for later annotations.
        // Its conversation entry must identify the correction, never borrow the earlier slot.
        bool legacyCorrection = view.CorrectionKind is not null && view.DecisionSlotId is null;
        string? decisionLabel = view.CorrectionKind?.ToString() ?? view.DecisionKind?.ToString();
        DateTimeOffset occurredAt = view.CorrectedAt ?? view.DecidedAt ?? view.DetectedAt;

        return new ProjectConversationItemView(
            view.TenantId,
            view.ProjectId,
            view.ProjectDisplayName,
            DecisionItemIdFor(view.AssociationId, view.SourceVersion),
            view.IntakeId,
            ProjectConversationItemKind.SystemDecision,
            ProjectConversationActorKind.SystemDecision,
            "System decision",
            occurredAt,
            view.LifecycleState,
            view.ThresholdBand,
            view.ConfidenceScore,
            view.AssociationId,
            view.SourceMailboxId,
            source?.SourceProviderMessageId,
            source?.InternetMessageId,
            view.SourceConversationId,
            view.SourceThreadId,
            source?.SourceReceivedAtUtc,
            source?.SourceSentAtUtc,
            source?.SourceCreatedAtUtc,
            source?.SourceTimezone,
            source?.SourceProvenanceDisplayToken,
            view.SourceProvenance,
            view.RedactionState,
            view.RetentionClass,
            CurrentSchemaVersion,
            view.SourceVersion,
            view.CorrelationId,
            decisionLabel,
            view.SafeNextAction,
            DecisionKind: view.DecisionKind,
            DecisionActorId: view.DecisionActorId,
            DecisionActorType: view.DecisionActorType,
            DecidedAtUtc: view.DecidedAt,
            DecisionNoteRedactionState: view.DecisionNoteRedactionState,
            SurfaceOrigin: view.SurfaceOrigin,
            PolicySnapshotVersion: view.PolicySnapshotVersion ?? view.ThresholdPolicyVersion,
            EvidenceReferenceSummary: EvidenceReferenceSummaryFor(view),
            CorrectionKind: view.CorrectionKind,
            PriorProjectId: view.PriorProjectId,
            CorrectedProjectId: view.CorrectedProjectId,
            PredecessorAssociationId: view.PredecessorAssociationId,
            SupersedesAssociationId: view.SupersedesAssociationId,
            SupersededByAssociationId: view.SupersededByAssociationId ?? view.SuccessorAssociationId,
            CorrectionRationaleRedactionState: view.CorrectionRationaleRedactionState,
            CorrectionActorId: view.CorrectionActorId,
            CorrectionActorType: view.CorrectionActorType,
            CorrectedAtUtc: view.CorrectedAt,
            DownstreamImpactStatus: view.DownstreamImpactStatus,
            CorrectionId: view.CorrectionId,
            WorkflowInstanceId: view.WorkflowInstanceId,
            RequiredStoreKeys: view.RequiredStoreKeys,
            CompletedStoreKeys: view.CompletedStoreKeys,
            FailedStoreKeys: view.FailedStoreKeys,
            PropagationProgressNumerator: view.PropagationProgressNumerator,
            PropagationProgressDenominator: view.PropagationProgressDenominator,
            PropagationStartedAtUtc: view.PropagationStartedAtUtc,
            PropagationCompletedAtUtc: view.PropagationCompletedAtUtc,
            PropagationEstimatedCompletionAtUtc: view.PropagationEstimatedCompletionAtUtc,
            PropagationStatus: view.PropagationStatus,
            IsCorrectedContextStale: view.IsCorrectedContextStale || view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed,
            ResponsibleOwnerRole: view.ResponsibleOwnerRole,
            OperationId: legacyCorrection ? view.CorrectionId : view.DecisionEnvelopeId ?? view.OperationId,
            Authenticity: source?.Authenticity,
            DelegatedSender: source?.DelegatedSender,
            ExternalSender: source?.ExternalSender)
        {
            DecisionSlotId = view.DecisionSlotId,
            DecisionEnvelopeId = legacyCorrection ? null : view.DecisionEnvelopeId,
            DecisionReasonCode = ConversationWorkflowHistory.SafeToken(view.RoutingReason),
            SourceEmailVersion = source?.SourceVersion,
            SourceCapturedAtUtc = source?.CapturedAtUtc,
            SourceContentMediaType = source?.ContentProvenance?.ContentMediaType,
            SourceIntakeOutcomeState = source?.IntakeOutcomeState,
            SourceRecipientCount = source is null ? null : source.RecipientCount,
        };
    }

    public static ProjectConversationItemView FromParticipant(
        ParticipantResolutionView participant,
        ProjectConversationItemView association)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(association);

        ProjectConversationParticipantDisplayKind displayKind = participant.DisplayKind;
        ProjectConversationActorKind actorKind = displayKind switch
        {
            ProjectConversationParticipantDisplayKind.InternalParticipant => ProjectConversationActorKind.InternalParticipant,
            ProjectConversationParticipantDisplayKind.ExternalParticipant => ProjectConversationActorKind.ExternalParticipant,
            ProjectConversationParticipantDisplayKind.UnresolvedParticipant => ProjectConversationActorKind.UnresolvedParticipant,
            ProjectConversationParticipantDisplayKind.RestrictedParticipant => ProjectConversationActorKind.RestrictedParticipant,
            _ => ProjectConversationActorKind.RestrictedParticipant,
        };

        string safeOrigin = !string.IsNullOrWhiteSpace(participant.SurfaceOrigin)
            ? participant.SurfaceOrigin
            : "mailbox";
        string resolutionVersion = !string.IsNullOrWhiteSpace(participant.PartyOwnerVersion)
            ? participant.PartyOwnerVersion
            : $"{participant.DerivationKernelVersion}@v{participant.SourceVersion}";

        return new ProjectConversationItemView(
            association.TenantId,
            association.ProjectId,
            association.ProjectDisplayName,
            ParticipantItemIdFor(participant.ResolutionId, participant.SourceParticipantId),
            association.IntakeId,
            ProjectConversationItemKind.Participant,
            actorKind,
            participant.SafeDisplayLabel,
            participant.RecordedAt,
            association.LifecycleState,
            association.ThresholdBand,
            association.ConfidenceScore,
            association.AssociationId,
            participant.SourceMailboxId,
            null,
            null,
            association.SourceConversationId,
            association.SourceThreadId,
            null,
            null,
            null,
            null,
            null,
            participant.SourceProvenance,
            participant.RedactionState,
            participant.RetentionClass,
            CurrentSchemaVersion,
            participant.SourceVersion,
            participant.CorrelationId,
            null,
            participant.Status switch
            {
                ParticipantResolutionStatus.Quarantined => "recheck-participant-evidence",
                ParticipantResolutionStatus.Unresolved => "review-participant-evidence",
                _ when association.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed
                    => association.SafeNextAction ?? "wait-for-propagation",
                _ => "none",
            },
            participant.ResolutionId,
            participant.SourceParticipantId,
            participant.PartyId,
            participant.Status,
            participant.Reason,
            displayKind,
            participant.EvidenceReference,
            participant.EvidenceFingerprint,
            participant.AllowedReviewActions,
            participant.RedactionState,
            SurfaceOrigin: safeOrigin,
            DownstreamImpactStatus: association.DownstreamImpactStatus,
            PropagationStatus: association.PropagationStatus,
            PriorProjectId: association.PriorProjectId,
            IsCorrectedContextStale: association.IsCorrectedContextStale == true || association.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed)
        {
            ParticipantSourceRole = participant.SourceRole is "sender" or "recipient" ? participant.SourceRole : null,
            ParticipantResolutionVersion = resolutionVersion,
            ParticipantOrigin = safeOrigin,
        };
    }

    public static ProjectConversationItemView FromAttachment(
        ProjectConversationAttachmentReferenceView attachment,
        ProjectConversationItemView association)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        ArgumentNullException.ThrowIfNull(association);
        bool ownerMatches = attachment.IsForOwner(association.ProjectId, association.AssociationId);
        // The destination may resume its own email after a verified completion. A file belonging
        // to the old Project remains excluded, independently of association-wide readiness.
        bool completedDestination = association.LifecycleState == LifecycleState.Corrected &&
            association.CorrectionId is not null && association.PriorProjectId is null &&
            association.PropagationStatus == "complete" && association.DownstreamImpactStatus == "complete" &&
            association.IsCorrectedContextStale == false;
        bool correctionBlocked = !ownerMatches ||
            IsSupersededPriorProject(association, association.ProjectId, null) ||
            association.IsCorrectedContextStale == true ||
            association.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed;
        bool canExposeStoredReference = !correctionBlocked &&
            attachment.StorageStatus is ProjectConversationAttachmentStatus.Captured &&
            (!attachment.SafetyGateEvaluated || attachment.ScanStatus is ProjectConversationAttachmentStatus.Captured);

        return new ProjectConversationItemView(
            association.TenantId,
            association.ProjectId,
            association.ProjectDisplayName,
            attachment.StableMaterializedIdFor(association.AssociationId),
            association.IntakeId,
            ProjectConversationItemKind.Attachment,
            ProjectConversationActorKind.MailboxAttachment,
            "Mailbox attachment",
            association.OccurredAt,
            association.LifecycleState,
            association.ThresholdBand,
            association.ConfidenceScore,
            association.AssociationId,
            association.SourceMailboxId,
            null,
            null,
            association.SourceConversationId,
            association.SourceThreadId,
            null,
            null,
            null,
            null,
            null,
            association.SourceProvenance,
            attachment.RedactionState,
            attachment.RetentionClass,
            CurrentSchemaVersion,
            attachment.SourceVersion,
            ownerMatches ? attachment.CorrelationId : association.CorrelationId,
            null,
            !ownerMatches && completedDestination ? "none" :
                correctionBlocked ? association.SafeNextAction ?? "wait-for-propagation" : attachment.SafeNextAction,
            AttachmentDisplayName: attachment.SafeDisplayName,
            AttachmentContentType: attachment.ContentType,
            AttachmentSizeInBytes: attachment.SizeInBytes,
            AttachmentCaptureStatus: attachment.CaptureStatus,
            AttachmentStorageStatus: ownerMatches ? attachment.StorageStatus : null,
            AttachmentScanStatus: ownerMatches ? attachment.ScanStatus : null,
            AttachmentFolderId: canExposeStoredReference ? attachment.FolderId : null,
            AttachmentFileId: canExposeStoredReference ? attachment.FileId : null,
            AttachmentDuplicateState: ownerMatches ? attachment.DuplicateState : null,
            AttachmentRetryState: ownerMatches ? attachment.RetryState : null,
            AttachmentAiContextEligibility: correctionBlocked ? "corrected-context-stale" : attachment.AiContextEligibility,
            AttachmentAllowedActions: correctionBlocked ? [] : attachment.AllowedActions,
            AttachmentRedactionState: attachment.RedactionState,
            SourceProviderAttachmentId: ownerMatches ? attachment.ProviderAttachmentId : null,
            DownstreamImpactStatus: association.DownstreamImpactStatus,
            PropagationStatus: association.PropagationStatus,
            PriorProjectId: association.PriorProjectId,
            IsCorrectedContextStale: correctionBlocked && !completedDestination)
        {
            AttachmentReasonCode = ownerMatches ? ConversationWorkflowHistory.SafeToken(attachment.ReasonCode) : null,
        };
    }

    public static ProjectConversationItemView FromApprovalEvent(ApprovalEventView approval)
    {
        ArgumentNullException.ThrowIfNull(approval);

        string sourceConversationId = approval.SourceConversationItemId
            ?? approval.SourceMessageId
            ?? approval.ProposalId
            ?? approval.ApprovalId;
        string associationId = approval.ProposalId ?? approval.ApprovalId;

        return new ProjectConversationItemView(
            approval.TenantId,
            approval.ProjectId,
            null,
            approval.StableItemId,
            approval.ApprovalId,
            ProjectConversationItemKind.ApprovalEvent,
            ProjectConversationActorKind.ApprovalSystem,
            "Approval event",
            approval.OccurredAtUtc,
            LifecycleState.NeedsReview,
            AssociationThresholdBand.Auto,
            0,
            associationId,
            "approval-event",
            null,
            null,
            sourceConversationId,
            null,
            null,
            null,
            null,
            null,
            null,
            "approval-event",
            approval.RedactionState,
            approval.RetentionClass,
            CurrentSchemaVersion,
            approval.SourceVersion,
            approval.CorrelationId,
            SafeNextAction: approval.SafeNextAction,
            ApprovalId: approval.ApprovalId,
            ApprovalEventKind: approval.EventKind,
            ApprovalStatus: approval.Status,
            ApprovalDecisionKind: approval.DecisionKind,
            ApprovalRequesterId: approval.RequesterId,
            ApprovalRequesterActorType: approval.RequesterActorType,
            ApprovalRequestedAtUtc: approval.RequestedAtUtc,
            ApprovalDecisionActorId: approval.DecisionActorId,
            ApprovalDecisionActorType: approval.DecisionActorType,
            ApprovalDecidedAtUtc: approval.DecidedAtUtc,
            ApprovalOutcomeAtUtc: approval.OutcomeAtUtc,
            ApprovalProposalId: approval.ProposalId,
            ApprovalSourceMessageId: approval.SourceMessageId,
            ApprovalSourceConversationItemId: approval.SourceConversationItemId,
            ApprovalCommandName: approval.CommandName,
            ApprovalCommandAllowlistVersion: approval.CommandAllowlistVersion,
            ApprovalRiskClass: approval.RiskClass,
            ApprovalRiskActionClasses: approval.RiskActionClasses,
            ApprovalAiRiskClass: approval.AiRiskClass,
            ApprovalAiRiskActionClasses: approval.AiRiskActionClasses,
            ApprovalAiRiskInputTuple: approval.AiRiskInputTuple,
            ApprovalPolicySnapshotId: AuthorizedPolicySnapshotId(approval.PolicySnapshotId, approval.PolicySnapshotVisibility),
            ApprovalPolicySnapshotVisibility: approval.PolicySnapshotVisibility,
            ApprovalEvidenceReferences: approval.EvidenceReferences,
            ApprovalEvidenceFreshnessStates: approval.EvidenceFreshnessStates,
            ApprovalAffectedResourceReferences: approval.AffectedResourceReferences,
            ApprovalRecipientReferences: approval.RecipientReferences,
            ApprovalSenderAuthorityClass: approval.SenderAuthorityClass,
            ApprovalExpectedPostStateRedactionState: approval.ExpectedPostStateRedactionState,
            ApprovalActionSummaryRedactionState: approval.ActionSummaryRedactionState,
            ApprovalDecisionRationaleRedactionState: approval.DecisionRationaleRedactionState,
            ApprovalAuthorityResult: approval.AuthorityResult,
            ApprovalDisabledReason: approval.DisabledReason,
            ApprovalAuditOperationId: AuthorizedAuditOperationId(approval.AuditOperationId, approval.AuditStatus),
            ApprovalAuditStatus: approval.AuditStatus,
            ApprovalCommandOutcomeStatus: approval.CommandOutcomeStatus,
            ApprovalProjectedOutcomeItemId: approval.ProjectedOutcomeItemId,
            ApprovalFailureCode: approval.FailureCode,
            ApprovalRetryability: approval.Retryability,
            SupersedesApprovalId: approval.SupersedesApprovalId,
            SupersededByApprovalId: approval.SupersededByApprovalId);
    }

    public static ProjectConversationItemView FromUserMessage(ProjectConversationMessageAppended message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new ProjectConversationItemView(
            message.TenantId,
            message.ProjectId,
            null,
            message.MessageId,
            message.MessageId,
            ProjectConversationItemKind.SystemDecision,
            ProjectConversationActorKind.InternalParticipant,
            "Current user",
            message.AppendedAtUtc,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            1,
            message.MessageId,
            "ui-composer",
            null,
            null,
            "ui-composer",
            null,
            null,
            null,
            message.AppendedAtUtc,
            "browser-locale",
            message.Locale,
            "ui-composer",
            message.RedactionState,
            message.RetentionClass,
            CurrentSchemaVersion,
            message.SourceVersion,
            message.CorrelationId,
            DecisionLabel: "user-message-accepted",
            SafeNextAction: message.SafeNextAction,
            DecisionKind: AssociationDecisionKind.Associate,
            DecisionActorId: message.ActorId,
            DecisionActorType: "human",
            DecidedAtUtc: message.AppendedAtUtc,
            DecisionNoteRedactionState: message.RedactionState,
            SurfaceOrigin: "ui",
            EvidenceReferenceSummary: [$"text:{message.TextFingerprint}", $"length:{message.TextLength}"],
            OperationId: message.MessageId,
            AuditOperationId: $"audit:{message.MessageId}",
            AuditStatus: "committed",
            ClientAction: "wait-for-projection");
    }

    public static ProjectConversationItemView FromFailureStateEvent(FailureStateEventView failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        string sourceConversationId = failure.SourceConversationItemId
            ?? failure.SourceMessageId
            ?? failure.WorkflowInstanceId
            ?? failure.OperationId;
        string associationId = failure.AssociationId
            ?? failure.SourceConversationItemId
            ?? failure.OperationId;

        ChatBotMessageCatalogEntry catalogEntry = ChatBotMessageCatalog.Resolve(failure.MessageCatalogCode);

        return new ProjectConversationItemView(
            failure.TenantId,
            failure.ProjectId,
            null,
            failure.StableItemId,
            failure.OperationId,
            ProjectConversationItemKind.FailureState,
            ProjectConversationActorKind.SystemStatus,
            "System status",
            failure.OccurredAtUtc,
            LifecycleState.Failed,
            AssociationThresholdBand.Auto,
            0,
            associationId,
            "failure-state",
            null,
            null,
            sourceConversationId,
            null,
            null,
            null,
            null,
            null,
            null,
            "failure-state",
            failure.RedactionState,
            failure.RetentionClass,
            CurrentSchemaVersion,
            failure.SourceVersion,
            failure.CorrelationId,
            SafeNextAction: failure.SafeNextAction ?? catalogEntry.NextAction,
            WorkflowInstanceId: failure.WorkflowInstanceId,
            FailureStateKind: failure.FailureStateKind,
            FailureStatus: failure.FailureStatus,
            MessageCatalogCode: failure.MessageCatalogCode,
            MessageCatalogVersion: ChatBotMessageCatalogVersion.Current,
            MessageDetailVisibility: catalogEntry.DetailVisibility,
            FailureCategory: failure.FailureCategory,
            FailureScope: failure.FailureScope,
            FailureReasonCode: failure.FailureReasonCode,
            BlockedReason: failure.BlockedReason ?? catalogEntry.DisabledActionReason,
            Retryable: failure.Retryable,
            RetryCount: failure.RetryCount,
            MaxRetryCount: failure.MaxRetryCount,
            NextRetryAtUtc: failure.NextRetryAtUtc,
            LastRetryAtUtc: failure.LastRetryAtUtc,
            RetryOperationId: failure.RetryOperationId,
            SupersedesWorkflowInstanceId: failure.SupersedesWorkflowInstanceId,
            SupersededByWorkflowInstanceId: failure.SupersededByWorkflowInstanceId,
            TaskId: failure.TaskId,
            OperationId: failure.OperationId,
            AuditOperationId: AuthorizedAuditOperationId(failure.AuditOperationId, failure.AuditStatus),
            AuditStatus: failure.AuditStatus,
            ClientAction: failure.ClientAction ?? catalogEntry.NextAction,
            DuplicateSafetyState: failure.DuplicateSafetyState,
            DuplicateSuppressionId: failure.DuplicateSuppressionId,
            DependencyName: failure.DependencyName,
            DegradedUntilUtc: failure.DegradedUntilUtc,
            ResponsibleOwnerRole: failure.EscalationTargetRole ?? "operations",
            EscalationTargetRole: failure.EscalationTargetRole,
            ReprocessCreatedWorkflowInstanceId: failure.ReprocessCreatedWorkflowInstanceId);
    }

    public static ProjectConversationItemView FromAiOutcomeEvent(AiOutcomeEventView outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        string identity = outcome.ProposalId
            ?? outcome.OperationId
            ?? outcome.RequestId
            ?? throw new InvalidOperationException("AI outcome identity is required.");
        string sourceConversationId = outcome.SourceConversationItemId
            ?? outcome.SourceMessageId
            ?? identity;
        string associationId = identity;
        string actorLabel = outcome.ActorType switch
        {
            "service" => "AI service",
            "system" => "AI system",
            _ => "AI actor",
        };

        return new ProjectConversationItemView(
            outcome.TenantId,
            outcome.ProjectId,
            null,
            outcome.StableItemId,
            identity,
            ProjectConversationItemKind.AiOutcome,
            ProjectConversationActorKind.AiActor,
            actorLabel,
            outcome.OccurredAtUtc,
            LifecycleState.NeedsReview,
            AssociationThresholdBand.Auto,
            0,
            associationId,
            "ai-outcome",
            null,
            null,
            sourceConversationId,
            null,
            null,
            null,
            null,
            null,
            null,
            "ai-outcome",
            outcome.RedactionState,
            outcome.RetentionClass,
            CurrentSchemaVersion,
            outcome.SourceVersion,
            outcome.CorrelationId,
            SafeNextAction: outcome.SafeNextAction,
            SurfaceOrigin: outcome.SurfaceOrigin,
            AiOutcomeKind: outcome.OutcomeKind,
            AiOutcomeStatus: outcome.OutcomeStatus,
            AiActorId: outcome.ActorId,
            AiActorType: outcome.ActorType,
            AiProposalId: outcome.ProposalId,
            AiRequestId: outcome.RequestId,
            AiRequesterId: outcome.RequesterId,
            AiSourceConversationItemId: outcome.SourceConversationItemId,
            AiSourceMessageId: outcome.SourceMessageId,
            AiOperationId: outcome.OperationId,
            AiCorrelationId: outcome.CorrelationId,
            AiRiskClass: outcome.RiskClass,
            AiRiskActionClasses: outcome.RiskActionClasses,
            AiPolicyReasonCode: outcome.PolicyReasonCode,
            AiClassifierVersion: outcome.ClassifierVersion,
            AiRiskInputTuple: outcome.RiskInputTuple,
            AiRequesterAuthorityClass: outcome.RequesterAuthorityClass,
            AiIndeterminateReason: outcome.IndeterminateReason,
            AiPolicySnapshotId: AuthorizedPolicySnapshotId(outcome.PolicySnapshotId, outcome.PolicySnapshotVisibility),
            AiPolicySnapshotVisibility: outcome.PolicySnapshotVisibility,
            AiContextPackageId: outcome.ContextPackageId,
            AiContextPackageVersion: outcome.ContextPackageVersion,
            AiContextRedactionState: outcome.ContextRedactionState,
            AiAuthorizedContextReferences: outcome.AuthorizedContextReferences,
            AiExcludedContextReasons: outcome.ExcludedContextReasons,
            AiGeneratedSummaryRedactionState: outcome.GeneratedSummaryRedactionState,
            AiGeneratedContentVisibility: outcome.GeneratedContentVisibility,
            AiCommandName: outcome.CommandName,
            AiCommandAllowlistVersion: outcome.CommandAllowlistVersion,
            AiApprovalId: outcome.ApprovalId,
            AiApprovalStatus: outcome.ApprovalStatus,
            AiExecutionStatus: outcome.ExecutionStatus,
            AiExecutionOutcomeCode: outcome.ExecutionOutcomeCode,
            AiAuditOperationId: AuthorizedAuditOperationId(outcome.AuditOperationId, outcome.AuditStatus),
            AiAuditStatus: outcome.AuditStatus,
            AiFailureCode: outcome.FailureCode,
            AiRetryability: outcome.Retryability,
            AiSafeNextAction: outcome.SafeNextAction,
            SupersedesAiOutcomeId: outcome.SupersedesAiOutcomeId,
            SupersededByAiOutcomeId: outcome.SupersededByAiOutcomeId,
            AiResponseSequence: outcome.AiResponseSequence,
            AiResponseProgressState: outcome.AiResponseProgressState,
            AiResponseTerminalReason: outcome.AiResponseTerminalReason,
            AiResponseVisibilityState: outcome.AiResponseVisibilityState,
            AiResponseIsTerminal: outcome.AiResponseIsTerminal,
            AiResponseStartedSourceVersion: string.Equals(outcome.AiResponseProgressState, "rendering", StringComparison.Ordinal)
                ? outcome.SourceVersion
                : null)
        {
            AiProviderIdentifier = outcome.ProviderIdentifier,
            AiModelIdentifier = outcome.ModelIdentifier,
            AiModelVersion = outcome.ModelVersion,
            AiGeneratedAtUtc = outcome.GeneratedAtUtc ?? outcome.OccurredAtUtc,
            AiSourceFragments = outcome.SourceFragments,
            AiPolicyVersion = IsUnavailableReferenceStatus(outcome.PolicySnapshotVisibility)
                ? null
                : outcome.PolicyVersion ?? AuthorizedPolicySnapshotId(outcome.PolicySnapshotId, outcome.PolicySnapshotVisibility),
            AiRedactionVersion = outcome.RedactionVersion,
            AiRetentionVersion = outcome.RetentionVersion ?? outcome.RetentionClass,
            AiSummaryCompletionState = outcome.CompletionState,
            AiInvocationOrigin = outcome.InvocationOrigin,
            AiOutcomeCategory = outcome.OutcomeCategory,
            AiAuthorityStatus = outcome.AuthorityStatus,
            AiModelDetailVisibility = outcome.ModelDetailVisibility,
            AiSummaryLanguage = outcome.SummaryLanguage,
            AiRemediationAction = outcome.RemediationAction,
        };
    }

    public static string ParticipantItemIdFor(string resolutionId, string sourceParticipantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolutionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceParticipantId);
        return $"participant:{resolutionId}:{sourceParticipantId}";
    }

    public static string DecisionItemIdFor(string associationId, long sourceVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(associationId);
        return $"decision:{associationId}:{sourceVersion}";
    }

    public static string ApprovalItemIdFor(string approvalId, ApprovalEventKind eventKind, long sourceVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(approvalId);
        return $"approval:{approvalId}:{ApprovalEventKindToken(eventKind)}:{sourceVersion}";
    }

    public static string FailureStateItemIdFor(string operationId, FailureStateKind stateKind, long sourceVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        return $"failure:{operationId}:{FailureStateKindToken(stateKind)}:{sourceVersion}";
    }

    public static string AiOutcomeItemIdFor(string stableId, AiOutcomeKind outcomeKind, long sourceVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stableId);
        return $"ai:{stableId}:{AiOutcomeKindToken(outcomeKind)}:{sourceVersion}";
    }

    public static bool IsSourceEmailEnrichableKind(ProjectConversationItemKind kind)
        => kind is ProjectConversationItemKind.EmailDerived or ProjectConversationItemKind.SystemDecision;

    public static bool IsAssociationContextKind(ProjectConversationItemKind kind)
        => kind is ProjectConversationItemKind.EmailDerived;

    /// <summary>Retains the current association revision for readiness and AI. Child rows use independent cursors.</summary>
    internal static ProjectConversationItemView[] CurrentContextRows(IEnumerable<ProjectConversationItemView> rows)
    {
        ProjectConversationItemView[] items = rows.ToArray();
        var revisions = items
            .Where(item => !string.IsNullOrWhiteSpace(item.AssociationId) && IsSourceEmailEnrichableKind(item.Kind))
            .GroupBy(item => item.AssociationId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Max(item => item.SourceVersion), StringComparer.Ordinal);
        return [.. items.Where(item => !IsSourceEmailEnrichableKind(item.Kind) || string.IsNullOrWhiteSpace(item.AssociationId) ||
            item.SourceVersion == revisions[item.AssociationId])];
    }

    /// <summary>Identifies a prior-Project row superseded by a correction to another Project.</summary>
    internal static bool IsSupersededPriorProject(
        ProjectConversationItemView association,
        string projectId,
        ProjectConversationItemView? pairedDecision)
        => string.Equals(association.PriorProjectId, projectId, StringComparison.Ordinal) &&
               !string.Equals(association.CorrectedProjectId, projectId, StringComparison.Ordinal) ||
           pairedDecision is not null &&
               string.Equals(pairedDecision.PriorProjectId, projectId, StringComparison.Ordinal) &&
               !string.Equals(pairedDecision.CorrectedProjectId, projectId, StringComparison.Ordinal);

    /// <summary>Hides destination evidence on historical prior-Project rows, including paired source rows.</summary>
    internal ProjectConversationItemView ForProjectRead(IReadOnlySet<(string Association, long Revision)> priorCorrections,
        IReadOnlySet<(string Association, string Intake)> priorEmails)
        => IsSupersededPriorProject(this, ProjectId, null) ||
            IsSourceEmailEnrichableKind(Kind) && priorCorrections.Contains((AssociationId, SourceVersion)) ||
            Kind is ProjectConversationItemKind.Participant or ProjectConversationItemKind.Attachment &&
            priorEmails.Contains((AssociationId, IntakeId))
            ? this with
            {
                CorrectedProjectId = null,
                ProjectDisplayName = null,
                AttachmentFolderId = null,
                AttachmentFileId = null,
                AttachmentAllowedActions = Kind == ProjectConversationItemKind.Attachment ? [] : AttachmentAllowedActions,
                AttachmentAiContextEligibility = Kind == ProjectConversationItemKind.Attachment ? "corrected-context-stale" : AttachmentAiContextEligibility,
                IsCorrectedContextStale = true,
                ConfidenceScore = 0,
                ThresholdBand = AssociationThresholdBand.FailClosed,
                EvidenceReferenceSummary = [],
            }
            : this;

    private static IReadOnlyList<string> EvidenceReferenceSummaryFor(AssociationCandidateView view)
        => view.Candidates
            .SelectMany(static candidate => candidate.EvidenceRefs)
            .Select(static evidence => evidence.EvidenceReference)
            .Where(static reference => !string.IsNullOrWhiteSpace(reference))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string ApprovalEventKindToken(ApprovalEventKind eventKind)
        => eventKind switch
        {
            Hexalith.ChatBot.Contracts.Enums.ApprovalEventKind.Request => "request",
            Hexalith.ChatBot.Contracts.Enums.ApprovalEventKind.Decision => "decision",
            Hexalith.ChatBot.Contracts.Enums.ApprovalEventKind.Outcome => "outcome",
            _ => eventKind.ToString(),
        };

    private static string FailureStateKindToken(FailureStateKind stateKind)
        => stateKind switch
        {
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.Failure => "failure",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryQueued => "retry-queued",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryAccepted => "retry-accepted",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.RetryExhausted => "retry-exhausted",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.Blocked => "blocked",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.DuplicateSuppressed => "duplicate-suppressed",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.DependencyDegraded => "dependency-degraded",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.ProjectionRetryable => "projection-retryable",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.TerminalFailure => "terminal-failure",
            Hexalith.ChatBot.Contracts.Enums.FailureStateKind.ReprocessCreated => "reprocess-created",
            _ => stateKind.ToString(),
        };

    private static string AiOutcomeKindToken(AiOutcomeKind outcomeKind)
        => outcomeKind switch
        {
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.Proposal => "proposal",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.Denial => "denial",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.Refusal => "refusal",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.ApprovalLinked => "approval-linked",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.ExecutionStarted => "execution-started",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.ExecutionSucceeded => "execution-succeeded",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.ExecutionFailed => "execution-failed",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.OutcomeRecorded => "outcome-recorded",
            Hexalith.ChatBot.Contracts.Enums.AiOutcomeKind.CorrectedContextInvalidated => "corrected-context-invalidated",
            _ => outcomeKind.ToString(),
        };

    private static string? AuthorizedPolicySnapshotId(string? policySnapshotId, string? policySnapshotVisibility)
        => string.Equals(policySnapshotVisibility, "authorized", StringComparison.OrdinalIgnoreCase)
            ? policySnapshotId
            : null;

    private static string? AuthorizedAuditOperationId(string? auditOperationId, string? auditStatus)
        => IsUnavailableReferenceStatus(auditStatus) ? null : auditOperationId;

    private static bool IsUnavailableReferenceStatus(string? status)
        => string.Equals(status, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "unavailable", StringComparison.OrdinalIgnoreCase);
}
