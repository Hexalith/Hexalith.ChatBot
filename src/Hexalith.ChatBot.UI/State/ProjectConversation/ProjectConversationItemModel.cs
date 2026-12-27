namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public sealed record ProjectConversationItemModel(
    string ItemId,
    string Kind,
    string ActorKind,
    string ActorLabel,
    DateTimeOffset OccurredAt,
    string LifecycleState,
    string ThresholdBand,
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
    string? ProjectId,
    string? ProjectDisplayName,
    string? DecisionLabel,
    string? SafeNextAction,
    string? ParticipantResolutionId,
    string? SourceParticipantId,
    string? PartyId,
    string? ParticipantStatus,
    string? ParticipantBlockedReason,
    string? ParticipantDisplayKind,
    string? ParticipantEvidenceReference,
    string? ParticipantEvidenceFingerprint,
    IReadOnlyList<string> ParticipantAllowedReviewActions,
    string? ParticipantRedactionState,
    string? SourceProviderAttachmentId,
    string? AttachmentDisplayName,
    string? AttachmentContentType,
    long? AttachmentSizeInBytes,
    string? AttachmentCaptureStatus,
    string? AttachmentStorageStatus,
    string? AttachmentScanStatus,
    string? AttachmentFolderId,
    string? AttachmentFileId,
    string? AttachmentDuplicateState,
    string? AttachmentRetryState,
    string? AttachmentAiContextEligibility,
    IReadOnlyList<string> AttachmentAllowedActions,
    string? AttachmentRedactionState,
    string? DecisionKind,
    string? DecisionActorId,
    string? DecisionActorType,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionNoteRedactionState,
    string? SurfaceOrigin,
    string? PolicySnapshotVersion,
    IReadOnlyList<string> EvidenceReferenceSummary,
    string? CorrectionKind,
    string? PriorProjectId,
    string? CorrectedProjectId,
    string? PredecessorAssociationId,
    string? SupersedesAssociationId,
    string? SupersededByAssociationId,
    string? CorrectionRationaleRedactionState,
    string? CorrectionActorId,
    string? CorrectionActorType,
    DateTimeOffset? CorrectedAtUtc,
    string? DownstreamImpactStatus,
    string? CorrectionId,
    string? WorkflowInstanceId,
    IReadOnlyList<string> RequiredStoreKeys,
    IReadOnlyList<string> CompletedStoreKeys,
    IReadOnlyList<string> FailedStoreKeys,
    int? PropagationProgressNumerator,
    int? PropagationProgressDenominator,
    DateTimeOffset? PropagationStartedAtUtc,
    DateTimeOffset? PropagationCompletedAtUtc,
    DateTimeOffset? PropagationEstimatedCompletionAtUtc,
    string? PropagationStatus,
    bool? IsCorrectedContextStale,
    string? ResponsibleOwnerRole,
    string? ApprovalId,
    string? ApprovalEventKind,
    string? ApprovalStatus,
    string? ApprovalDecisionKind,
    string? ApprovalRequesterId,
    string? ApprovalRequesterActorType,
    DateTimeOffset? ApprovalRequestedAtUtc,
    string? ApprovalDecisionActorId,
    string? ApprovalDecisionActorType,
    DateTimeOffset? ApprovalDecidedAtUtc,
    DateTimeOffset? ApprovalOutcomeAtUtc,
    string? ApprovalProposalId,
    string? ApprovalSourceMessageId,
    string? ApprovalSourceConversationItemId,
    string? ApprovalCommandName,
    string? ApprovalCommandAllowlistVersion,
    string? ApprovalRiskClass,
    IReadOnlyList<string> ApprovalRiskActionClasses,
    string? ApprovalAiRiskClass,
    IReadOnlyList<string> ApprovalAiRiskActionClasses,
    string? ApprovalAiRiskInputTuple,
    string? ApprovalPolicySnapshotId,
    string? ApprovalPolicySnapshotVisibility,
    IReadOnlyList<string> ApprovalEvidenceReferences,
    IReadOnlyList<string> ApprovalEvidenceFreshnessStates,
    IReadOnlyList<string> ApprovalAffectedResourceReferences,
    IReadOnlyList<string> ApprovalRecipientReferences,
    string? ApprovalSenderAuthorityClass,
    string? ApprovalExpectedPostStateRedactionState,
    string? ApprovalActionSummaryRedactionState,
    string? ApprovalDecisionRationaleRedactionState,
    string? ApprovalAuthorityResult,
    string? ApprovalDisabledReason,
    string? ApprovalAuditOperationId,
    string? ApprovalAuditStatus,
    string? ApprovalCommandOutcomeStatus,
    string? ApprovalProjectedOutcomeItemId,
    string? ApprovalFailureCode,
    string? ApprovalRetryability,
    string? SupersedesApprovalId,
    string? SupersededByApprovalId,
    string? FailureStateKind,
    string? FailureStatus,
    string? MessageCatalogCode,
    string? MessageCatalogVersion,
    string? MessageDetailVisibility,
    string? FailureCategory,
    string? FailureScope,
    string? FailureReasonCode,
    string? BlockedReason,
    bool? Retryable,
    int? RetryCount,
    int? MaxRetryCount,
    DateTimeOffset? NextRetryAtUtc,
    DateTimeOffset? LastRetryAtUtc,
    string? RetryOperationId,
    string? SupersedesWorkflowInstanceId,
    string? SupersededByWorkflowInstanceId,
    string? TaskId,
    string? OperationId,
    string? AuditOperationId,
    string? AuditStatus,
    string? ClientAction,
    string? DuplicateSafetyState,
    string? DuplicateSuppressionId,
    string? DependencyName,
    DateTimeOffset? DegradedUntilUtc,
    string? EscalationTargetRole,
    string? ReprocessCreatedWorkflowInstanceId,
    string? AiOutcomeKind = null,
    string? AiOutcomeStatus = null,
    string? AiActorId = null,
    string? AiActorType = null,
    string? AiProposalId = null,
    string? AiRequestId = null,
    string? AiRequesterId = null,
    string? AiSourceConversationItemId = null,
    string? AiSourceMessageId = null,
    string? AiOperationId = null,
    string? AiCorrelationId = null,
    string? AiRiskClass = null,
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
    ProjectConversationAiResponseProgressModel? AiResponseProgress = null,
    ProjectConversationItemStatusSummaryModel? StatusSummary = null,
    ProjectConversationItemClassificationModel? Classification = null,
    ProjectConversationDetectedIntentModel? DetectedIntent = null,
    ProjectConversationAiSummaryProvenanceModel? AiSummaryProvenance = null,
    IReadOnlyList<ProjectConversationReviewHistoryEntryModel>? ReviewHistory = null)
{
    public bool IsParticipant => string.Equals(Kind, "Participant", StringComparison.Ordinal);

    public bool IsAttachment => string.Equals(Kind, "Attachment", StringComparison.Ordinal);

    public bool IsSystemDecision => string.Equals(Kind, "SystemDecision", StringComparison.Ordinal);

    public bool IsApprovalEvent => string.Equals(Kind, "ApprovalEvent", StringComparison.Ordinal);

    public bool IsFailureState => string.Equals(Kind, "FailureState", StringComparison.Ordinal);

    public bool IsAiOutcome => string.Equals(Kind, "AiOutcome", StringComparison.Ordinal);

    /// <summary>Gets the immutable mailbox intake identifier linked to this email-derived entry.</summary>
    public string? SourceIntakeId { get; init; }

    /// <summary>Gets the immutable source intake event version, distinct from association <see cref="SourceVersion"/>.</summary>
    public long? SourceEmailVersion { get; init; }

    /// <summary>Gets the UTC timestamp when ChatBot captured the authoritative mailbox source record.</summary>
    public DateTimeOffset? SourceCapturedAtUtc { get; init; }

    /// <summary>Gets the canonical wire token for email source content visibility or redaction state.</summary>
    public string? SourceContentState { get; init; }

    /// <summary>Gets the canonical wire token (<c>fresh</c>, <c>stale</c>, or <c>expired</c>) for source evidence freshness.</summary>
    public string? SourceEvidenceFreshness { get; init; }

    /// <summary>Gets the UTC observation timestamp paired with <see cref="SourceEvidenceFreshness"/>.</summary>
    public DateTimeOffset? SourceEvidenceObservedAtUtc { get; init; }

    /// <summary>Gets the sanitized permitted sender or origin display label when authorized.</summary>
    public string? EmailSenderDisplay { get; init; }

    /// <summary>Gets the sanitized permitted recipient display entries when authorized.</summary>
    public IReadOnlyList<string> EmailRecipients { get; init; } = [];

    /// <summary>Gets the sanitized permitted email subject context when authorized.</summary>
    public string? EmailSubjectContext { get; init; }

    /// <summary>Gets the sanitized permitted plain-text email body context when authorized.</summary>
    public string? EmailBodyContext { get; init; }

    /// <summary>Gets the safe declared media-type essence for permitted email content.</summary>
    public string? EmailContentMediaType { get; init; }

    /// <summary>Gets a value indicating whether the source email came from an external sender posture.</summary>
    public bool IsExternalSender { get; init; }

    /// <summary>Gets a value indicating whether the source email used a delegated sender posture.</summary>
    public bool IsDelegatedSender { get; init; }

    /// <summary>Gets the participant source role at capture time (<c>sender</c>, <c>recipient</c>, or <c>redacted</c>).</summary>
    public string? ParticipantSourceRole { get; init; }

    /// <summary>Gets the immutable participant resolution or owner-context version token.</summary>
    public string? ParticipantResolutionVersion { get; init; }

    /// <summary>Gets the immutable surface, worker, mailbox, or system origin token.</summary>
    public string? ParticipantOrigin { get; init; }

    /// <summary>Gets the canonical wire token for owner-context participant display visibility/staleness state.</summary>
    public string? ParticipantDisplayState { get; init; }

    /// <summary>Gets the canonical wire token (<c>fresh</c>, <c>stale</c>, or <c>expired</c>) for participant display freshness.</summary>
    public string? ParticipantDisplayFreshness { get; init; }

    /// <summary>Gets the UTC observation timestamp paired with <see cref="ParticipantDisplayFreshness"/>.</summary>
    public DateTimeOffset? ParticipantDisplayObservedAtUtc { get; init; }

    /// <summary>Gets the explicit authority posture token for attribution rendering.</summary>
    public string? ParticipantAuthorityPosture { get; init; }

    /// <summary>Gets the safe machine reason token explaining why resolved-authority actions remain unavailable.</summary>
    public string? ParticipantAuthorityUnavailableReason { get; init; }

    /// <summary>Gets the field-level participant redactions applied consistently across visible and off-surface outputs.</summary>
    public IReadOnlyList<string> ParticipantFieldRedactions { get; init; } = [];

    public bool IsAiResponseActive
        => AiResponseProgress is { IsTerminal: false } &&
            ProjectConversationAiResponseProgressStates.IsActive(AiResponseProgress.State);
}
