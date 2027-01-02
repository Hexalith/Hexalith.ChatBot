using System.Reflection;

namespace Hexalith.ChatBot.Contracts.Messages;

public static class ChatBotMessageCodes
{
    public const string GenericDenial = "generic_denial";
    public const string CommandAccepted = "command_accepted";
    /// <summary>Canonical command execution is disabled until the required acceptance gates are satisfied.</summary>
    public const string CanonicalExecutionUnavailable = "canonical_execution_unavailable";
    /// <summary>The request must be resubmitted through the distinct governed effect proposal chain.</summary>
    public const string ApprovalRequired = "approval-required";
    /// <summary>Classification cannot authorize this operation; remediation requires a new linked request.</summary>
    public const string ClassifierIndeterminate = "classifier-indeterminate";
    public const string CommandContractInvalid = "command_contract_invalid";
    public const string AssociationCorrectionCaseResolutionUnavailable = "association_correction_case_resolution_unavailable";
    public const string AssociationCorrectionStoreUnavailable = "association_correction_store_unavailable";
    public const string MemoriesCorrectionFailed = "memories_correction_failed";
    public const string MemoriesCorrectionInvalidStatus = "memories_correction_invalid_status";
    public const string MemoriesCorrectionTimedOut = "memories_correction_timed_out";
    public const string M0StoreInvalidationFailed = "m0_store_invalidation_failed";
    public const string VectorReindexFailed = "vector_reindex_failed";
    public const string VectorReindexSloExceeded = "vector_reindex_slo_exceeded";
    /// <summary>
    /// The full FR77 reason-code catalog, derived by reflection over the <see cref="string"/> constants declared on
    /// this type. Exposed as a single reusable set so reason-code validators (the degraded-dependency incident and
    /// the runbook-diagnostic completeness checks) test membership against the live catalog rather than a
    /// hand-copied subset that could silently drift.
    /// </summary>
    public static IReadOnlyCollection<string> All { get; } =
        typeof(ChatBotMessageCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(field => field is { IsLiteral: true, IsInitOnly: false } && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

    public const string AuthenticationDenied = "authentication_denied";
    public const string AuthorizationDenied = "authorization_denied";
    public const string AuditUnavailable = "audit_unavailable";
    public const string IdempotencyConflictCommandExecution = "idempotency_conflict_command_execution";
    public const string IdempotencyConflictMessageIntake = "idempotency_conflict_message_intake";
    public const string IdempotencyConflictCorrection = "idempotency_conflict_correction";
    public const string IdempotencyConflictRetry = "idempotency_conflict_retry";
    public const string IdempotencyConflictOutboundDraftCreation = "idempotency_conflict_outbound_draft_creation";
    public const string IdempotencyConflictOutboundSend = "idempotency_conflict_outbound_send";
    /// <summary>The safe conflict code for participant resolution.</summary>
    public const string IdempotencyConflictParticipantResolution = "idempotency_conflict_participant_resolution";
    /// <summary>The safe conflict code for association scoring.</summary>
    public const string IdempotencyConflictAssociationScoring = "idempotency_conflict_association_scoring";
    /// <summary>The safe conflict code for association threshold policy.</summary>
    public const string IdempotencyConflictAssociationThresholdPolicy = "idempotency_conflict_association_threshold_policy";
    /// <summary>The safe conflict code for low risk ai assistance.</summary>
    public const string IdempotencyConflictLowRiskAiAssistance = "idempotency_conflict_low_risk_ai_assistance";
    /// <summary>The safe conflict code for approval decision.</summary>
    public const string IdempotencyConflictApprovalDecision = "idempotency_conflict_approval_decision";
    /// <summary>The safe conflict code for approved ai action execution.</summary>
    public const string IdempotencyConflictApprovedAiActionExecution = "idempotency_conflict_approved_ai_action_execution";
    /// <summary>The safe conflict code for ai action proposal.</summary>
    public const string IdempotencyConflictAiActionProposal = "idempotency_conflict_ai_action_proposal";
    public const string InvalidLifecycleTransition = "invalid_lifecycle_transition";
    public const string RefusalBlockedAction = "refusal_blocked_action";
    public const string DependencyDegraded = "dependency_degraded";
    public const string FailedAttachment = "failed_attachment";
    public const string FailedCommand = "failed_command";
    public const string DegradedMailbox = "degraded_mailbox";
    public const string UnresolvedParticipant = "unresolved_participant";
    public const string UnauthorizedParticipant = "unauthorized_participant";
    public const string ParticipantDirectoryDegraded = "participant_directory_degraded";
    public const string InvalidThresholdPolicy = "invalid_threshold_policy";
    public const string UnauthorizedThresholdUpdate = "unauthorized_threshold_update";
    public const string AssociationAmbiguousRouted = "association_ambiguous_routed";
    public const string AssociationScorerFailedClosed = "association_scorer_failed_closed";
    public const string AssociationScorerUnavailable = "association_scorer_unavailable";
    public const string AssociationConflictingDeterministicEvidence = "association_conflicting_deterministic_evidence";
    public const string AssociationContextUnavailable = "association_context_unavailable";
    public const string AssociationCandidateSuppressed = "association_candidate_suppressed";
    public const string IdempotencyConflictAssociationDecision = "idempotency_conflict_association_decision";
    public const string AssociationDecisionAccepted = "association_decision_accepted";
    public const string AssociationDecisionRejected = "association_decision_rejected";
    public const string AssociationDecisionDeferred = "association_decision_deferred";
    public const string AssociationDecisionNeedsReview = "association_decision_needs_review";
    public const string AssociationAlreadyDecided = "association_already_decided";
    public const string AssociationEvidenceExpired = "association_evidence_expired";
    public const string AssociationStaleEvidence = "association_stale_evidence";
    public const string AssociationUnauthorizedProjectSuppressed = "association_unauthorized_project_suppressed";
    public const string AssociationCorrectionAccepted = "association_correction_accepted";
    public const string AssociationAlreadyCorrected = "association_already_corrected";
    public const string AssociationCorrectionStaleEvidence = "association_correction_stale_evidence";
    public const string AssociationCorrectionTargetUnauthorizedSuppressed = "association_correction_target_unauthorized_suppressed";
    public const string AssociationCorrectionProjectionUnavailable = "association_correction_projection_unavailable";
    public const string AssociationCorrectionAuditUnavailable = "association_correction_audit_unavailable";
    public const string AssociationCorrectionPolicyBlocked = "association_correction_policy_blocked";
    public const string AssociationCorrectionInvalidLifecycle = "association_correction_invalid_lifecycle";
    public const string AssociationCorrectionPropagationPending = "association_correction_propagation_pending";
    public const string AssociationCorrectionPropagationComplete = "association_correction_propagation_complete";
    public const string AssociationCorrectionPropagationDelayed = "association_correction_propagation_delayed";
    public const string AssociationCorrectionPropagationFailed = "association_correction_propagation_failed";
    public const string AssociationCorrectionWorkflowUnavailable = "association_correction_workflow_unavailable";
    public const string AssociationCorrectionStaleSourceVersion = "association_correction_stale_source_version";
    public const string AssociationAiContextBlocked = "association_ai_context_blocked";
    public const string ProjectAiContextPackageUnavailable = "project_ai_context_package_unavailable";
    public const string DuplicateSuppressed = "duplicate_suppressed";
    public const string RetryQueued = "retry_queued";
    public const string RetryAccepted = "retry_accepted";
    public const string RetryExhausted = "retry_exhausted";
    public const string TerminalFailure = "terminal_failure";
    public const string RecoverableMailboxDegradation = "recoverable_mailbox_degradation";
    public const string ProjectionRetryable = "projection_retryable";
    public const string ReprocessCreated = "reprocess_created";
    public const string NotificationRoutingUnauthorized = "notification_routing_unauthorized";
    public const string EscalationPolicyUnauthorized = "escalation_policy_unauthorized";
    public const string MailboxSourceDisabled = "mailbox_source_disabled";
    public const string MailboxSourceQuarantined = "mailbox_source_quarantined";
    public const string MailboxSourceRateLimited = "mailbox_source_rate_limited";
    public const string ServiceClientDisabled = "service_client_disabled";
    public const string ServiceClientQuarantined = "service_client_quarantined";
    public const string ServiceClientRateLimited = "service_client_rate_limited";
    public const string AiActorDisabled = "ai_actor_disabled";
    public const string AiActorQuarantined = "ai_actor_quarantined";
    public const string AiActorRateLimited = "ai_actor_rate_limited";
    public const string CommandCapabilityDisabled = "command_capability_disabled";
    public const string CommandCapabilityQuarantined = "command_capability_quarantined";
    public const string CommandCapabilityRateLimited = "command_capability_rate_limited";
    public const string OutboundChannelDisabled = "outbound_channel_disabled";
    public const string OutboundChannelQuarantined = "outbound_channel_quarantined";
    public const string OutboundChannelRateLimited = "outbound_channel_rate_limited";
    public const string AuthenticityStrictnessInvalid = "authenticity_strictness_invalid";
    public const string ConsentBasisMissing = "consent_basis_missing";
    public const string A6ContractUnapproved = "a6_contract_unapproved";
    /// <summary>Microsoft Graph permissions for the governed mailbox were revoked.</summary>
    public const string GraphPermissionRevoked = "graph_permission_revoked";
    /// <summary>Microsoft Graph access token for the governed mailbox expired.</summary>
    public const string GraphTokenExpired = "graph_token_expired";
    /// <summary>Microsoft Graph throttled mailbox intake requests; bounded retry applies.</summary>
    public const string GraphThrottled = "graph_throttled";
    /// <summary>Microsoft Graph returned partial mailbox access; bounded retry applies.</summary>
    public const string GraphPartialAccess = "graph_partial_access";
    /// <summary>Microsoft Graph delayed or replayed mailbox delivery; bounded retry or deduplication applies.</summary>
    public const string GraphDelayedDelivery = "graph_delayed_delivery";
    /// <summary>Microsoft Graph mailbox subscription expired and requires renewal.</summary>
    public const string GraphSubscriptionExpired = "graph_subscription_expired";
    /// <summary>Microsoft Graph mailbox permissions drifted from governed configuration.</summary>
    public const string GraphPermissionDrift = "graph_permission_drift";
    /// <summary>Mailbox event does not match a governed mailbox scope.</summary>
    public const string MailboxScopeMismatch = "mailbox_scope_mismatch";
    /// <summary>Mailbox item was intentionally skipped by an explicit out-of-scope mailbox rule.</summary>
    public const string MailboxOutOfScopeSkipped = "mailbox_out_of_scope_skipped";
    /// <summary>A bounded worker lease expired before completion; safe idempotent retry applies.</summary>
    public const string WorkflowLeaseExpired = "workflow_lease_expired";
    /// <summary>Poison work was isolated into quarantine/dead-letter without affecting sibling partitions.</summary>
    public const string WorkflowPoisonQuarantined = "workflow_poison_quarantined";
    /// <summary>Association evaluation failed terminally; authorized reprocessing creates a linked successor.</summary>
    public const string AssociationFailed = "association_failed";
    /// <summary>Association workflow was intentionally skipped as duplicate or out-of-scope.</summary>
    public const string AssociationSkipped = "association_skipped";
    /// <summary>Immutable source was rescored against current candidates after snapshot drift.</summary>
    public const string AssociationRescored = "association_rescored";
    /// <summary>A linked immutable mailbox intake retry attempt was started.</summary>
    public const string MailboxIntakeRetryStarted = "mailbox_intake_retry_started";
    /// <summary>Untrusted instruction-like content was detected and contained before model or tool invocation.</summary>
    public const string UntrustedInstructionDetected = "untrusted-instruction-detected";
}
