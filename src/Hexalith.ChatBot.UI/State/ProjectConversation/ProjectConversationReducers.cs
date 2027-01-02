using Fluxor;

using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.UI.State.ProjectConversation;

public static class ProjectConversationReducers
{
    // A re-query is NOT a cold load. Nudge, reconnect, post-submit and post-cancel reloads all dispatch
    // LoadProjectConversationAction for the conversation already on screen; blanking Conversation there would unmount
    // the stream, the composer and the Stop control mid-generation, destroying focus and any typed draft (AC3's
    // "stable control remains keyboard reachable" and AC4's "focus returns to composer"). So the prior conversation --
    // and the reviewer's open Why panel -- survive a same-project reload and are replaced only when Loaded/Failed
    // resolves. A genuine project switch still clears everything, including the nudge watermark and any cancellation
    // tracked against the project being left.
    [ReducerMethod]
    public static ProjectConversationState ReduceLoad(ProjectConversationState state, LoadProjectConversationAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        string? scopedProjectId = state.RequestedProjectId ?? state.Conversation?.ProjectId;
        bool switchingProject = !string.IsNullOrWhiteSpace(scopedProjectId) &&
            !string.Equals(scopedProjectId, action.ProjectId, StringComparison.Ordinal);
        if (action.IsHistory && (state.Conversation is null || switchingProject))
        {
            return state with { ErrorCode = "project-conversation-history-without-current" };
        }

        bool preserveReadingPosition = action.PreserveReadingPosition && !action.IsHistory && !switchingProject && state.Conversation is not null;
        return state with
        {
            IsLoading = action.IsHistory || preserveReadingPosition ? state.IsLoading : true,
            IsHistoryLoading = action.IsHistory,
            Conversation = switchingProject ? null : state.Conversation,
            ErrorCode = null,
            RequestedProjectId = action.ProjectId,
            ProjectScopeVersion = switchingProject ? checked(state.ProjectScopeVersion + 1) : state.ProjectScopeVersion,
            CurrentLoadRequestId = action.IsHistory ? state.CurrentLoadRequestId : action.RequestId,
            // A fresh current-page request invalidates every older-page request already in flight. Otherwise a late
            // history response can resurrect an item the newer authoritative page intentionally omitted/redacted.
            HistoryLoadRequestId = action.IsHistory ? action.RequestId : null,
            HistoricalItems = switchingProject ? [] : state.HistoricalItems,
            CurrentPageItemIds = switchingProject ? null : state.CurrentPageItemIds,
            PendingUpdatesConversation = switchingProject ? null : state.PendingUpdatesConversation,
            PendingNewItemCount = switchingProject ? 0 : state.PendingNewItemCount,
            ComposerValidationErrorCode = null,
            SubmissionErrorCode = null,
            IsSubmitting = switchingProject ? false : state.IsSubmitting,
            PendingSubmission = switchingProject ? null : state.PendingSubmission,
            SubmissionRequestId = switchingProject ? null : state.SubmissionRequestId,
            IsWhyPanelLoading = switchingProject ? false : state.IsWhyPanelLoading,
            WhyPanel = switchingProject ? null : state.WhyPanel,
            WhyPanelProjectId = switchingProject ? null : state.WhyPanelProjectId,
            WhyPanelAssociationId = switchingProject ? null : state.WhyPanelAssociationId,
            WhyPanelErrorCode = switchingProject ? null : state.WhyPanelErrorCode,
            StreamingErrorCode = null,
            LastAcceptedAiResponseNudge = switchingProject ? null : state.LastAcceptedAiResponseNudge,
            IsCancellingAiResponse = switchingProject ? false : state.IsCancellingAiResponse,
            CancellingResponseId = switchingProject ? null : state.CancellingResponseId,
            CancellingGenerationId = switchingProject ? null : state.CancellingGenerationId,
            CancellationRequestId = switchingProject ? null : state.CancellationRequestId,
            VerifiedStopAnnouncementGenerationId = switchingProject ? null : state.VerifiedStopAnnouncementGenerationId,
            StreamingNotice = switchingProject ? null : state.StreamingNotice,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceLoaded(ProjectConversationState state, ProjectConversationLoadedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        bool isHistory = !string.IsNullOrWhiteSpace(action.Cursor);
        string requestedProjectId = action.RequestedProjectId ?? action.Conversation.ProjectId;
        bool correlated = string.IsNullOrWhiteSpace(action.RequestId) ||
            string.Equals(
                action.RequestId,
                isHistory ? state.HistoryLoadRequestId : state.CurrentLoadRequestId,
                StringComparison.Ordinal);
        if (!correlated)
        {
            return state;
        }

        if (!string.Equals(action.Conversation.ProjectId, requestedProjectId, StringComparison.Ordinal) ||
            !string.Equals(state.RequestedProjectId ?? requestedProjectId, requestedProjectId, StringComparison.Ordinal))
        {
            return state with
            {
                IsLoading = isHistory ? state.IsLoading : false,
                IsHistoryLoading = false,
                ErrorCode = "project-conversation-load-identity-mismatch",
            };
        }

        // A refresh can revoke detail without changing the enclosing item's version.
        // Never stage a withdrawal or retain a copy from another page.
        var refreshed = action.Conversation.Items.ToLookup(item => item.ItemId, StringComparer.Ordinal);
        bool lostReviewDetail = state.Conversation?.Items.Any(prior =>
            prior.ReviewHistory is { Count: > 0 } history &&
            (refreshed[prior.ItemId].Any(incoming => !SameHistory(history, incoming.ReviewHistory)) ||
             !isHistory && !refreshed.Contains(prior.ItemId) && history.Any(entry => entry.Rationale is not null))) == true;
        if (!isHistory &&
            action.PreserveReadingPosition &&
            state.Conversation is { } existingConversation &&
            string.Equals(existingConversation.ProjectId, requestedProjectId, StringComparison.Ordinal))
        {
            Dictionary<string, ProjectConversationItemModel> existingById = existingConversation.Items
                .GroupBy(static item => item.ItemId, StringComparer.Ordinal)
                .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
            HashSet<string> incomingIds = action.Conversation.Items
                .Select(static item => item.ItemId)
                .ToHashSet(StringComparer.Ordinal);
            IReadOnlySet<string> previousCurrentIds = state.CurrentPageItemIds ?? existingById.Keys.ToHashSet(StringComparer.Ordinal);
            ProjectConversationItemModel? incomingTail = action.Conversation.HasMore && action.Conversation.Items.Count > 0
                ? action.Conversation.Items[^1]
                : null;
            bool hasRedactedOrRemovedItems = false;
            foreach (string prevId in previousCurrentIds)
            {
                if (incomingIds.Contains(prevId))
                {
                    continue;
                }

                // When page 1 is full (HasMore == true), items strictly older than the incoming page tail merely
                // rolled over onto page 2; items inside the incoming window or covered by an authoritative stream
                // were genuinely redacted or removed and must disappear immediately.
                if (!action.Conversation.HasMore ||
                    incomingTail is null ||
                    !existingById.TryGetValue(prevId, out ProjectConversationItemModel? prevItem) ||
                    CompareDescendingOrder(prevItem, incomingTail) <= 0 ||
                    IsCoveredByAuthoritativeStream(prevItem, action.Conversation.AuthoritativeCoverage))
                {
                    hasRedactedOrRemovedItems = true;
                    break;
                }
            }

            bool hasInPlaceSafetyChange = action.Conversation.Items.Any(incoming =>
                existingById.TryGetValue(incoming.ItemId, out ProjectConversationItemModel? prior) &&
                (!string.Equals(incoming.RedactionState, prior.RedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.LifecycleState, prior.LifecycleState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.SourceContentState, prior.SourceContentState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.SourceEvidenceFreshness, prior.SourceEvidenceFreshness, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantDisplayState, prior.ParticipantDisplayState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantDisplayFreshness, prior.ParticipantDisplayFreshness, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantRedactionState, prior.ParticipantRedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantDisplayKind, prior.ParticipantDisplayKind, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantStatus, prior.ParticipantStatus, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantAuthorityPosture, prior.ParticipantAuthorityPosture, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantBlockedReason, prior.ParticipantBlockedReason, StringComparison.Ordinal) ||
                 !string.Equals(incoming.ParticipantAuthorityUnavailableReason, prior.ParticipantAuthorityUnavailableReason, StringComparison.Ordinal) ||
                 !incoming.ParticipantFieldRedactions.SequenceEqual(prior.ParticipantFieldRedactions, StringComparer.Ordinal) ||
                 !string.Equals(incoming.Classification?.RedactionState, prior.Classification?.RedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.Classification?.EvaluationState, prior.Classification?.EvaluationState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiOutcomeStatus, prior.AiOutcomeStatus, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiGeneratedSummaryRedactionState, prior.AiGeneratedSummaryRedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiGeneratedContentVisibility, prior.AiGeneratedContentVisibility, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSourceConversationItemId, prior.AiSourceConversationItemId, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSourceMessageId, prior.AiSourceMessageId, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiContextPackageId, prior.AiContextPackageId, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiContextPackageVersion, prior.AiContextPackageVersion, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiContextRedactionState, prior.AiContextRedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiFailureCode, prior.AiFailureCode, StringComparison.Ordinal) ||
                 !string.Equals(incoming.SupersededByAiOutcomeId, prior.SupersededByAiOutcomeId, StringComparison.Ordinal) ||
                 !SameStringSequence(incoming.AiAuthorizedContextReferences, prior.AiAuthorizedContextReferences) ||
                 !string.Equals(incoming.AiSummaryProvenance?.RedactionState, prior.AiSummaryProvenance?.RedactionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.CompletionState, prior.AiSummaryProvenance?.CompletionState, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.InvocationOrigin, prior.AiSummaryProvenance?.InvocationOrigin, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.GeneratedBy, prior.AiSummaryProvenance?.GeneratedBy, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.SummaryText, prior.AiSummaryProvenance?.SummaryText, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.SafeReasonCode, prior.AiSummaryProvenance?.SafeReasonCode, StringComparison.Ordinal) ||
                 !string.Equals(incoming.AiSummaryProvenance?.RemediationAction, prior.AiSummaryProvenance?.RemediationAction, StringComparison.Ordinal) ||
                 !SameStringSequence(incoming.AiSummaryProvenance?.SourceEvidenceIds, prior.AiSummaryProvenance?.SourceEvidenceIds) ||
                 !SameAiSourceFragments(incoming.AiSummaryProvenance?.SourceFragments, prior.AiSummaryProvenance?.SourceFragments) ||
                 incoming.IsCorrectedContextStale != prior.IsCorrectedContextStale));

            bool requiresImmediateSafetyUpdate = action.Conversation.IsBlockedOrStale
                || action.Conversation.IsAllCoveringEmpty
                || hasRedactedOrRemovedItems
                || lostReviewDetail
                || hasInPlaceSafetyChange;
            if (!requiresImmediateSafetyUpdate)
            {
                int newItemCount = action.Conversation.Items.Count(item => !existingById.ContainsKey(item.ItemId));
                if (newItemCount > 0)
                {
                    return state with
                    {
                        IsLoading = false,
                        IsHistoryLoading = false,
                        ErrorCode = null,
                        PendingUpdatesConversation = action.Conversation,
                        PendingNewItemCount = newItemCount,
                    };
                }

                bool hasInPlaceUpdate = !string.Equals(action.Conversation.Status, existingConversation.Status, StringComparison.Ordinal)
                    || action.Conversation.Items.Any(incoming =>
                        existingById.TryGetValue(incoming.ItemId, out ProjectConversationItemModel? prior) &&
                        (incoming.SourceVersion != prior.SourceVersion || !Equals(incoming, prior)));
                if (!hasInPlaceUpdate)
                {
                    // No new items and no in-place changes: clear any previously staged pending updates so a staged
                    // item later redacted/reassigned can never be revealed on click.
                    return state with
                    {
                        IsLoading = false,
                        IsHistoryLoading = false,
                        ErrorCode = null,
                        PendingUpdatesConversation = null,
                        PendingNewItemCount = 0,
                    };
                }
            }
        }

        ProjectConversationModel mergedConversation;
        IReadOnlyList<ProjectConversationItemModel> historicalItems;
        IReadOnlySet<string> currentPageItemIds;
        if (isHistory)
        {
            if (state.Conversation is not { } current ||
                !string.Equals(current.ProjectId, requestedProjectId, StringComparison.Ordinal))
            {
                return state with { IsHistoryLoading = false, ErrorCode = "project-conversation-load-identity-mismatch" };
            }

            if (string.Equals(action.Conversation.Status, "Degraded", StringComparison.Ordinal))
            {
                // Preserve loaded conversation items and pagination cursor so the contributor can retry loading older
                // history instead of silently truncating NextCursor/HasMore on a transient backing-store outage.
                return state with
                {
                    IsHistoryLoading = false,
                    ErrorCode = ChatBotMessageCodes.DependencyDegraded,
                };
            }

            currentPageItemIds = state.CurrentPageItemIds ?? current.Items.Select(static item => item.ItemId).ToHashSet(StringComparer.Ordinal);
            historicalItems = MergeHistoryItems(
                state.HistoricalItems ?? [],
                action.Conversation.Items.Where(item => !currentPageItemIds.Contains(item.ItemId)));
            mergedConversation = current with
            {
                Items = MergeItems(current.Items, historicalItems),
                NextCursor = action.Conversation.NextCursor,
                HasMore = action.Conversation.HasMore,
            };
        }
        else
        {
            bool isDegradedEmpty = string.Equals(action.Conversation.Status, "Degraded", StringComparison.Ordinal) &&
                action.Conversation.Items.Count == 0;
            IReadOnlySet<string> previousCurrentIds = state.CurrentPageItemIds ?? new HashSet<string>(StringComparer.Ordinal);
            // A current-page refresh is authoritative. Anything formerly on that page but now omitted (including a
            // newly redacted item) is purged from accumulated history instead of being resurrected by an older page.
            // A degraded empty response also clears dangling history so Page 2 never renders without Page 1.
            historicalItems = action.Conversation.IsAllCoveringEmpty || isDegradedEmpty
                ? []
                : (state.HistoricalItems ?? [])
                    .Where(item => !lostReviewDetail || item.ReviewHistory is not { Count: > 0 })
                    .Where(item => !previousCurrentIds.Contains(item.ItemId))
                    .Where(item => !IsCoveredByAuthoritativeStream(item, action.Conversation.AuthoritativeCoverage))
                    .ToArray();
            currentPageItemIds = action.Conversation.Items
                .Select(static item => item.ItemId)
                .ToHashSet(StringComparer.Ordinal);
            historicalItems = historicalItems.Where(item => !currentPageItemIds.Contains(item.ItemId)).ToArray();
            mergedConversation = action.Conversation with
            {
                Items = MergeItems(action.Conversation.Items, historicalItems),
            };
        }

        // The tracked generation reached SOME terminal state (stopped/cancelled, but also completed/failed/unavailable
        // when the stop raced natural completion). Tracking must clear on any of them: gating only on a verified stop
        // left IsCancellingAiResponse true forever after a race, and because the Stop control's Disabled binding reads
        // that flag, every LATER generation rendered a permanently disabled Stop for the life of the circuit. [AC4]
        ProjectConversationAiResponseProgressModel? trackedTerminal = state.CancellingResponseId is null
            ? null
            : mergedConversation.Items
                .Select(static item => item.AiResponseProgress)
                .OfType<ProjectConversationAiResponseProgressModel>()
                .FirstOrDefault(progress =>
                    string.Equals(progress.ResponseId, state.CancellingResponseId, StringComparison.Ordinal) &&
                    string.Equals(progress.GenerationId, state.CancellingGenerationId, StringComparison.Ordinal) &&
                    progress.IsTerminal);

        // ...but "Response stopped" is announced only for a server-verified stop. A generation that completed or failed
        // on its own is terminal without being a stop, so it clears the tracking silently.
        bool verifiedCancel = trackedTerminal is not null &&
            ProjectConversationAiResponseProgressStates.IsVerifiedStop(trackedTerminal.State);
        bool trackingResolved = trackedTerminal is not null;
        return state with
        {
            IsLoading = false,
            IsHistoryLoading = false,
            Conversation = mergedConversation,
            HistoricalItems = historicalItems,
            CurrentPageItemIds = currentPageItemIds,
            PendingUpdatesConversation = null,
            PendingNewItemCount = 0,
            ErrorCode = null,
            IsCancellingAiResponse = trackingResolved ? false : state.IsCancellingAiResponse,
            CancellingResponseId = trackingResolved ? null : state.CancellingResponseId,
            CancellingGenerationId = trackingResolved ? null : state.CancellingGenerationId,

            // A fresh authoritative read supersedes a transient "reconnected" notice; leaving it set made a genuine
            // terminal stopped/completed row keep rendering as "Reconnected" (StreamingStatusText takes precedence).
            StreamingNotice = null,

            // Hand the Stop control a durable, store-owned announcement token for THIS session's verified stop.
            VerifiedStopAnnouncementGenerationId = verifiedCancel
                ? state.CancellingGenerationId
                : state.VerifiedStopAnnouncementGenerationId,
        };
    }

    private static bool SameHistory(
        IReadOnlyList<ProjectConversationReviewHistoryEntryModel> previous,
        IReadOnlyList<ProjectConversationReviewHistoryEntryModel>? incoming)
        => incoming is not null && previous.Count == incoming.Count &&
            previous.Zip(incoming).All(pair =>
                pair.First == pair.Second with { EvidenceReferences = pair.First.EvidenceReferences } &&
                (pair.First.EvidenceReferences ?? []).SequenceEqual(pair.Second.EvidenceReferences ?? [], StringComparer.Ordinal));

    private static int CompareDescendingOrder(ProjectConversationItemModel left, ProjectConversationItemModel right)
    {
        int timeCompare = right.OccurredAt.CompareTo(left.OccurredAt);
        return timeCompare != 0 ? timeCompare : string.CompareOrdinal(right.ItemId, left.ItemId);
    }

    private static bool IsCoveredByAuthoritativeStream(
        ProjectConversationItemModel item,
        IReadOnlyList<ProjectConversationStreamCoverageModel> coverage)
    {
        string? owner = item.AiResponseProgress?.StateOwnerAggregateId;
        if (string.IsNullOrWhiteSpace(owner))
        {
            owner = item.SourceConversationId;
        }

        if (string.IsNullOrWhiteSpace(owner))
        {
            return false;
        }

        return coverage.Any(interval =>
            interval.IsContiguous &&
            interval.CoversAllKnownItems &&
            string.Equals(interval.StateOwnerAggregateId, owner, StringComparison.Ordinal) &&
            item.SourceVersion >= interval.FromSourceVersion &&
            item.SourceVersion <= interval.ThroughSourceVersion);
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceFailed(ProjectConversationState state, ProjectConversationFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        bool isHistory = !string.IsNullOrWhiteSpace(action.Cursor);
        bool correlated = string.IsNullOrWhiteSpace(action.RequestId) ||
            string.Equals(
                action.RequestId,
                isHistory ? state.HistoryLoadRequestId : state.CurrentLoadRequestId,
                StringComparison.Ordinal);
        if (!correlated)
        {
            return state;
        }

        if (ProjectConversationAuthorizationErrors.IsAuthorizationDenial(action.ErrorCode))
        {
            // Story 3.1 AC3 / REVIEW.md §5: clear all private conversation evidence, history, pending updates,
            // Why panel, and submission/cancellation metadata immediately on 401/403 revocation or denial.
            return state with
            {
                IsLoading = false,
                IsHistoryLoading = false,
                Conversation = null,
                HistoricalItems = [],
                CurrentPageItemIds = null,
                PendingUpdatesConversation = null,
                PendingNewItemCount = 0,
                ErrorCode = action.ErrorCode,
                CurrentLoadRequestId = null,
                HistoryLoadRequestId = null,
                ProjectScopeVersion = checked(state.ProjectScopeVersion + 1),
                IsSubmitting = false,
                ComposerValidationErrorCode = null,
                SubmissionErrorCode = null,
                PendingSubmission = null,
                SubmissionRequestId = null,
                IsWhyPanelLoading = false,
                WhyPanel = null,
                WhyPanelProjectId = null,
                WhyPanelAssociationId = null,
                WhyPanelErrorCode = null,
                LastAcceptedAiResponseNudge = null,
                StreamingErrorCode = action.ErrorCode,
                StreamingNotice = null,
                IsCancellingAiResponse = false,
                CancellingResponseId = null,
                CancellingGenerationId = null,
                CancellationRequestId = null,
                VerifiedStopAnnouncementGenerationId = null,
            };
        }

        return state with
        {
            IsLoading = isHistory ? state.IsLoading : false,
            IsHistoryLoading = false,
            // Keep the last safe, same-project view on transient dependency failures so drafts and in-flight
            // verification survive temporary outages.
            Conversation = state.Conversation,
            ErrorCode = action.ErrorCode,
            StreamingErrorCode = action.ErrorCode,
            StreamingNotice = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceApplyPendingUpdates(
        ProjectConversationState state,
        ApplyPendingProjectConversationUpdatesAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (state.PendingUpdatesConversation is not { } pending ||
            !string.Equals(pending.ProjectId, action.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(state.RequestedProjectId ?? state.Conversation?.ProjectId ?? pending.ProjectId, action.ProjectId, StringComparison.Ordinal))
        {
            return state;
        }

        return ReduceLoaded(
            state,
            new ProjectConversationLoadedAction(
                pending,
                RequestedProjectId: action.ProjectId));
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceLeave(
        ProjectConversationState state,
        LeaveProjectConversationAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!string.IsNullOrWhiteSpace(action.ProjectId) &&
            state.RequestedProjectId is { } activeProject &&
            !string.Equals(activeProject, action.ProjectId, StringComparison.Ordinal))
        {
            return state;
        }

        return new ProjectConversationState(false, null, null)
        {
            HistoricalItems = [],
            ProjectScopeVersion = checked(state.ProjectScopeVersion + 1),
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceSetComposerMode(ProjectConversationState state, SetProjectConversationComposerModeAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with
        {
            ComposerMode = action.Mode,
            ComposerValidationErrorCode = null,
            SubmissionErrorCode = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceSubmitComposer(ProjectConversationState state, SubmitProjectConversationComposerAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        string? scopedProjectId = state.RequestedProjectId ?? state.Conversation?.ProjectId;
        if (scopedProjectId is not null && !string.Equals(scopedProjectId, action.ProjectId, StringComparison.Ordinal))
        {
            return state;
        }

        return state with
        {
            ComposerMode = action.Mode,
            IsSubmitting = true,
            ComposerValidationErrorCode = null,
            SubmissionErrorCode = null,
            StreamingNotice = null,
            VerifiedStopAnnouncementGenerationId = null,
            PendingSubmission = null,
            SubmissionRequestId = action.RequestId,
            RequestedProjectId = scopedProjectId ?? action.ProjectId,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceComposerValidationFailed(ProjectConversationState state, ProjectConversationComposerValidationFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!MatchesSubmission(state, action.RequestId, action.ScopeVersion, null))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            ComposerValidationErrorCode = action.ErrorCode,
            SubmissionErrorCode = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceSubmissionAccepted(ProjectConversationState state, ProjectConversationSubmissionAcceptedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!MatchesSubmission(state, action.RequestId, action.ScopeVersion, action.ProjectId))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            PendingSubmission = action.Receipt,
            ComposerValidationErrorCode = null,
            SubmissionErrorCode = null,
            SubmissionRequestId = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceSubmissionFailed(ProjectConversationState state, ProjectConversationSubmissionFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!MatchesSubmission(state, action.RequestId, action.ScopeVersion, action.ProjectId))
        {
            return state;
        }

        return state with
        {
            IsSubmitting = false,
            SubmissionErrorCode = action.ErrorCode,
            SubmissionRequestId = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseNudge(ProjectConversationState state, ProjectConversationAiResponseNudgeReceivedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return IsAcceptableNudge(state, action.Nudge)
            ? state with { LastAcceptedAiResponseNudge = action.Nudge, StreamingErrorCode = null, StreamingNotice = null }
            : state with { StreamingErrorCode = "ai-response-nudge-unsafe" };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseNudgeRejected(ProjectConversationState state, ProjectConversationAiResponseNudgeRejectedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with { StreamingErrorCode = action.ErrorCode };
    }

    // Reconnect is advisory (AC5): surface a transient localized "reconnected" notice and let the re-query effect
    // refresh authoritative state. The notice clears on the next accepted nudge or user submission.
    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseReconnect(
        ProjectConversationState state,
        ProjectConversationAiResponseReconnectAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if ((action.ScopeVersion != 0 && action.ScopeVersion != state.ProjectScopeVersion) ||
            !string.Equals(state.RequestedProjectId ?? state.Conversation?.ProjectId, action.ProjectId, StringComparison.Ordinal))
        {
            return state;
        }

        return state with { StreamingNotice = "reconnected", StreamingErrorCode = null };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseCancellationPending(ProjectConversationState state, ProjectConversationAiResponseCancellationPendingAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (action.ProjectId is not null &&
            (!string.Equals(state.RequestedProjectId ?? state.Conversation?.ProjectId, action.ProjectId, StringComparison.Ordinal) ||
             action.ScopeVersion != state.ProjectScopeVersion))
        {
            return state;
        }

        return state with
        {
            IsCancellingAiResponse = true,
            CancellingResponseId = action.ResponseId,
            CancellingGenerationId = action.GenerationId,
            StreamingErrorCode = null,
            StreamingNotice = null,
            VerifiedStopAnnouncementGenerationId = null,
            CancellationRequestId = action.RequestId,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseCancellationAccepted(ProjectConversationState state, ProjectConversationAiResponseCancellationAcceptedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!MatchesCancellation(state, action.RequestId, action.ScopeVersion, action.ProjectId))
        {
            return state;
        }

        return state with
        {
            PendingSubmission = action.Receipt,
            StreamingErrorCode = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceAiResponseCancellationFailed(ProjectConversationState state, ProjectConversationAiResponseCancellationFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        if (!MatchesCancellation(state, action.RequestId, action.ScopeVersion, action.ProjectId))
        {
            return state;
        }

        return state with
        {
            IsCancellingAiResponse = false,
            CancellingResponseId = null,
            CancellingGenerationId = null,
            StreamingErrorCode = action.ErrorCode,
            CancellationRequestId = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceOpenWhyPanel(ProjectConversationState state, OpenProjectAssociationWhyPanelAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return state with
        {
            IsWhyPanelLoading = true,
            WhyPanel = null,
            WhyPanelProjectId = action.ProjectId,
            WhyPanelAssociationId = action.AssociationId,
            WhyPanelErrorCode = null,
        };
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceWhyPanelLoaded(ProjectConversationState state, ProjectAssociationWhyPanelLoadedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return IsCurrentPanelRequest(state, action.ProjectId, action.AssociationId)
            ? state with { IsWhyPanelLoading = false, WhyPanel = action.Panel, WhyPanelErrorCode = null }
            : state;
    }

    [ReducerMethod]
    public static ProjectConversationState ReduceWhyPanelFailed(ProjectConversationState state, ProjectAssociationWhyPanelFailedAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        return IsCurrentPanelRequest(state, action.ProjectId, action.AssociationId)
            ? state with { IsWhyPanelLoading = false, WhyPanel = null, WhyPanelErrorCode = action.ErrorCode }
            : state;
    }

    [ReducerMethod(typeof(CloseProjectAssociationWhyPanelAction))]
    public static ProjectConversationState ReduceCloseWhyPanel(ProjectConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state with
        {
            IsWhyPanelLoading = false,
            WhyPanel = null,
            WhyPanelProjectId = null,
            WhyPanelAssociationId = null,
            WhyPanelErrorCode = null,
        };
    }

    private static bool IsCurrentPanelRequest(ProjectConversationState state, string projectId, string associationId)
        => string.Equals(state.WhyPanelProjectId, projectId, StringComparison.Ordinal) &&
            string.Equals(state.WhyPanelAssociationId, associationId, StringComparison.Ordinal);

    private static bool MatchesSubmission(
        ProjectConversationState state,
        string? requestId,
        long scopeVersion,
        string? projectId)
        => (requestId is null || string.Equals(requestId, state.SubmissionRequestId, StringComparison.Ordinal)) &&
            (requestId is null || scopeVersion == state.ProjectScopeVersion) &&
            (projectId is null || string.Equals(projectId, state.RequestedProjectId ?? state.Conversation?.ProjectId, StringComparison.Ordinal));

    private static bool MatchesCancellation(
        ProjectConversationState state,
        string? requestId,
        long scopeVersion,
        string? projectId)
        => (requestId is null || string.Equals(requestId, state.CancellationRequestId, StringComparison.Ordinal)) &&
            (requestId is null || scopeVersion == state.ProjectScopeVersion) &&
            (projectId is null || string.Equals(projectId, state.RequestedProjectId ?? state.Conversation?.ProjectId, StringComparison.Ordinal));

    private static IReadOnlyList<ProjectConversationItemModel> MergeItems(
        IEnumerable<ProjectConversationItemModel> preferred,
        IEnumerable<ProjectConversationItemModel> fallback)
    {
        Dictionary<string, ProjectConversationItemModel> byId = new(StringComparer.Ordinal);
        List<string> order = [];
        foreach (ProjectConversationItemModel item in preferred.Concat(fallback))
        {
            if (byId.ContainsKey(item.ItemId))
            {
                continue;
            }

            byId[item.ItemId] = item;
            order.Add(item.ItemId);
        }

        return order.Select(id => byId[id]).ToArray();
    }

    private static IReadOnlyList<ProjectConversationItemModel> MergeHistoryItems(
        IEnumerable<ProjectConversationItemModel> accumulated,
        IEnumerable<ProjectConversationItemModel> loaded)
    {
        Dictionary<string, ProjectConversationItemModel> byId = new(StringComparer.Ordinal);
        List<string> order = [];
        foreach (ProjectConversationItemModel item in accumulated.Concat(loaded))
        {
            if (!byId.TryGetValue(item.ItemId, out ProjectConversationItemModel? existing))
            {
                byId[item.ItemId] = item;
                order.Add(item.ItemId);
            }
            else if (item.SourceVersion > existing.SourceVersion)
            {
                // History responses may overlap and complete out of order. Keep the newest durable version while
                // preserving the item's established visual position; the current page still wins in MergeItems.
                byId[item.ItemId] = item;
            }
        }

        return order.Select(id => byId[id]).ToArray();
    }

    private static bool IsAcceptableNudge(ProjectConversationState state, ProjectConversationAiResponseNudgeModel nudge)
    {
        // Fail closed on project identity. Guarding on "Conversation is not null" meant the cross-project check was
        // skipped for the whole window in which a reload is in flight, so a foreign-project nudge was accepted there.
        if (state.Conversation is not { } loaded ||
            !string.Equals(loaded.ProjectId, nudge.ProjectId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(nudge.RedactionState, "metadata_only", StringComparison.Ordinal) ||
            !string.Equals(nudge.VisibilityState, "metadata_only", StringComparison.Ordinal))
        {
            return false;
        }

        if (state.LastAcceptedAiResponseNudge is { } prior &&
            string.Equals(prior.ProjectId, nudge.ProjectId, StringComparison.Ordinal) &&
            string.Equals(prior.ConversationId, nudge.ConversationId, StringComparison.Ordinal) &&
            string.Equals(prior.ResponseId, nudge.ResponseId, StringComparison.Ordinal) &&
            string.Equals(prior.GenerationId, nudge.GenerationId, StringComparison.Ordinal) &&
            (nudge.SourceVersion < prior.SourceVersion || nudge.Sequence <= prior.Sequence))
        {
            return false;
        }

        ProjectConversationAiResponseProgressModel? current = state.Conversation?.Items
            .Select(static item => item.AiResponseProgress)
            .OfType<ProjectConversationAiResponseProgressModel>()
            .FirstOrDefault(progress =>
                string.Equals(progress.ProjectId, nudge.ProjectId, StringComparison.Ordinal) &&
                string.Equals(progress.ConversationId, nudge.ConversationId, StringComparison.Ordinal) &&
                string.Equals(progress.ResponseId, nudge.ResponseId, StringComparison.Ordinal) &&
                string.Equals(progress.GenerationId, nudge.GenerationId, StringComparison.Ordinal));

        return current is null ||
            nudge.SourceVersion >= current.SourceVersion &&
            nudge.Sequence > current.Sequence;
    }

    private static bool SameStringSequence(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
        => ReferenceEquals(left, right) ||
            (left ?? []).SequenceEqual(right ?? [], StringComparer.Ordinal);

    private static bool SameAiSourceFragments(
        IReadOnlyList<ProjectConversationAiSourceFragmentModel>? left,
        IReadOnlyList<ProjectConversationAiSourceFragmentModel>? right)
        => ReferenceEquals(left, right) ||
            (left ?? []).SequenceEqual(right ?? []);
}
