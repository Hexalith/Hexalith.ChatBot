using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.UI.Design;

using Microsoft.Extensions.Localization;

namespace Hexalith.ChatBot.UI.Localization;

/// <summary>
/// Typed phrase-level localizer for governed ChatBot UI surfaces.
/// </summary>
public sealed class ChatBotUiTextLocalizer(IStringLocalizer<SharedResource> localizer)
{
    private const int MaxCatalogEntryCacheSize = 256;

    private readonly Dictionary<(string Locale, string CodeHash), ChatBotMessageCatalogEntry> _catalogEntryCache = [];

    public string this[string key] => Get(key);

    public string Get(string key, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        LocalizedString value = arguments.Length == 0 ? localizer[key] : localizer[key, arguments];
        if (value.ResourceNotFound)
        {
            throw new InvalidOperationException($"Missing ChatBot UI localization resource '{key}'.");
        }

        return value.Value;
    }

    public string ActorCategoryLabel(ChatBotActorCategory category)
        => Get(ChatBotGovernedUiText.GetActorCategoryResourceKey(category));

    public string ActorBadgeAccessibleLabel(ChatBotActorCategory category, string displayLabel)
        => Get(ChatBotUiTextKey.ActorBadgeAccessibleLabel, ActorCategoryLabel(category), displayLabel);

    public string ActorBadgeAccessibleLabel(
        ChatBotActorCategory category,
        string displayLabel,
        string? originLabel,
        string? roleLabel = null,
        string? authorityPostureLabel = null)
    {
        List<string> contextParts = [];
        if (!string.IsNullOrWhiteSpace(roleLabel))
        {
            contextParts.Add(roleLabel);
        }

        if (!string.IsNullOrWhiteSpace(originLabel))
        {
            contextParts.Add($"{Get(ChatBotUiTextKey.ActorOriginLabel)}: {originLabel}");
        }

        if (!string.IsNullOrWhiteSpace(authorityPostureLabel))
        {
            contextParts.Add(authorityPostureLabel);
        }

        return contextParts.Count == 0
            ? ActorBadgeAccessibleLabel(category, displayLabel)
            : Get(ChatBotUiTextKey.ActorBadgeAccessibleLabelWithContext, ActorCategoryLabel(category), displayLabel, string.Join(", ", contextParts));
    }

    public string ActorOriginText(string? originToken)
        => Get(originToken?.Trim().ToLowerInvariant() switch
        {
            "ui" or "api" or "ui-api" or "ui-composer" or "uicomposer" => ChatBotUiTextKey.ActorOriginUiApi,
            "mailbox" or "m365-mailbox-intake" or "m365mailboxintake" => ChatBotUiTextKey.ActorOriginMailbox,
            "worker" or "background-worker" => ChatBotUiTextKey.ActorOriginWorker,
            "service" or "service-client" => ChatBotUiTextKey.ActorOriginService,
            "cli" => ChatBotUiTextKey.ActorOriginCli,
            "mcp" => ChatBotUiTextKey.ActorOriginMcp,
            "ai" or "ai-actor" => ChatBotUiTextKey.ActorOriginAi,
            "system" or "system-process" or "workflow" => ChatBotUiTextKey.ActorOriginSystem,
            "external" or "external-party" => ChatBotUiTextKey.ActorOriginExternal,
            _ => ChatBotUiTextKey.ActorOriginMailbox,
        });

    public string ActorAuthorityPostureText(string? postureToken)
        => Get(postureToken?.Trim().ToLowerInvariant() switch
        {
            "resolved-party" => ChatBotUiTextKey.ActorAuthorityResolvedParty,
            "non-authoritative-external" => ChatBotUiTextKey.ActorAuthorityNonAuthoritativeExternal,
            "non-authoritative-service" => ChatBotUiTextKey.ActorAuthorityNonAuthoritativeService,
            "non-authoritative-ai" => ChatBotUiTextKey.ActorAuthorityNonAuthoritativeAi,
            "non-authoritative-display" => ChatBotUiTextKey.ActorAuthorityNonAuthoritativeDisplay,
            "unresolved-no-authority" => ChatBotUiTextKey.ActorAuthorityUnresolved,
            "stale-no-authority" => ChatBotUiTextKey.ActorAuthorityStale,
            "restricted-no-authority" => ChatBotUiTextKey.ActorAuthorityRestricted,
            _ => ChatBotUiTextKey.ActorAuthorityNonAuthoritativeDisplay,
        });

    public string ParticipantSourceRoleText(string? roleToken)
        => Get(roleToken?.Trim().ToLowerInvariant() switch
        {
            "sender" => ChatBotUiTextKey.ParticipantSourceRoleSender,
            "recipient" => ChatBotUiTextKey.ParticipantSourceRoleRecipient,
            _ => ChatBotUiTextKey.ParticipantSourceRoleRedacted,
        });

    public string ParticipantDisplayStateText(string? stateToken)
        => Get(stateToken?.Trim().ToLowerInvariant() switch
        {
            "available" => ChatBotUiTextKey.ParticipantDisplayStateAvailable,
            "stable-id-fallback" or "stableidfallback" => ChatBotUiTextKey.ParticipantDisplayStateStableIdFallback,
            "stale" => ChatBotUiTextKey.ParticipantDisplayStateStale,
            "redacted" => ChatBotUiTextKey.ParticipantDisplayStateRedacted,
            "unauthorized" => ChatBotUiTextKey.ParticipantDisplayStateUnauthorized,
            _ => ChatBotUiTextKey.ParticipantDisplayStateUnavailable,
        });

    public string ParticipantAuthorityUnavailableText(string? reasonToken)
        => Get(reasonToken?.Trim().ToLowerInvariant() switch
        {
            "stale-participant-display" => ChatBotUiTextKey.ParticipantAuthorityUnavailableStale,
            "participant-display-unavailable" => ChatBotUiTextKey.ParticipantAuthorityUnavailableDirectory,
            "participant-redacted" => ChatBotUiTextKey.ParticipantAuthorityUnavailableRedacted,
            "participant-unauthorized" => ChatBotUiTextKey.ParticipantAuthorityUnavailableUnauthorized,
            "non-authoritative-actor" => ChatBotUiTextKey.ParticipantAuthorityUnavailableNonAuthoritative,
            _ => ChatBotUiTextKey.ParticipantAuthorityUnavailableUnresolved,
        });

    public string ActorBadgeResolveAccessibleLabel(ChatBotActorCategory category, string displayLabel)
        => Get(ChatBotUiTextKey.ActorBadgeResolveAccessibleLabel, ActorCategoryLabel(category), displayLabel);

