using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;

using static Hexalith.ChatBot.Server.Projections.ProjectConversationItemView;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Assembles subject histories from authorized immutable rows before cursor slicing.</summary>
internal static class ConversationWorkflowHistory
{
    /// <summary>Restricts displayed references to bounded metadata identifiers.</summary>
    internal static string? SafeToken(string? value)
        => value is not null && !value.Contains('@') && AuditMetadata.IsSafeStableIdentifier(value) ? value : null;

    /// <summary>Only project-visible metadata may contribute a workflow transition.</summary>
    internal static bool Visible(ProjectConversationItemView row)
        => row.RedactionState == "metadata_only" && row.Kind switch
        {
            ProjectConversationItemKind.Attachment => row.AttachmentRedactionState is null or "metadata_only",
            ProjectConversationItemKind.Participant => row.ParticipantRedactionState is null or "metadata_only",
            ProjectConversationItemKind.FailureState => row.MessageCatalogCode != ChatBotMessageCodes.GenericDenial &&
                ChatBotMessageCatalog.IsKnown(row.MessageCatalogCode),
            _ => true,
        };

    /// <summary>Strip protected references before computing derived facets, classification and history.</summary>
    internal static ProjectConversationItemView ForRead(ProjectConversationItemView row, bool auditDetail)
    {
        bool restrictedEvidence = row.ApprovalEvidenceReferences?.Any(reference => SafeToken(reference) is null) == true;
        bool executed = row.ApprovalStatus is ApprovalStatus.Executed or ApprovalStatus.Failed;
        bool linked = executed || row.ApprovalStatus == ApprovalStatus.Approved &&
            (IsAcceptance(row.ApprovalCommandOutcomeStatus) ||
             row.ApprovalCommandOutcomeStatus == WireToken(RecoveryFailureClassificationState.Pending) ||
             row.ApprovalCommandOutcomeStatus is "waiting" or "partial" or "stale" or "blocked");
        // Legacy reconciling outcomes use one public tracking ID for the accepted
        // command and its audit. Do not copy ordinary audit IDs into command status.
        bool tracksAcceptedCommand = row.Kind == ProjectConversationItemKind.ApprovalEvent &&
            row.ApprovalEventKind == ApprovalEventKind.Outcome && row.ApprovalStatus == ApprovalStatus.Approved &&
            row.ApprovalAuditStatus == "reconciling" && IsAcceptance(row.ApprovalCommandOutcomeStatus);
        var safe = row with
        {
            DecisionActorId = SafeToken(row.DecisionActorId),
            CorrectionActorId = SafeToken(row.CorrectionActorId),
            ApprovalRequesterId = SafeToken(row.ApprovalRequesterId),
            ApprovalDecisionActorId = SafeToken(row.ApprovalDecisionActorId),
            // The live approval requires positional evidence/freshness pairs, including duplicates.
            ApprovalEvidenceReferences = restrictedEvidence ? null : row.ApprovalEvidenceReferences,
            ApprovalEvidenceFreshnessStates = restrictedEvidence ? null : row.ApprovalEvidenceFreshnessStates,
            ApprovalDisabledReason = restrictedEvidence ? "evidence-unavailable" : row.ApprovalDisabledReason,
            CapturedTaskIntent = row.CapturedTaskIntent is { RedactionState: "metadata_only" } task
                ? auditDetail ? task : task with { AuditOperationId = null } : null,
            IntentMarker = row.IntentMarker is { } marker
                ? SanitizeIntentMarkerForRead(row.RedactionState, marker)
                : null,
            PreviousReviews = row.CapturedTaskIntent is { RedactionState: not "metadata_only" }
                ? null : row.PreviousReviews,
            ApprovalCommandOutcomeStatus = linked ? SafeToken(row.ApprovalCommandOutcomeStatus) : null,
            ApprovalProjectedOutcomeItemId = executed ? SafeToken(row.ApprovalProjectedOutcomeItemId) : null,
            OperationId = SafeToken(row.OperationId ?? (tracksAcceptedCommand ? row.ApprovalAuditOperationId : null)),
            ApprovalAuditOperationId = auditDetail ? SafeToken(row.ApprovalAuditOperationId) : null,
            AiAuditOperationId = auditDetail ? SafeToken(row.AiAuditOperationId) : null,
            AuditOperationId = auditDetail ? SafeToken(row.AuditOperationId) : null,
            ApprovalFailureCode = SafeToken(row.ApprovalFailureCode),
            AiFailureCode = SafeToken(row.AiFailureCode),
            PriorProjectId = row.PriorProjectId == row.ProjectId ? row.PriorProjectId : null,
            CorrectedProjectId = row.CorrectedProjectId == row.ProjectId ? row.CorrectedProjectId : null,
            AiProviderIdentifier = SafeToken(row.AiProviderIdentifier),
            AiModelIdentifier = SafeToken(row.AiModelIdentifier),
            AiModelVersion = SafeToken(row.AiModelVersion),
            AiPolicyVersion = SafeToken(row.AiPolicyVersion),
            AiRedactionVersion = SafeToken(row.AiRedactionVersion),
            AiRetentionVersion = SafeToken(row.AiRetentionVersion),
            AiAuthorityStatus = SafeToken(row.AiAuthorityStatus),
            AiRemediationAction = SafeToken(row.AiRemediationAction),
            AiSourceFragments = row.AiSourceFragments is { Count: > 0 } fragments
                ? Governance.AiMediation.UntrustedInstructionGuard.Instance.EnforceImmutableFragmentBoundaries(fragments)
                : null,
        };
        if (row.Kind != ProjectConversationItemKind.FailureState)
        {
            return safe;
        }

        var catalog = ChatBotMessageCatalog.Resolve(row.MessageCatalogCode);
        bool exhausted = row.MaxRetryCount is { } limit && row.RetryCount >= limit;
        bool terminal = row.FailureStatus == FailureStatus.Terminal ||
            row.FailureStateKind is FailureStateKind.RetryExhausted or FailureStateKind.TerminalFailure ||
            catalog.State == "failed" && catalog.IsTerminal || catalog.Code == ChatBotMessageCodes.RetryExhausted;
        bool eligible = !terminal && !exhausted && row.Retryable == true && row.FailureStatus == FailureStatus.Retryable;
        string next = catalog.NextAction == ChatBotMessageNextActions.RetryLater && !eligible
            ? ChatBotMessageNextActions.None : catalog.NextAction;
        return safe with
        {
            MessageCatalogCode = catalog.Code,
            FailureReasonCode = catalog.Code,
            FailureStatus = terminal ? FailureStatus.Terminal : row.FailureStatus,
            BlockedReason = catalog.DisabledActionReason,
            FailureScope = null,
            FailureCategory = null,
            DependencyName = null,
            Retryable = eligible,
            NextRetryAtUtc = eligible ? row.NextRetryAtUtc : null,
            ResponsibleOwnerRole = catalog.Code == ChatBotMessageCodes.GenericDenial
                ? null : SafeToken(row.ResponsibleOwnerRole ?? row.EscalationTargetRole) ?? "operations",
            EscalationTargetRole = SafeToken(row.EscalationTargetRole),
            SafeNextAction = next,
            ClientAction = next,
        };
    }