    public string ActorTypeLabel(ActorType actorType)
        => Get(actorType switch
        {
            ActorType.Human => ChatBotUiTextKey.ActorLabelHuman,
            ActorType.Ai => ChatBotUiTextKey.ActorLabelAi,
            ActorType.Service => ChatBotUiTextKey.ActorLabelService,
            ActorType.System => ChatBotUiTextKey.ActorLabelSystem,
            _ => throw new ArgumentOutOfRangeException(nameof(actorType), actorType, null),
        });

    public string BlockedReasonLabel(ChatBotBlockedReason reason)
        => Get(ChatBotGovernedUiText.GetBlockedReasonResourceKey(reason));

    /// <summary>Builds the accessible label from the same headline and guidance shown visibly.</summary>
    /// <param name="headline">The resolved localized headline.</param>
    /// <param name="reasonText">The safe localized explanation.</param>
    /// <param name="safeNextAction">The localized permitted action or guidance.</param>
    /// <returns>The complete localized accessible label.</returns>
    public string BlockedStateAccessibleLabel(string headline, string reasonText, string safeNextAction)
        => Get(ChatBotUiTextKey.BlockedStateAccessibleLabel, headline, reasonText, safeNextAction);

    public string ConfidenceBandLabel(ThresholdBand band)
        => Get(band switch
        {
            ThresholdBand.Below => ChatBotUiTextKey.ConfidenceBandBelow,
            ThresholdBand.Within => ChatBotUiTextKey.ConfidenceBandWithin,
            ThresholdBand.Above => ChatBotUiTextKey.ConfidenceBandAbove,
            ThresholdBand.Critical => ChatBotUiTextKey.ConfidenceBandCritical,
            _ => throw new ArgumentOutOfRangeException(nameof(band), band, null),
        });

    /// <summary>
    /// Resolves a localized band label from the wire token. Supports both threshold-band wire values
    /// (<c>auto</c>, <c>ambiguous</c>, <c>fail-closed</c>) and legacy threshold labels.
    /// </summary>
    public string ConfidenceBandLabel(string? wireBand)
        => Get(wireBand switch
        {
            "auto" or "Auto" => ChatBotUiTextKey.ConfidenceBandAuto,
            "ambiguous" or "Ambiguous" => ChatBotUiTextKey.ConfidenceBandAmbiguous,
            "fail-closed" or "FailClosed" => ChatBotUiTextKey.ConfidenceBandFailClosed,
            "below" or "Below" => ChatBotUiTextKey.ConfidenceBandBelow,
            "within" or "Within" => ChatBotUiTextKey.ConfidenceBandWithin,
            "above" or "Above" => ChatBotUiTextKey.ConfidenceBandAbove,
            "critical" or "Critical" => ChatBotUiTextKey.ConfidenceBandCritical,
            _ => ChatBotUiTextKey.ConfidenceBandAmbiguous,
        });