    /// <summary>Admission alone never proves that the projection has caught up.</summary>
    internal static bool IsAcceptance(string? status)
        => string.Equals(status, nameof(Gateway.ChatBotCommandAdmissionDecisionKind.Accepted), StringComparison.OrdinalIgnoreCase) ||
            status == WireToken(OperationCompletionStatus.AcceptedProjectionPending);

    /// <summary>Builds a stable family-specific key. An approval's proposal is not an association.</summary>
    internal static (string Family, string Id) Subject(ProjectConversationItemView row)
        => row.Kind switch
        {
            ProjectConversationItemKind.ApprovalEvent => ("approval", row.ApprovalId ?? row.ItemId),
            ProjectConversationItemKind.FailureState => ("command", row.OperationId ?? row.ItemId),
            ProjectConversationItemKind.AiOutcome => ("ai", row.AiProposalId ?? row.AiOperationId ?? row.AiRequestId ?? row.ItemId),
            ProjectConversationItemKind.SystemDecision when row.SourceProvenance == "ui-composer" => ("command", row.OperationId ?? row.ItemId),
            ProjectConversationItemKind.SystemDecision or ProjectConversationItemKind.EmailDerived => ("association", row.AssociationId),
            _ => (WireToken(row.Kind), row.ItemId),
        };