    /// <summary>Resolves a localized freshness state label from the canonical wire freshness token.</summary>
    /// <param name="freshnessState">The canonical wire token (<c>fresh</c>, <c>stale</c>, <c>expired</c>, or <c>unavailable</c>).</param>
    /// <returns>The localized freshness label.</returns>
    public string EvidenceFreshnessLabel(string? freshnessState)
        => Get(freshnessState switch
        {
            "fresh" or "Fresh" => ChatBotUiTextKey.ApprovalEvidenceFreshnessFresh,
            "stale" or "Stale" => ChatBotUiTextKey.ApprovalEvidenceFreshnessStale,
            "expired" or "Expired" => ChatBotUiTextKey.ApprovalEvidenceFreshnessExpired,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string AssociationLifecycleStateLabel(string? lifecycleState)
        => Get(lifecycleState switch
        {
            "Received" => ChatBotUiTextKey.AssociationLifecycleReceived,
            "Proposed" => ChatBotUiTextKey.AssociationLifecycleProposed,
            "Associated" => ChatBotUiTextKey.AssociationLifecycleAssociated,
            "Rejected" => ChatBotUiTextKey.AssociationLifecycleRejected,
            "Deferred" => ChatBotUiTextKey.AssociationLifecycleDeferred,
            "NeedsReview" => ChatBotUiTextKey.AssociationLifecycleNeedsReview,
            "Failed" => ChatBotUiTextKey.AssociationLifecycleFailed,
            "Skipped" => ChatBotUiTextKey.AssociationLifecycleSkipped,
            "Corrected" => ChatBotUiTextKey.AssociationLifecycleCorrected,
            "Correcting" => ChatBotUiTextKey.AssociationLifecycleCorrecting,
            "CorrectionDelayed" or "Correction-delayed" => ChatBotUiTextKey.AssociationLifecycleCorrectionDelayed,
            _ => ChatBotUiTextKey.AssociationLifecycleUnknown,
        });

    /// <summary>Describes the authorized mailbox projection freshness without implying source authority.</summary>
    /// <param name="state">The state carried by the typed query.</param>
    /// <returns>The localized status.</returns>
    public string MailboxAssociationContextLabel(Client.Generated.MailboxAssociationContextState state)
        => Get(state switch
        {
            Client.Generated.MailboxAssociationContextState.Current => ChatBotUiTextKey.MailboxContextCurrent,
            Client.Generated.MailboxAssociationContextState.Missing => ChatBotUiTextKey.MailboxContextMissing,
            Client.Generated.MailboxAssociationContextState.Stale => ChatBotUiTextKey.MailboxContextStale,
            Client.Generated.MailboxAssociationContextState.Rebuilding => ChatBotUiTextKey.MailboxContextRebuilding,
            _ => ChatBotUiTextKey.MailboxContextUnavailable,
        });

    public string AssociationOutcomeLabel(string? outcome)
        => Get(outcome switch
        {
            "auto-associated" => ChatBotUiTextKey.AssociationOutcomeAutoAssociated,
            "candidates-generated" => ChatBotUiTextKey.AssociationOutcomeCandidatesGenerated,
            "failed-closed" or "fail-closed" => ChatBotUiTextKey.AssociationOutcomeFailedClosed,
            "auto" => ChatBotUiTextKey.AssociationOutcomeAuto,
            "ambiguous" => ChatBotUiTextKey.AssociationOutcomeAmbiguous,
            _ => ChatBotUiTextKey.AssociationOutcomeUnknown,
        });

    public string EvidenceStateLabel(ChatBotEvidenceState state)
        => Get(ChatBotGovernedUiText.GetEvidenceStateResourceKey(state));

    public string EvidenceAccessibleLabel(ChatBotEvidenceState state, string label, string? reason)
        => string.IsNullOrWhiteSpace(reason)
            ? Get(ChatBotUiTextKey.EvidenceAccessibleLabel, EvidenceStateLabel(state), label)
            : Get(ChatBotUiTextKey.EvidenceAccessibleLabelWithReason, EvidenceStateLabel(state), label, reason);

    public string ParticipantStatusLabel(string? status)
        => Get(status switch
        {
            "Resolved" or "resolved" => ChatBotUiTextKey.ParticipantStatusResolved,
            "Unresolved" or "unresolved" => ChatBotUiTextKey.ParticipantStatusUnresolved,
            "Rejected" or "rejected" => ChatBotUiTextKey.ParticipantStatusRejected,
            "Quarantined" or "quarantined" => ChatBotUiTextKey.ParticipantStatusQuarantined,
            "Blocked" or "blocked" => ChatBotUiTextKey.ParticipantStatusBlocked,
            _ => ChatBotUiTextKey.ParticipantStatusUnknown,
        });

    public string ParticipantBlockedReasonLabel(string? reason)
        => Get(reason switch
        {
            "NotFound" => ChatBotUiTextKey.ParticipantBlockedReasonNotFound,
            "AmbiguousMatch" => ChatBotUiTextKey.ParticipantBlockedReasonAmbiguousMatch,
            "RestrictedParty" => ChatBotUiTextKey.ParticipantBlockedReasonRestrictedParty,
            "ErasedParty" => ChatBotUiTextKey.ParticipantBlockedReasonErasedParty,
            "TenantMismatch" => ChatBotUiTextKey.ParticipantBlockedReasonTenantMismatch,
            "DirectoryDegraded" => ChatBotUiTextKey.ParticipantBlockedReasonDirectoryDegraded,
            "DirectoryUnavailable" => ChatBotUiTextKey.ParticipantBlockedReasonDirectoryUnavailable,
            "InvalidEvidence" => ChatBotUiTextKey.ParticipantBlockedReasonInvalidEvidence,
            "UnauthorizedActor" => ChatBotUiTextKey.ParticipantBlockedReasonUnauthorizedActor,
            "UnresolvedParticipant" => ChatBotUiTextKey.ParticipantBlockedReasonUnresolvedParticipant,
            _ => ChatBotUiTextKey.ParticipantBlockedReasonUnknown,
        });

    public string ParticipantReviewActionLabel(string action)
        => Get(action switch
        {
            "Link" => ChatBotUiTextKey.ParticipantReviewActionLink,
            "CreatePending" => ChatBotUiTextKey.ParticipantReviewActionCreatePending,
            "Reject" => ChatBotUiTextKey.ParticipantReviewActionReject,
            "Quarantine" => ChatBotUiTextKey.ParticipantReviewActionQuarantine,
            "Resume" => ChatBotUiTextKey.ParticipantReviewActionResume,
            _ => ChatBotUiTextKey.ParticipantReviewActionUnknown,
        });

    public string AttachmentStatusLabel(string? status)
        => Get(status switch
        {
            "Captured" or "captured" => ChatBotUiTextKey.AttachmentStatusCaptured,
            "Pending" or "pending" => ChatBotUiTextKey.AttachmentStatusPending,
            "Unavailable" or "unavailable" => ChatBotUiTextKey.AttachmentStatusUnavailable,
            "Rejected" or "rejected" => ChatBotUiTextKey.AttachmentStatusRejected,
            "Unsafe" or "unsafe" => ChatBotUiTextKey.AttachmentStatusUnsafe,
            "Failed" or "failed" => ChatBotUiTextKey.AttachmentStatusFailed,
            "Retryable" or "retryable" => ChatBotUiTextKey.AttachmentStatusRetryable,
            _ => ChatBotUiTextKey.AttachmentStatusUnavailable,
        });

    public string DecisionKindLabel(string? kind)
        => Get(kind switch
        {
            "Associate" or "associate" => ChatBotUiTextKey.DecisionKindAssociate,
            "Reject" or "reject" => ChatBotUiTextKey.DecisionKindReject,
            "Defer" or "defer" => ChatBotUiTextKey.DecisionKindDefer,
            "NeedsReview" or "needs-review" => ChatBotUiTextKey.DecisionKindNeedsReview,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string CorrectionKindLabel(string? kind)
        => Get(kind switch
        {
            "ProjectReassignment" or "project-reassignment" => ChatBotUiTextKey.CorrectionKindProjectReassignment,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string RedactionStateLabel(string? state)
        => Get(state switch
        {
            "Permitted" or "permitted" => ChatBotUiTextKey.DecisionPermittedValue,
            "Metadata_only" or "metadata_only" or "metadata-only" => ChatBotUiTextKey.DecisionMetadataOnlyValue,
            "Redacted" or "redacted" => ChatBotUiTextKey.DecisionRedactedValue,
            "Audit_only" or "audit_only" or "audit-only" => ChatBotUiTextKey.DecisionAuditOnlyValue,
            "Unauthorized" or "unauthorized" => ChatBotUiTextKey.DecisionUnauthorizedValue,
            "Unavailable" or "unavailable" => ChatBotUiTextKey.DecisionUnavailableValue,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    /// <summary>Resolves the localized headline for an associated email's source content visibility state.</summary>
    /// <param name="contentState">Canonical wire token (<c>available</c>, <c>metadata-only</c>, <c>redacted</c>, <c>audit-only</c>, <c>stale</c>, <c>unavailable</c>, or <c>unauthorized</c>).</param>
    /// <returns>The localized content state headline.</returns>
    public string EmailContentStateLabel(string? contentState)
        => Get(contentState switch
        {
            "available" or "Available" => ChatBotUiTextKey.EmailContentStateAvailable,
            "metadata-only" or "metadata_only" or "MetadataOnly" => ChatBotUiTextKey.EmailContentStateMetadataOnly,
            "redacted" or "Redacted" => ChatBotUiTextKey.EmailContentStateRedacted,
            "audit-only" or "audit_only" or "AuditOnly" => ChatBotUiTextKey.EmailContentStateAuditOnly,
            "stale" or "Stale" => ChatBotUiTextKey.EmailContentStateStale,
            "unauthorized" or "Unauthorized" => ChatBotUiTextKey.EmailContentStateUnauthorized,
            _ => ChatBotUiTextKey.EmailContentStateUnavailable,
        });

    /// <summary>Resolves the safe localized detail text for a non-available email source content state.</summary>
    /// <param name="contentState">Canonical wire token.</param>
    /// <returns>The localized safe explanation.</returns>
    public string EmailContentStateDetail(string? contentState)
        => Get(contentState switch
        {
            "redacted" or "Redacted" => ChatBotUiTextKey.EmailContentStateRedactedDetail,
            "audit-only" or "audit_only" or "AuditOnly" => ChatBotUiTextKey.EmailContentStateAuditOnlyDetail,
            "stale" or "Stale" => ChatBotUiTextKey.EmailContentStateStaleDetail,
            "unauthorized" or "Unauthorized" => ChatBotUiTextKey.EmailContentStateUnauthorizedDetail,
            _ => ChatBotUiTextKey.EmailContentStateUnavailableDetail,
        });

    public string ClassificationKindLabel(string? kind)
        => Get(kind switch
        {
            "informational" or "Informational" => ChatBotUiTextKey.ClassificationKindInformational,
            "actionable" or "Actionable" => ChatBotUiTextKey.ClassificationKindActionable,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string DetectedActionKindLabel(string? actionKind)
        => Get(actionKind switch
        {
            "informational" or "Informational" => ChatBotUiTextKey.ClassificationKindInformational,
            "request-information" or "RequestInformation" => ChatBotUiTextKey.DetectedActionKindRequestInformation,
            "request-action" or "RequestAction" => ChatBotUiTextKey.DetectedActionKindRequestAction,
            "request-decision" or "RequestDecision" => ChatBotUiTextKey.DetectedActionKindRequestDecision,
            "inform-only" or "InformOnly" => ChatBotUiTextKey.DetectedActionKindInformOnly,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    /// <summary>Resolves the localized classification posture label for informational, actionable, indeterminate, failure, or redacted entries.</summary>
    public string IntentPostureLabel(string? posture)
        => Get(posture switch
        {
            "informational" => ChatBotUiTextKey.ClassificationKindInformational,
            "actionable" => ChatBotUiTextKey.ClassificationKindActionable,
            "indeterminate" => ChatBotUiTextKey.ClassificationKindIndeterminate,
            "failure" => ChatBotUiTextKey.ClassificationKindFailure,
            "redacted" => ChatBotUiTextKey.ClassificationKindRedacted,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    /// <summary>Resolves the localized evaluation state label for TaskIntentDetector outcomes.</summary>
    public string TaskIntentEvaluationStateLabel(string? evaluationState)
        => Get(evaluationState switch
        {
            "classified" or "Classified" => ChatBotUiTextKey.ClassificationEvalStateClassified,
            "indeterminate" or "Indeterminate" => ChatBotUiTextKey.ClassificationEvalStateIndeterminate,
            "low-confidence" or "LowConfidence" => ChatBotUiTextKey.ClassificationEvalStateLowConfidence,
            "conflicting-evidence" or "ConflictingEvidence" => ChatBotUiTextKey.ClassificationEvalStateConflictingEvidence,
            "source-version-mismatch" or "SourceVersionMismatch" => ChatBotUiTextKey.ClassificationEvalStateSourceVersionMismatch,
            "malformed-offsets" or "MalformedOffsets" => ChatBotUiTextKey.ClassificationEvalStateMalformedOffsets,
            "detector-failure" or "DetectorFailure" => ChatBotUiTextKey.ClassificationEvalStateDetectorFailure,
            "detector-unavailable" or "DetectorUnavailable" => ChatBotUiTextKey.ClassificationEvalStateDetectorUnavailable,
            "provider-unavailable" or "ProviderUnavailable" => ChatBotUiTextKey.ClassificationEvalStateProviderUnavailable,
            "redacted" or "Redacted" => ChatBotUiTextKey.ClassificationEvalStateRedacted,
            _ => ChatBotUiTextKey.ClassificationEvalStateIndeterminate,
        });

    /// <summary>Resolves localized read-only safe guidance for later governed disposition.</summary>
    public string IntentSafeGuidanceLabel(string? guidanceCode, string? evaluationState, string? intentCategory)
    {
        if (!string.IsNullOrWhiteSpace(guidanceCode))
        {
            string? key = guidanceCode switch
            {
                "intent_guidance_informational_only" => ChatBotUiTextKey.IntentGuidanceInformationalOnly,
                "intent_guidance_actionable_governed_review" => ChatBotUiTextKey.IntentGuidanceActionableGovernedReview,
                "intent_guidance_indeterminate_manual_review" => ChatBotUiTextKey.IntentGuidanceIndeterminateManualReview,
                "intent_guidance_refresh_and_inspect_source" => ChatBotUiTextKey.IntentGuidanceRefreshAndInspectSource,
                "intent_guidance_manual_review_detector_unavailable" => ChatBotUiTextKey.IntentGuidanceManualReviewDetectorUnavailable,
                "intent_guidance_redacted_restricted" => ChatBotUiTextKey.IntentGuidanceRedactedRestricted,
                "intent_guidance_untrusted_instruction_contained" => ChatBotUiTextKey.IntentGuidanceUntrustedInstructionContained,
                _ => null,
            };
            if (key is not null)
            {
                return Get(key);
            }
        }

        return evaluationState switch
        {
            "redacted" => Get(ChatBotUiTextKey.IntentGuidanceRedactedRestricted),
            "source-version-mismatch" or "malformed-offsets" => Get(ChatBotUiTextKey.IntentGuidanceRefreshAndInspectSource),
            "detector-failure" or "detector-unavailable" or "provider-unavailable" => Get(ChatBotUiTextKey.IntentGuidanceManualReviewDetectorUnavailable),
            "indeterminate" or "low-confidence" or "conflicting-evidence" => Get(ChatBotUiTextKey.IntentGuidanceIndeterminateManualReview),
            _ when intentCategory is "request-information" or "request-action" or "request-decision" => Get(ChatBotUiTextKey.IntentGuidanceActionableGovernedReview),
            _ => Get(ChatBotUiTextKey.IntentGuidanceInformationalOnly),
        };
    }

    public string ReviewHistoryActionLabel(string? actionCode)
        => Get(actionCode switch
        {
            "classification-projected" => ChatBotUiTextKey.ReviewHistoryActionClassificationProjected,
            "review-note" => ChatBotUiTextKey.ReviewHistoryNote,
            "task-transition" => ChatBotUiTextKey.ReviewHistoryTask,
            "command-accepted" => ChatBotUiTextKey.ReviewHistoryCommand,
            "association-decision" => ChatBotUiTextKey.ReviewHistoryActionAssociationDecision,
            "association-correction" => ChatBotUiTextKey.ReviewHistoryActionAssociationCorrection,
            "approval-event" or "request" or "decision" or "outcome" => ChatBotUiTextKey.ReviewHistoryActionApprovalEvent,
            "ai-outcome" or "proposal" or "denial" or "refusal" or "approval-linked" or "execution-started" or "execution-succeeded" or "execution-failed" or "outcome-recorded" or "corrected-context-invalidated" => ChatBotUiTextKey.ReviewHistoryActionAiOutcome,
            "failure-state" or "failure" or "retry-queued" or "retry-accepted" or "retry-exhausted" or "blocked" or "duplicate-suppressed" or "dependency-degraded" or "projection-retryable" or "terminal-failure" or "reprocess-created" => ChatBotUiTextKey.ReviewHistoryActionFailureState,
            "attachment-reviewed" => ChatBotUiTextKey.ReviewHistoryActionAttachmentReviewed,
            "attachment-storage" => ChatBotUiTextKey.AttachmentStorageStatusLabel,
            "participant-reviewed" => ChatBotUiTextKey.ReviewHistoryActionParticipantReviewed,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string ReviewHistoryDecisionLabel(string? resourceKind, string? decisionCode)
        => resourceKind switch
        {
            "email" => ClassificationKindLabel(decisionCode),
            "association" => DecisionKindLabel(decisionCode) is { } decision && decision != Get(ChatBotUiTextKey.DecisionUnavailableValue)
                ? decision
                : CorrectionKindLabel(decisionCode),
            "approval" => ApprovalDecisionKindLabel(decisionCode) is { } decision && decision != Get(ChatBotUiTextKey.DecisionUnavailableValue)
                ? decision
                : ApprovalStatusLabel(decisionCode),
            "ai-outcome" => AiOutcomeStatusLabel(decisionCode),
            "failure-state" => FailureStatusLabel(decisionCode),
            "attachment" => AttachmentStatusLabel(decisionCode),
            "participant" => ParticipantStatusLabel(decisionCode),
            _ => Get(ChatBotUiTextKey.DecisionUnavailableValue),
        };

    public string AssociationSignalClassLabel(string? signalClass)
        => Get(signalClass switch
        {
            "explicit-project-identifier" or "ExplicitProjectIdentifier" => ChatBotUiTextKey.WhyProjectSignalClassExplicitProjectIdentifier,
            "mailbox-routing-rule" or "MailboxRoutingRule" => ChatBotUiTextKey.WhyProjectSignalClassMailboxRoutingRule,
            "conversation-thread-identifier" or "ConversationThreadIdentifier" => ChatBotUiTextKey.WhyProjectSignalClassThreadIdentifier,
            "human-selection" or "HumanSelection" => ChatBotUiTextKey.WhyProjectSignalClassHumanSelection,
            "correction" or "Correction" => ChatBotUiTextKey.WhyProjectSignalClassCorrection,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    /// <summary>Resolves a localized candidate-visibility rule description from the canonical wire token.</summary>
    public string CandidateVisibilityRuleLabel(string? ruleToken)
        => Get(ruleToken switch
        {
            "current-project-only" or "CurrentProjectOnly" => ChatBotUiTextKey.WhyProjectCandidateVisibilityCurrentProjectOnly,
            "redacted-scope" or "RedactedScope" => ChatBotUiTextKey.WhyProjectCandidateVisibilityRedactedScope,
            _ => ChatBotUiTextKey.WhyProjectCandidateVisibilityAuthorizedOnly,
        });

    public string ApprovalEventKindLabel(string? kind)
        => Get(kind switch
        {
            "request" or "Request" => ChatBotUiTextKey.ApprovalEventKindRequest,
            "decision" or "Decision" => ChatBotUiTextKey.ApprovalEventKindDecision,
            "outcome" or "Outcome" => ChatBotUiTextKey.ApprovalEventKindOutcome,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string ApprovalStatusLabel(string? status)
        => Get(status switch
        {
            "pending" or "Pending" => ChatBotUiTextKey.ApprovalStatusPending,
            "approved" or "Approved" => ChatBotUiTextKey.ApprovalStatusApproved,
            "rejected" or "Rejected" => ChatBotUiTextKey.ApprovalStatusRejected,
            "revision-requested" or "RevisionRequested" => ChatBotUiTextKey.ApprovalStatusRevisionRequested,
            "cancelled" or "Cancelled" => ChatBotUiTextKey.ApprovalStatusCancelled,
            "executed" or "Executed" => ChatBotUiTextKey.ApprovalStatusExecuted,
            "expired" or "Expired" => ChatBotUiTextKey.ApprovalStatusExpired,
            "invalidated" or "Invalidated" => ChatBotUiTextKey.ApprovalStatusInvalidated,
            "failed" or "Failed" => ChatBotUiTextKey.ApprovalStatusFailed,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string ApprovalDecisionKindLabel(string? kind)
        => Get(kind switch
        {
            "approve" or "Approve" => ChatBotUiTextKey.ApprovalDecisionKindApprove,
            "reject" or "Reject" => ChatBotUiTextKey.ApprovalDecisionKindReject,
            "request-revision" or "RequestRevision" => ChatBotUiTextKey.ApprovalDecisionKindRequestRevision,
            "cancel" or "Cancel" => ChatBotUiTextKey.ApprovalDecisionKindCancel,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string ApprovalEvidenceFreshnessLabel(string? freshness)
        => Get(freshness switch
        {
            "fresh" or "Fresh" => ChatBotUiTextKey.ApprovalEvidenceFreshnessFresh,
            "stale" or "Stale" => ChatBotUiTextKey.ApprovalEvidenceFreshnessStale,
            "expired" or "Expired" => ChatBotUiTextKey.ApprovalEvidenceFreshnessExpired,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string ApprovalDisabledReasonLabel(string? reason)
        => Get(reason switch
        {
            "insufficient-authority" or "InsufficientAuthority" => ChatBotUiTextKey.ApprovalDisabledReasonInsufficientAuthority,
            "state-not-permitted" or "StateNotPermitted" => ChatBotUiTextKey.ApprovalDisabledReasonStateNotPermitted,
            "dependency-degraded" or "DependencyDegraded" => ChatBotUiTextKey.ApprovalDisabledReasonDependencyDegraded,
            "awaiting-other-actor" or "AwaitingOtherActor" => ChatBotUiTextKey.ApprovalDisabledReasonAwaitingOtherActor,
            "policy-blocked" or "PolicyBlocked" => ChatBotUiTextKey.ApprovalDisabledReasonPolicyBlocked,
            "evidence-expired" or "EvidenceExpired" => ChatBotUiTextKey.ApprovalDisabledReasonEvidenceExpired,
            "audit-unavailable" or "AuditUnavailable" => ChatBotUiTextKey.ApprovalDisabledReasonAuditUnavailable,
            "projection-pending" or "ProjectionPending" => ChatBotUiTextKey.ApprovalDisabledReasonProjectionPending,
            "duplicate-decision" or "DuplicateDecision" => ChatBotUiTextKey.ApprovalDisabledReasonDuplicateDecision,
            "conflicting-decision" or "ConflictingDecision" => ChatBotUiTextKey.ApprovalDisabledReasonConflictingDecision,
            "corrected-context-invalidated" or "CorrectedContextInvalidated" => ChatBotUiTextKey.ApprovalDisabledReasonCorrectedContextInvalidated,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string FailureStateKindLabel(string? kind)
        => Get(kind switch
        {
            "failure" or "Failure" => ChatBotUiTextKey.FailureStateKindFailure,
            "retry-queued" or "RetryQueued" => ChatBotUiTextKey.FailureStateKindRetryQueued,
            "retry-accepted" or "RetryAccepted" => ChatBotUiTextKey.FailureStateKindRetryAccepted,
            "retry-exhausted" or "RetryExhausted" => ChatBotUiTextKey.FailureStateKindRetryExhausted,
            "blocked" or "Blocked" => ChatBotUiTextKey.FailureStateKindBlocked,
            "duplicate-suppressed" or "DuplicateSuppressed" => ChatBotUiTextKey.FailureStateKindDuplicateSuppressed,
            "dependency-degraded" or "DependencyDegraded" => ChatBotUiTextKey.FailureStateKindDependencyDegraded,
            "projection-retryable" or "ProjectionRetryable" => ChatBotUiTextKey.FailureStateKindProjectionRetryable,
            "terminal-failure" or "TerminalFailure" => ChatBotUiTextKey.FailureStateKindTerminalFailure,
            "reprocess-created" or "ReprocessCreated" => ChatBotUiTextKey.FailureStateKindReprocessCreated,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string FailureStatusLabel(string? status)
        => Get(status switch
        {
            "retryable" or "Retryable" => ChatBotUiTextKey.FailureStatusRetryable,
            "terminal" or "Terminal" => ChatBotUiTextKey.FailureStatusTerminal,
            "blocked" or "Blocked" => ChatBotUiTextKey.FailureStatusBlocked,
            "degraded" or "Degraded" => ChatBotUiTextKey.FailureStatusDegraded,
            "resolved" or "Resolved" => ChatBotUiTextKey.FailureStatusResolved,
            "unknown" or "Unknown" => ChatBotUiTextKey.FailureStatusUnknown,
            _ => ChatBotUiTextKey.FailureStatusUnknown,
        });

    public string FailureBlockedReasonLabel(string? reason)
        => Get(reason switch
        {
            "insufficient-authority" or "InsufficientAuthority" => ChatBotUiTextKey.FailureBlockedReasonInsufficientAuthority,
            "state-not-permitted" or "StateNotPermitted" => ChatBotUiTextKey.FailureBlockedReasonStateNotPermitted,
            "dependency-degraded" or "DependencyDegraded" => ChatBotUiTextKey.FailureBlockedReasonDependencyDegraded,
            "awaiting-other-actor" or "AwaitingOtherActor" => ChatBotUiTextKey.FailureBlockedReasonAwaitingOtherActor,
            "policy-blocked" or "PolicyBlocked" => ChatBotUiTextKey.FailureBlockedReasonPolicyBlocked,
            "unresolved-participant" or "UnresolvedParticipant" => ChatBotUiTextKey.FailureBlockedReasonUnresolvedParticipant,
            "participant-directory-degraded" or "ParticipantDirectoryDegraded" => ChatBotUiTextKey.FailureBlockedReasonParticipantDirectoryDegraded,
            "candidate-required" or "CandidateRequired" => ChatBotUiTextKey.FailureBlockedReasonCandidateRequired,
            "evidence-expired" or "EvidenceExpired" => ChatBotUiTextKey.FailureBlockedReasonEvidenceExpired,
            "not-authorized" or "NotAuthorized" => ChatBotUiTextKey.FailureBlockedReasonNotAuthorized,
            "projection-pending" or "ProjectionPending" => ChatBotUiTextKey.FailureBlockedReasonProjectionPending,
            "terminal-state" or "TerminalState" => ChatBotUiTextKey.FailureBlockedReasonTerminalState,
            "already-decided" or "AlreadyDecided" => ChatBotUiTextKey.FailureBlockedReasonAlreadyDecided,
            "already-corrected" or "AlreadyCorrected" => ChatBotUiTextKey.FailureBlockedReasonAlreadyCorrected,
            "audit-unavailable" or "AuditUnavailable" => ChatBotUiTextKey.FailureBlockedReasonAuditUnavailable,
            "duplicate-suppressed" or "DuplicateSuppressed" => ChatBotUiTextKey.FailureBlockedReasonDuplicateSuppressed,
            "retry-exhausted" or "RetryExhausted" => ChatBotUiTextKey.FailureBlockedReasonRetryExhausted,
            "reprocess-created" or "ReprocessCreated" => ChatBotUiTextKey.FailureBlockedReasonReprocessCreated,
            "correction-delayed" or "CorrectionDelayed" => ChatBotUiTextKey.FailureBlockedReasonCorrectionDelayed,
            "unsafe-context" or "UnsafeContext" => ChatBotUiTextKey.FailureBlockedReasonUnsafeContext,
            "disabled-action" or "DisabledAction" => ChatBotUiTextKey.FailureBlockedReasonDisabledAction,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string FailureCatalogHeadline(string? code)
        => Get(CatalogText(code, reason: false));

    public string FailureCatalogReason(string? code)
        => Get(CatalogText(code, reason: true));

    /// <summary>Resolves a catalog entry only when both phrases exist in the active locale.</summary>
    public ChatBotMessageCatalogEntry FailureCatalogEntry(string? code)
    {
        string locale = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        string codeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code ?? string.Empty)));
        lock (_catalogEntryCache)
        {
            if (_catalogEntryCache.TryGetValue((locale, codeHash), out ChatBotMessageCatalogEntry? cached))
            {
                return cached;
            }

            ChatBotMessageCatalogEntry entry = ResolveCatalogEntry(code, locale);
            if (_catalogEntryCache.Count >= MaxCatalogEntryCacheSize)
            {
                _catalogEntryCache.Clear();
            }

            _catalogEntryCache[(locale, codeHash)] = entry;
            return entry;
        }
    }

    /// <summary>Resolves safe failure copy while retaining supported failure-history outcomes.</summary>
    /// <param name="code">The catalog code received at the failure surface.</param>
    /// <returns>The compatible entry, or the terminal generic denial.</returns>
    public ChatBotMessageCatalogEntry FailureCatalogEntryForFailure(string? code)
    {
        ChatBotMessageCatalogEntry entry = FailureCatalogEntry(code);
        return entry.State is "waiting" or "completed" && entry.Code is not
            (ChatBotMessageCodes.RetryQueued or ChatBotMessageCodes.RetryAccepted or
                ChatBotMessageCodes.DuplicateSuppressed or ChatBotMessageCodes.ReprocessCreated) &&
            !entry.Code.StartsWith("idempotency_conflict_", StringComparison.Ordinal)
            ? FailureCatalogEntry(null) : entry;
    }

    private static ChatBotMessageCatalogEntry ResolveCatalogEntry(string? code, string locale)
    {
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(code);
        var resourceSet = locale is "en" or "fr"
            ? SharedResource.ResourceManager.GetResourceSet(
                locale == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo("fr"),
                createIfNotExists: true,
                tryParents: false)
            : null;
        string? headline = resourceSet?.GetString(ChatBotUiTextKey.FailureCatalogHeadlinePrefix + entry.Code);
        string? reason = resourceSet?.GetString(ChatBotUiTextKey.FailureCatalogReasonPrefix + entry.Code);
        if (!string.IsNullOrWhiteSpace(headline) && !string.IsNullOrWhiteSpace(reason))
        {
            return entry;
        }

        if (ChatBotMessageCatalog.IsKnown(code))
        {
            ChatBotMessageCatalog.RecordFallback();
        }

        return ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.GenericDenial);
    }

    private string CatalogText(string? code, bool reason)
        => (reason ? ChatBotUiTextKey.FailureCatalogReasonPrefix : ChatBotUiTextKey.FailureCatalogHeadlinePrefix)
            + FailureCatalogEntry(code).Code;

    public string FailureNextActionLabel(string? action)
        => Get(action switch
        {
            "retry-later" or "RetryLater" => ChatBotUiTextKey.FailureNextActionRetryLater,
            "request-access" or "RequestAccess" => ChatBotUiTextKey.FailureNextActionRequestAccess,
            "escalate" or "Escalate" => ChatBotUiTextKey.FailureNextActionEscalate,
            "dismiss" or "Dismiss" => ChatBotUiTextKey.FailureNextActionDismiss,
            "authenticate" or "Authenticate" => ChatBotUiTextKey.FailureNextActionAuthenticate,
            "correct-request" or "CorrectRequest" => ChatBotUiTextKey.FailureNextActionCorrectRequest,
            "none" or "None" => ChatBotUiTextKey.FailureNextActionNone,
            _ => ChatBotUiTextKey.SafeNextActionDefault,
        });

    public string OffSurfaceRedactedNotice()
        => Get(ChatBotUiTextKey.OffSurfaceRedactedNotice);

    public string OffSurfaceEscalationGuidance()
        => Get(ChatBotUiTextKey.OffSurfaceEscalationGuidance);

    public string OffSurfaceUnavailableReason()
        => Get(ChatBotUiTextKey.OffSurfaceUnavailableReason);

    public string ActiveFilterSummary(string filterDescription, int resultCount)
        => Get(ChatBotUiTextKey.ActiveFilterSummaryTemplate, filterDescription, resultCount);

    public string RecoveryDuplicateSafeRetry()
        => Get(ChatBotUiTextKey.RecoveryDuplicateSafeRetry);

    public string RecoverySafeNextAction(ChatBotRecoveryFlow flow)
        => Get(flow switch
        {
            ChatBotRecoveryFlow.AssociationReview => ChatBotUiTextKey.RecoverySafeNextActionAssociationReview,
            ChatBotRecoveryFlow.AiActionReview => ChatBotUiTextKey.RecoverySafeNextActionAiActionReview,
            ChatBotRecoveryFlow.QueueRetry => ChatBotUiTextKey.RecoverySafeNextActionQueueRetry,
            ChatBotRecoveryFlow.Correction => ChatBotUiTextKey.RecoverySafeNextActionCorrection,
            ChatBotRecoveryFlow.TenantConfiguration => ChatBotUiTextKey.RecoverySafeNextActionTenantConfiguration,
            _ => throw new ArgumentOutOfRangeException(nameof(flow), flow, null),
        });

    public string FeedbackKindLabel(ChatBotFeedbackKind kind)
        => Get(ChatBotGovernedUiText.GetFeedbackKindResourceKey(kind));

    public string RiskActionClassLabel(ChatBotRiskActionClass riskClass)
        => Get(ChatBotGovernedUiText.GetRiskActionClassResourceKey(riskClass));

    public string RiskAccessibleLabel(ChatBotRiskActionClass riskClass, string policyReason)
        => Get(ChatBotUiTextKey.RiskAccessibleLabel, RiskActionClassLabel(riskClass), policyReason);

    public string StatusAccessibleLabel(ChatBotFeedbackKind kind, string message)
        => Get(ChatBotUiTextKey.StatusAccessibleLabel, FeedbackKindLabel(kind), message);

    public string StatusSummaryFacetLabel(string? domain)
        => Get(domain switch
        {
            "association" => ChatBotUiTextKey.StatusSummaryFacetAssociation,
            "attachment" => ChatBotUiTextKey.StatusSummaryFacetAttachment,
            "task" => ChatBotUiTextKey.StatusSummaryFacetTask,
            "approval" => ChatBotUiTextKey.StatusSummaryFacetApproval,
            "command" => ChatBotUiTextKey.StatusSummaryFacetCommand,
            "failure" => ChatBotUiTextKey.StatusSummaryFacetFailure,
            "retry" => ChatBotUiTextKey.StatusSummaryFacetRetry,
            "next-action" => ChatBotUiTextKey.StatusSummaryFacetNextAction,
            _ => ChatBotUiTextKey.StatusSummaryUnknown,
        });

    public string StatusSummaryHealthLabel(string? health)
        => Get(health switch
        {
            "healthy" or "Healthy" => ChatBotUiTextKey.StatusSummaryHealthHealthy,
            "degraded" or "Degraded" => ChatBotUiTextKey.StatusSummaryHealthDegraded,
            "failed" or "Failed" => ChatBotUiTextKey.StatusSummaryHealthFailed,
            _ => ChatBotUiTextKey.StatusSummaryHealthUnknown,
        });

    public string StatusSummaryNextActionLabel(string? action)
        => Get(action switch
        {
            "none" or "None" => ChatBotUiTextKey.StatusSummaryNoUserAction,
            "wait-for-projection" or "WaitForProjection" => ChatBotUiTextKey.StatusSummaryWaitForProjection,
            "retry-later" or "RetryLater" => ChatBotUiTextKey.FailureNextActionRetryLater,
            "request-access" or "RequestAccess" => ChatBotUiTextKey.FailureNextActionRequestAccess,
            "escalate" or "Escalate" => ChatBotUiTextKey.FailureNextActionEscalate,
            _ => ChatBotUiTextKey.SafeNextActionDefault,
        });

    public string WhyUnavailableAccessibleLabel(string disabledReason)
        => Get(ChatBotUiTextKey.WhyUnavailableAccessible, disabledReason);

    public string AiOutcomeKindLabel(string? kind)
        => Get(kind switch
        {
            "proposal" or "Proposal" => ChatBotUiTextKey.AiOutcomeKindProposal,
            "denial" or "Denial" => ChatBotUiTextKey.AiOutcomeKindDenial,
            "refusal" or "Refusal" => ChatBotUiTextKey.AiOutcomeKindRefusal,
            "approval-linked" or "ApprovalLinked" => ChatBotUiTextKey.AiOutcomeKindApprovalLinked,
            "execution-started" or "ExecutionStarted" => ChatBotUiTextKey.AiOutcomeKindExecutionStarted,
            "execution-succeeded" or "ExecutionSucceeded" => ChatBotUiTextKey.AiOutcomeKindExecutionSucceeded,
            "execution-failed" or "ExecutionFailed" => ChatBotUiTextKey.AiOutcomeKindExecutionFailed,
            "outcome-recorded" or "OutcomeRecorded" => ChatBotUiTextKey.AiOutcomeKindOutcomeRecorded,
            "corrected-context-invalidated" or "CorrectedContextInvalidated" => ChatBotUiTextKey.AiOutcomeKindCorrectedContextInvalidated,
            _ => ChatBotUiTextKey.DecisionUnavailableValue,
        });

    public string AiOutcomeStatusLabel(string? status)
        => Get(status switch
        {
            "proposed" or "Proposed" => ChatBotUiTextKey.AiOutcomeStatusProposed,
            "blocked" or "Blocked" => ChatBotUiTextKey.AiOutcomeStatusBlocked,
            "denied" or "Denied" => ChatBotUiTextKey.AiOutcomeStatusDenied,
            "pending-approval" or "PendingApproval" => ChatBotUiTextKey.AiOutcomeStatusPendingApproval,
            "approved" or "Approved" => ChatBotUiTextKey.AiOutcomeStatusApproved,
            "executing" or "Executing" => ChatBotUiTextKey.AiOutcomeStatusExecuting,
            "succeeded" or "Succeeded" => ChatBotUiTextKey.AiOutcomeStatusSucceeded,
            "failed" or "Failed" => ChatBotUiTextKey.AiOutcomeStatusFailed,
            "invalidated" or "Invalidated" => ChatBotUiTextKey.AiOutcomeStatusInvalidated,
            _ => ChatBotUiTextKey.AiOutcomeStatusUnknown,
        });

    public string AiOutcomeActorTypeLabel(string? actorType)
        => Get(actorType switch
        {
            "service" or "Service" => ChatBotUiTextKey.AiOutcomeActorService,
            "system" or "System" => ChatBotUiTextKey.AiOutcomeActorSystem,
            _ => ChatBotUiTextKey.AiOutcomeActorAi,
        });

    /// <summary>Resolves the localized FR22 AI-outcome category label.</summary>
    public string AiOutcomeCategoryLabel(string? category)
        => Get(category switch
        {
            "proposal" or "Proposal" => ChatBotUiTextKey.AiOutcomeCategoryProposal,
            "allowed-response" or "AllowedResponse" => ChatBotUiTextKey.AiOutcomeCategoryAllowedResponse,
            "denied-request" or "DeniedRequest" => ChatBotUiTextKey.AiOutcomeCategoryDeniedRequest,
            "failed-request" or "FailedRequest" => ChatBotUiTextKey.AiOutcomeCategoryFailedRequest,
            "completed-execution" or "CompletedExecution" => ChatBotUiTextKey.AiOutcomeCategoryCompletedExecution,
            "ai-summary" or "AiSummary" => ChatBotUiTextKey.AiOutcomeCategoryAiSummary,
            _ => ChatBotUiTextKey.AiOutcomeCategoryProposal,
        });

    /// <summary>Resolves the localized completion/availability state label for an AI summary or outcome.</summary>
    public string AiSummaryCompletionStateLabel(string? state)
        => Get(state switch
        {
            "complete" or "Complete" => ChatBotUiTextKey.AiSummaryCompletionComplete,
            "partial" or "Partial" => ChatBotUiTextKey.AiSummaryCompletionPartial,
            "stale" or "Stale" => ChatBotUiTextKey.AiSummaryCompletionStale,
            "superseded" or "Superseded" => ChatBotUiTextKey.AiSummaryCompletionSuperseded,
            "failed" or "Failed" => ChatBotUiTextKey.AiSummaryCompletionFailed,
            "redacted" or "Redacted" => ChatBotUiTextKey.AiSummaryCompletionRedacted,
            "missing-source" or "MissingSource" => ChatBotUiTextKey.AiSummaryCompletionMissingSource,
            _ => ChatBotUiTextKey.AiSummaryCompletionUnavailable,
        });

    /// <summary>Resolves the localized explicit condition explanation for a degraded or incomplete AI summary.</summary>
    public string AiSummaryCompletionConditionNotice(string? state)
        => Get(state switch
        {
            "partial" or "Partial" => ChatBotUiTextKey.AiSummaryPartialNotCommittedNotice,
            "stale" or "Stale" => ChatBotUiTextKey.AiSummaryStaleNotice,
            "superseded" or "Superseded" => ChatBotUiTextKey.AiSummarySupersededNotice,
            "failed" or "Failed" => ChatBotUiTextKey.AiSummaryFailedNotice,
            "redacted" or "Redacted" => ChatBotUiTextKey.AiSummaryRedactedWithheldNotice,
            "missing-source" or "MissingSource" => ChatBotUiTextKey.AiSummaryMissingSourceNotice,
            _ => ChatBotUiTextKey.AiSummaryUnavailableNotice,
        });

    /// <summary>Resolves the localized invocation-origin disclosure label (live production, A5-blocked, or conformance fixture).</summary>
    public string AiInvocationOriginLabel(string? origin)
        => Get(origin switch
        {
            "live-production" or "LiveProduction" => ChatBotUiTextKey.AiInvocationOriginLiveProduction,
            "conformance-fixture" or "ConformanceFixture" => ChatBotUiTextKey.AiInvocationOriginConformanceFixture,
            _ => ChatBotUiTextKey.AiInvocationOriginA5Blocked,
        });

    /// <summary>Resolves the localized immutable fragment origin label across all eight untrusted origins.</summary>
    public string AiFragmentOriginLabel(string? origin)
        => Get(origin switch
        {
            "email-body" or "EmailBody" => ChatBotUiTextKey.AiFragmentOriginEmailBody,
            "quoted-thread" or "QuotedThread" => ChatBotUiTextKey.AiFragmentOriginQuotedThread,
            "attachment" or "Attachment" => ChatBotUiTextKey.AiFragmentOriginAttachment,
            "filename" or "Filename" => ChatBotUiTextKey.AiFragmentOriginFilename,
            "extracted-text" or "ExtractedText" => ChatBotUiTextKey.AiFragmentOriginExtractedText,
            "model-output" or "ModelOutput" => ChatBotUiTextKey.AiFragmentOriginModelOutput,
            "tool-result" or "ToolResult" => ChatBotUiTextKey.AiFragmentOriginToolResult,
            _ => ChatBotUiTextKey.AiFragmentOriginRetrievedProjectContext,
        });
}