    /// <summary>Returns all permitted versions in server time order, independent of the current page.</summary>
    internal static IReadOnlyList<ProjectConversationReviewHistoryEntry> ForSubject(
        IEnumerable<ProjectConversationItemView> rows, IReadOnlyList<ProjectConversationReviewHistoryEntry>? notes)
    {
        List<ProjectConversationReviewHistoryEntry> entries = [];
        HashSet<string> decisions = new(StringComparer.Ordinal);
        HashSet<string> legacyCorrections = new(StringComparer.Ordinal);
        // The same task is materialized on the email and its decision. Ignore list
        // reference equality after persistence, while retaining distinct transitions.
        HashSet<ProjectConversationReviewHistoryEntry> tasks = [];
        void Append(IEnumerable<ProjectConversationReviewHistoryEntry> history)
        {
            foreach (var entry in history)
            {
                if (entry.ReviewedResourceKind != "task-intent" || tasks.Add(entry with { EvidenceReferences = null }))
                {
                    entries.Add(entry);
                }
            }
        }

        foreach (var row in rows.OrderBy(x => x.SourceVersion).ThenBy(x => x.ItemId, StringComparer.Ordinal))
        {
            if (row.PreviousReviews is { } previous)
            {
                Append(previous);
            }

            // Propagation progress repeats the original decision envelope.
            if (row.DecisionEnvelopeId is { } envelope ? decisions.Add(envelope) :
                row.CorrectionKind is null || row.CorrectionId is null || legacyCorrections.Add(row.CorrectionId))
            {
                entries.AddRange(row.BuildReviewHistory());
            }

            if (row.CapturedTaskIntent is { } task)
            {
                Append(TaskEntry(task));
            }
        }

        if (notes is not null)
        {
            entries.AddRange(notes.Where(note => note.PredecessorId is { } target && decisions.Contains(target)));
        }

        return entries.OrderBy(entry => entry.ReviewedAtUtc).ToArray();
    }

    /// <summary>Projects a task transition without carrying intent text into history.</summary>
    internal static IEnumerable<ProjectConversationReviewHistoryEntry> TaskEntry(TaskIntentRecord task)
    {
        if (task.RedactionState != "metadata_only")
        {
            yield break;
        }

        yield return new("task-intent", task.TaskIntentId, "task-transition", WireToken(task.State),
            task.ReviewerActorId is null ? "requester" : "human", SafeToken(task.ReviewerActorId ?? task.RequesterPartyId),
            (task.DecidedAtUtc ?? task.DetectedAt).ToUniversalTime(), SafeToken(task.SourceProvenance), task.CorrelationId,
            SafeToken(task.TransitionId), task.RedactionState, SafeToken(task.ReasonCode) ?? "task_transition")
        {
            State = WireToken(task.State),
            IsTerminal = task.State is not (TaskIntentState.Captured or TaskIntentState.Blocked),
            SafeNextAction = SafeToken(task.SafeNextAction) ?? "review-task-intent",
            PredecessorId = SafeToken(task.SupersedesTaskIntentId ?? task.DuplicatePredecessorTaskIntentId),
            SuccessorId = SafeToken(task.SupersededByTaskIntentId ?? task.ConvertedProposalId),
            PolicyReference = SafeToken(task.PolicySnapshotId),
            EvidenceReferences = References(task.SourceEvidenceOffsets.Select(x => x.EvidenceReference)),
        };
    }

    /// <summary>Adds the state, lineage and safe next step of this immutable transition.</summary>
    internal static ProjectConversationReviewHistoryEntry Describe(ProjectConversationItemView row, ProjectConversationReviewHistoryEntry entry)
    {
        bool command = row.SourceProvenance == "ui-composer";
        string state = row.Kind switch
        {
            ProjectConversationItemKind.ApprovalEvent when row.ApprovalStatus is { } approval => WireToken(approval),
            ProjectConversationItemKind.FailureState when row.FailureStatus is { } failure => WireToken(failure),
            ProjectConversationItemKind.AiOutcome or ProjectConversationItemKind.Attachment or ProjectConversationItemKind.Participant
                => entry.DecisionCode ?? "unknown",
            _ when command => "accepted-projection-pending",
            _ when row.IsCorrectedContextStale == true => "stale",
            _ => WireToken(row.LifecycleState),
        };
        bool terminal = row.Kind switch
        {
            ProjectConversationItemKind.ApprovalEvent => row.ApprovalStatus is ApprovalStatus.Executed or ApprovalStatus.Failed
                or ApprovalStatus.Rejected or ApprovalStatus.Expired or ApprovalStatus.Invalidated or ApprovalStatus.Cancelled,
            ProjectConversationItemKind.FailureState => row.FailureStatus is FailureStatus.Terminal or FailureStatus.Resolved,
            ProjectConversationItemKind.AiOutcome => row.AiOutcomeStatus is AiOutcomeStatus.Succeeded or AiOutcomeStatus.Denied
                or AiOutcomeStatus.Failed or AiOutcomeStatus.Invalidated,
            ProjectConversationItemKind.Attachment => state is "failed" or "unsafe" or "rejected" or "captured",
            _ => !command && row.IsCorrectedContextStale != true && row.LifecycleState is LifecycleState.Associated
                or LifecycleState.Corrected or LifecycleState.Skipped or LifecycleState.Rejected or LifecycleState.Failed,
        };
        return entry with
        {
            ReviewedResourceKind = command ? "command" : entry.ReviewedResourceKind,
            ActionCode = command ? "command-accepted" : entry.ActionCode,
            DecisionCode = command ? null : entry.DecisionCode,
            ReasonCode = command ? ChatBotMessageCodes.CommandAccepted : SafeToken(entry.ReasonCode) ?? "unavailable",
            ReviewedAtUtc = entry.ReviewedAtUtc.ToUniversalTime(),
            ActorLabel = SafeToken(entry.ActorLabel),
            ActorKind = SafeToken(entry.ActorKind) ?? WireToken(row.ActorKind),
            SurfaceOrigin = SafeToken(entry.SurfaceOrigin) ?? WireToken(row.ActorKind),
            OperationId = SafeToken(entry.OperationId ?? row.OperationId ?? row.WorkflowInstanceId),
            State = state,
            IsTerminal = terminal,
            SafeNextAction = command ? "wait-for-projection" : SafeToken(row.AiSafeNextAction ?? row.SafeNextAction ?? row.ClientAction) ?? "none",
            DecisionSlotId = SafeToken(row.DecisionSlotId),
            PredecessorId = SafeToken(row.PredecessorAssociationId ?? row.SupersedesAssociationId ?? row.SupersedesApprovalId ??
                row.SupersedesAiOutcomeId ?? row.SupersedesWorkflowInstanceId),
            SuccessorId = SafeToken(row.SupersededByAssociationId ?? row.SupersededByApprovalId ?? row.SupersededByAiOutcomeId ??
                row.SupersededByWorkflowInstanceId ?? row.RetryOperationId ?? row.ReprocessCreatedWorkflowInstanceId ?? row.ApprovalProjectedOutcomeItemId),
            PolicyReference = SafeToken(row.PolicySnapshotVersion ?? row.ApprovalPolicySnapshotId ?? row.AiPolicySnapshotId),
            EvidenceReferences = References(row.EvidenceReferenceSummary ?? row.ApprovalEvidenceReferences ?? row.AiAuthorizedContextReferences),
        };
    }

    private static TaskIntentMarkerView SanitizeIntentMarkerForRead(string rowRedactionState, TaskIntentMarkerView marker)
    {
        if (IsRestrictedIntentRedaction(rowRedactionState) ||
            IsRestrictedIntentRedaction(marker.RedactionState) ||
            marker.EvaluationState == TaskIntentEvaluationState.Redacted)
        {
            return marker with
            {
                Category = null,
                EvaluationState = TaskIntentEvaluationState.Redacted,
                ConfidenceScore = 0.0,
                EvidenceOffsets = [],
                RedactionState = "redacted",
                ReasonCode = Governance.IntentDetection.TaskIntentDetectorReasonCodes.RedactedSource,
                SafeGuidanceCode = Governance.IntentDetection.TaskIntentSafeGuidanceCodes.RedactedSourceRestricted,
            };
        }

        if (!string.Equals(rowRedactionState, "metadata_only", StringComparison.Ordinal) ||
            !string.Equals(marker.RedactionState, "metadata_only", StringComparison.Ordinal))
        {
            bool wasClassified = marker.EvaluationState == TaskIntentEvaluationState.Classified;
            return marker with
            {
                Category = null,
                EvaluationState = wasClassified ? TaskIntentEvaluationState.DetectorUnavailable : marker.EvaluationState,
                ConfidenceScore = 0.0,
                EvidenceOffsets = [],
                RedactionState = "unavailable",
                ReasonCode = wasClassified
                    ? Governance.IntentDetection.TaskIntentDetectorReasonCodes.DetectorUnavailable
                    : marker.ReasonCode,
                SafeGuidanceCode = wasClassified
                    ? Governance.IntentDetection.TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable
                    : marker.SafeGuidanceCode,
            };
        }

        return marker.StripExcerptTokens();
    }

    private static bool IsRestrictedIntentRedaction(string? state)
        => string.Equals(state, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit-only", StringComparison.OrdinalIgnoreCase);

    private static string[]? References(IEnumerable<string>? values)
        => values?.Select(SafeToken).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
}
