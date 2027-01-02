using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Queries;

internal static class ChatBotReadQueryResultMapper
{
    private static readonly JsonSerializerOptions ProjectConversationEtagJsonOptions = new(JsonSerializerDefaults.Web);

    public static IResult ProjectConversationHttpResult(HttpContext httpContext, ProjectConversationResponse response)
    {
        httpContext.Response.Headers.Vary = "Authorization";
        if (response.Status == ProjectConversationReadStatus.Degraded)
        {
            httpContext.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(response);
        }

        string etag = ProjectConversationEtagFor(response);
        httpContext.Response.Headers.ETag = etag;
        httpContext.Response.Headers.CacheControl = "private, no-cache";
        return RequestMatchesEtag(httpContext, etag)
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Ok(response);
    }

    public static string? EncodeNextCursor(ProjectConversationPage page, Func<ProjectConversationCursorPosition, string> encode)
        => page.NextCursorPosition is null ? null : encode(page.NextCursorPosition);

    public static ProjectConversationResponse BuildProjectConversationResponse(
        string projectId,
        string tenantId,
        ProjectConversationPage page,
        string? nextCursor,
        string requestCorrelationId,
        ProjectAiContextPackage? aiContextPackage,
        bool correctedContextBlocked = false,
        IReadOnlyDictionary<string, EmailSourceContextEnrichment>? emailEnrichments = null,
        IReadOnlyDictionary<string, ParticipantAttributionEnrichment>? participantEnrichments = null,
        IReadOnlyDictionary<string, IReadOnlyList<ProjectConversationReviewHistoryEntry>>? annotations = null,
        bool auditDetail = false,
        IReadOnlyDictionary<string, TaskIntentClassificationEnrichment>? intentEnrichments = null,
        IReadOnlyDictionary<string, AiSummaryReadEnrichment>? aiSummaryEnrichments = null)
    {
        bool InScope(ProjectConversationItemView row) => row.TenantId == tenantId && row.ProjectId == projectId &&
            (row.Kind is ProjectConversationItemKind.EmailDerived or ProjectConversationItemKind.Participant or ProjectConversationItemKind.Attachment ||
             // Legacy status placeholders have no operation or catalog entry. Preserve the generic card only.
             row is { Kind: ProjectConversationItemKind.FailureState, RedactionState: "metadata_only",
                 OperationId: null, MessageCatalogCode: null, FailureStateKind: null } ||
             ConversationWorkflowHistory.Visible(row));

        page = page with
        {
            Items = page.Items.Where(InScope).ToArray(),
            AuthoritativeItems = page.AuthoritativeItems?.Where(InScope).ToArray(),
            LatestItem = page.LatestItem is { } last && InScope(last) ? last : null,
        };
        ProjectConversationReadStatus status = ProjectConversationReadStatus.Empty;
        LifecycleState state = LifecycleState.Proposed;
        string? safeNextAction = "none";
        var authoritative = page.AuthoritativeItems ?? page.Items;
        var current = ProjectConversationItemView.CurrentContextRows(authoritative);
        ProjectConversationItemView? correctingItem = current
            .FirstOrDefault(static item => item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed);
        ProjectConversationItemView? staleItem = current
            .FirstOrDefault(static item => item.IsCorrectedContextStale == true);
        if (page.Items.Count > 0)
        {
            ProjectConversationItemView latest = page.AuthoritativeItems is null && page.LatestItem is not null
                ? page.LatestItem
                : ProjectConversationItemView.LatestOf(current) ?? ProjectConversationItemView.LatestOf(page.Items)!;
            state = correctingItem?.LifecycleState ?? latest.LifecycleState;
            status = correctedContextBlocked || correctingItem is not null
                ? ProjectConversationReadStatus.Blocked
                : staleItem is not null
                    ? ProjectConversationReadStatus.Stale
                    : latest.LifecycleState switch
                    {
                        LifecycleState.Correcting or LifecycleState.CorrectionDelayed => ProjectConversationReadStatus.Blocked,
                        LifecycleState.Failed => ProjectConversationReadStatus.Degraded,
                        LifecycleState.Corrected when latest.SafeNextAction is not (null or "none") => ProjectConversationReadStatus.Stale,
                        _ => ProjectConversationReadStatus.Current,
                    };
            safeNextAction = correctingItem?.SafeNextAction
                ?? staleItem?.SafeNextAction
                ?? ConversationWorkflowHistory.ForRead(latest, auditDetail).SafeNextAction
                ?? (status == ProjectConversationReadStatus.Current ? "none" : "wait-for-propagation");
        }
        else if (correctedContextBlocked)
        {
            status = ProjectConversationReadStatus.Blocked;
            state = LifecycleState.Correcting;
            safeNextAction = "wait-for-propagation";
        }

        // Legacy source rows have no correction marker. Match their decision even across pages.
        var priorCorrections = authoritative
            .Where(item => item.PriorProjectId == projectId && item.CorrectedProjectId != projectId)
            .Select(item => (item.AssociationId, item.SourceVersion)).ToHashSet();
        // Participants and attachments have independent cursors but inherit the email's score.
        var priorEmails = current
            .Where(item => ProjectConversationItemView.IsSourceEmailEnrichableKind(item.Kind) &&
                priorCorrections.Contains((item.AssociationId, item.SourceVersion)))
            .Select(item => (item.AssociationId, item.IntakeId)).ToHashSet();
        ProjectConversationItemView Project(ProjectConversationItemView item)
            => ConversationWorkflowHistory.ForRead(item.ForProjectRead(priorCorrections, priorEmails), auditDetail);

        var subjects = page.Items.Select(ConversationWorkflowHistory.Subject).ToHashSet();
        var histories = authoritative
            .Where(item => subjects.Contains(ConversationWorkflowHistory.Subject(item)) &&
                ConversationWorkflowHistory.Visible(item) && item.Kind != ProjectConversationItemKind.Participant)
            .Select(Project)
            .GroupBy(ConversationWorkflowHistory.Subject)
            .ToDictionary(group => group.Key, group => ConversationWorkflowHistory.ForSubject(group,
                group.Key.Family == "association" ? annotations?.GetValueOrDefault(group.Key.Id) : null));

        var visible = page.Items
            .Select(item =>
            {
                ProjectConversationItemView projected = Project(item);
                if (!correctedContextBlocked &&
                    projected.LifecycleState is not (LifecycleState.Correcting or LifecycleState.CorrectionDelayed) &&
                    projected.IsCorrectedContextStale != true)
                {
                    return projected;
                }

                return projected with
                {
                    IsCorrectedContextStale = true,
                    AttachmentFolderId = null,
                    AttachmentFileId = null,
                    AttachmentAiContextEligibility = projected.Kind == ProjectConversationItemKind.Attachment
                        ? "corrected-context-stale"
                        : projected.AttachmentAiContextEligibility,
                    AttachmentAllowedActions = projected.Kind == ProjectConversationItemKind.Attachment
                        ? []
                        : projected.AttachmentAllowedActions,
                };
            })
            .ToArray();
        HashSet<string> suppressedAcrossPage = new(StringComparer.Ordinal);
        if (aiSummaryEnrichments is { Count: > 0 })
        {
            foreach (AiSummaryReadEnrichment enrichment in aiSummaryEnrichments.Values)
            {
                foreach (string suppressed in enrichment.SuppressedSourceIds)
                {
                    suppressedAcrossPage.Add(suppressed);
                }
            }

            if (aiContextPackage is not null && suppressedAcrossPage.Count > 0)
            {
                aiContextPackage = aiContextPackage with
                {
                    IncludedFiles = aiContextPackage.IncludedFiles
                        .Where(file =>
                            !suppressedAcrossPage.Contains(file.SourceEvidenceReference) &&
                            !suppressedAcrossPage.Contains(file.SourceProviderAttachmentId) &&
                            !suppressedAcrossPage.Contains(file.ReferenceToken) &&
                            !suppressedAcrossPage.Contains(file.FileId) &&
                            !suppressedAcrossPage.Contains(file.FolderId))
                        .ToArray(),
                    ExcludedFiles = aiContextPackage.ExcludedFiles
                        .Where(file =>
                            !suppressedAcrossPage.Contains(file.ReferenceToken) &&
                            (string.IsNullOrWhiteSpace(file.SourceEvidenceReference) || !suppressedAcrossPage.Contains(file.SourceEvidenceReference)))
                        .ToArray(),
                    SourceEvidenceReferences = aiContextPackage.SourceEvidenceReferences
                        .Where(reference => !suppressedAcrossPage.Contains(reference))
                        .ToArray(),
                    ContextFragments = aiContextPackage.ContextFragments?
                        .Where(fragment => !suppressedAcrossPage.Contains(fragment.SourceEvidenceId))
                        .ToArray(),
                    QuarantinedFragmentReferences = aiContextPackage.QuarantinedFragmentReferences?
                        .Where(reference => !suppressedAcrossPage.Any(suppressed => reference.Contains(suppressed, StringComparison.Ordinal)))
                        .ToArray(),
                };
            }
        }

        return new ProjectConversationResponse(
            projectId,
            visible.FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item.ProjectDisplayName))?.ProjectDisplayName,
            // Story 10.6b: surface the requester's own (kebab) tenant id so the UI can join the tenant-scoped
            // project-conversation projection-changed SignalR group for AI response streaming re-query. Same-tenant
            // metadata only — never another tenant's identifier.
            tenantId,
            status,
            state,
            visible.Select(item => ToContractItem(
                item,
                histories.GetValueOrDefault(ConversationWorkflowHistory.Subject(item)),
                emailEnrichments is not null && emailEnrichments.TryGetValue(item.ItemId, out EmailSourceContextEnrichment? enrichment)
                    ? enrichment
                    : null,
                participantEnrichments is not null && participantEnrichments.TryGetValue(item.ItemId, out ParticipantAttributionEnrichment? participantEnrichment)
                    ? participantEnrichment
                    : null,
                intentEnrichments is not null && intentEnrichments.TryGetValue(item.ItemId, out TaskIntentClassificationEnrichment? intentEnrichment)
                    ? intentEnrichment
                    : null,
                aiSummaryEnrichments is not null && aiSummaryEnrichments.TryGetValue(item.ItemId, out AiSummaryReadEnrichment? aiSummaryEnrichment)
                    ? aiSummaryEnrichment
                    : null)).ToArray(),
            new ProjectConversationCursorPage(nextCursor, page.HasMore, page.PageSize)
            {
                AuthoritativeCoverage = BuildConversationCoverage(page, suppressedAcrossPage),
                IsAllCoveringEmpty = (page.AuthoritativeItems ?? page.Items).Count == 0 && !page.HasMore,
            },
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-response.v1",
            requestCorrelationId,
            safeNextAction,
            aiContextPackage);
    }

    private static IReadOnlyList<ProjectConversationStreamCoverage> BuildConversationCoverage(
        ProjectConversationPage page,
        HashSet<string>? suppressedSourceIds = null)
        => (page.AuthoritativeItems ?? page.Items)
            .Where(item => !string.IsNullOrWhiteSpace(item.SourceConversationId) &&
                (suppressedSourceIds is not { Count: > 0 } || !suppressedSourceIds.Contains(item.SourceConversationId)))
            .GroupBy(static item => item.SourceConversationId, StringComparer.Ordinal)
            .Select(static group =>
            {
                long[] versions = group.Select(static item => item.SourceVersion).Distinct().Order().ToArray();
                bool contiguous = versions.Length == 0 || versions[^1] - versions[0] + 1 == versions.Length;
                return new ProjectConversationStreamCoverage(
                    group.Key,
                    versions.Length == 0 ? 0 : versions[0],
                    versions.Length == 0 ? 0 : versions[^1],
                    contiguous,
                    contiguous);
            })
            .OrderBy(static coverage => coverage.StateOwnerAggregateId, StringComparer.Ordinal)
            .ToArray();

    public static TaskIntentReview TaskIntentReviewUnavailable(string projectId, string taskIntentId, string reasonCode, string requestCorrelationId)
        => new(
            projectId,
            taskIntentId,
            Available: false,
            reasonCode,
            null,
            null,
            [],
            [],
            null,
            null,
            requestCorrelationId,
            "unavailable",
            "chatbot.task-intent-review.v1");

    public static TaskIntentReview BuildTaskIntentReview(
        TaskIntentRecord record,
        MailboxMessageContentResult source,
        string requestCorrelationId)
        => new(
            record.ProjectId,
            record.TaskIntentId,
            Available: true,
            record.ReasonCode,
            record,
            new TaskIntentReviewSourceMessage(
                record.SourceMessageId,
                source.Content ?? string.Empty,
                source.ContentType,
                source.RedactionState,
                record.SourceVersion.ToString(CultureInfo.InvariantCulture),
                record.SourceEvidenceOffsets.Select(static evidence => evidence.EvidenceReference).ToArray()),
            AvailableTransitionsFor(record),
            AuditHistoryFor(record),
            record.State,
            record.SourceVersion,
            string.IsNullOrWhiteSpace(record.CorrelationId) ? requestCorrelationId : record.CorrelationId,
            record.RedactionState,
            "chatbot.task-intent-review.v1");

    public static AssociationRoutingStatus BuildAssociationRoutingStatus(AssociationCandidateView view, string requestCorrelationId)
        => BuildAssociationRoutingStatus(view, requestCorrelationId, nowUtc: null);

    public static AssociationRoutingStatus BuildAssociationRoutingStatus(AssociationCandidateView view, string requestCorrelationId, DateTimeOffset? nowUtc)
    {
        (string? owner, string? action) = view.LifecycleState switch
        {
            LifecycleState.NeedsReview when view.ScoringPending => ("operations", "retry-status"),
            LifecycleState.NeedsReview => ("association-reviewer", "review-evidence"),
            LifecycleState.Rejected => ("association-reviewer", "inspect-rejection"),
            LifecycleState.Deferred => ("association-reviewer", "review-deferred"),
            LifecycleState.Failed => (view.ResponsibleOwnerRole ?? "project-admin", view.SafeNextAction ?? "linked-successor"),
            LifecycleState.Skipped => (view.ResponsibleOwnerRole ?? "project-admin", view.SafeNextAction ?? "linked-successor"),
            _ => (view.ResponsibleOwnerRole, view.SafeNextAction),
        };
        if (view.DecisionEnvelopeId is not null && view.SafeNextAction is { } committedAction)
        {
            action = committedAction;
        }

        IReadOnlyList<AssociationReasonCode> reasonCodes = BuildAssociationReasonCodes(view);
        IReadOnlyList<AssociationEvidenceReference> evidenceRefs = BuildAssociationEvidenceRefs(view, nowUtc);
        string[] disabledReasons = BuildAssociationDisabledReasons(view, evidenceRefs);
        string[] nextActions = BuildAssociationNextActionCodes(view);
        bool hasParticipatingLearnedSignal = view.LearnedSignalEvaluations is { Count: > 0 } &&
            view.LearnedSignalEvaluations.Any(IsParticipatingLearnedSignal);
        bool hasConflict = reasonCodes.Contains(AssociationReasonCode.ConflictingDeterministicEvidence) ||
            reasonCodes.Contains(AssociationReasonCode.CorrectionLearnedSignalDeterministicConflict) ||
            view.Exclusions.Any(static exclusion => exclusion.State == AssociationExclusionState.Conflict);
        double? activeHighThreshold = view.ActiveHighThreshold ??
            (string.Equals(view.ThresholdPolicyVersion, AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion, StringComparison.Ordinal)
                ? AssociationThresholdPolicySnapshot.DefaultM0High
                : null);
        IReadOnlyList<AssociationSignalClass>? requiredEvidenceClasses = view.RequiredEvidenceClasses is { Count: > 0 }
            ? view.RequiredEvidenceClasses
            : view.Outcome == AssociationScoringOutcome.AutoAssociated && reasonCodes.Contains(AssociationReasonCode.RequiredEvidencePresent)
                ? view.Candidates
                    .SelectMany(static candidate => candidate.ConfidenceInputs)
                    .Select(static input => input.SignalClass)
                    .Where(static signal => signal is AssociationSignalClass.ExplicitProjectIdentifier or AssociationSignalClass.MailboxRoutingRule or AssociationSignalClass.ConversationThreadIdentifier)
                    .Distinct()
                    .ToArray()
                : null;
        if (requiredEvidenceClasses is { Count: 0 })
        {
            requiredEvidenceClasses = null;
        }

        return new AssociationRoutingStatus(
            view.AssociationId,
            view.IntakeId,
            view.SourceMailboxId,
            view.SourceConversationId,
            view.SourceThreadId,
            view.LifecycleState,
            view.Outcome,
            view.ThresholdBand,
            view.ConfidenceScore,
            reasonCodes,
            view.LifecycleState is LifecycleState.Rejected or LifecycleState.Deferred ? [] : view.Candidates,
            view.Exclusions,
            view.ThresholdPolicyVersion,
            evidenceRefs,
            view.DerivationKernelVersion,
            view.DetectedAt,
            view.SourceProvenance,
            view.RedactionState,
            view.RetentionClass,
            "chatbot.association-routing-status.v1",
            view.SourceVersion,
            string.IsNullOrWhiteSpace(view.CorrelationId) ? requestCorrelationId : view.CorrelationId,
            disabledReasons,
            nextActions,
            view.DecisionKind,
            view.DecidedAt,
            view.DecisionActorId,
            view.DecisionActorType,
            view.DecisionNoteRedactionState,
            view.CorrectedProjectId,
            view.PriorProjectId,
            view.PredecessorAssociationId,
            view.SupersedesAssociationId,
            view.SupersededByAssociationId,
            view.CorrectionId,
            SupersedingCorrectionLinkFor(view),
            !string.IsNullOrWhiteSpace(view.SupersededByAssociationId) || !string.IsNullOrWhiteSpace(view.CorrectionId),
            view.CorrectionKind,
            view.CorrectedAt,
            view.CorrectionActorId,
            view.CorrectionActorType,
            view.CorrectionRationaleRedactionState,
            view.DownstreamImpactStatus,
            view.PropagationStatus,
            view.PropagationProgressNumerator,
            view.PropagationProgressDenominator,
            view.PropagationEstimatedCompletionAtUtc,
            view.IsCorrectedContextStale,
            owner,
            action,
            view.WorkflowInstanceId,
            view.RequiredStoreKeys,
            view.CompletedStoreKeys,
            view.FailedStoreKeys,
            view.ExternalSender,
            view.StrictnessPolicy,
            view.RoutingReason)
        {
            CurrentProjectId = view.CanProject ? view.ProjectId : null,
            OperationId = view.OperationId,
            CorrectionProgress = view.CorrectionProgress?.Progress,
            ScoringPending = view.ScoringPending,
            DecisionEnvelopeId = view.DecisionEnvelopeId,
            DecisionSlotId = view.DecisionEnvelopeRevision is > 0
                ? Contracts.Identities.AssociationDecisionSlot.ForRound(view.AssociationId, view.DecisionEnvelopeRevision.Value - 1)
                : null,
            DecisionEvidenceFingerprint = view.DecisionEvidenceFingerprint,
            LearnedSignalEvaluations = view.LearnedSignalEvaluations,
            SuccessorAssociationId = view.SuccessorAssociationId ?? view.SupersededByAssociationId,
            IsTerminal = view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped or LifecycleState.Corrected,
            CanReprocess = view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped &&
                string.IsNullOrWhiteSpace(view.SupersededByAssociationId),
            RetryCount = view.AttemptCount is > 0 ? view.AttemptCount.Value - 1 : null,
            MaxAttempts = view.AttemptCount is not null
                ? Contracts.Recovery.RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.AssociationEvaluation).MaxTotalAttempts
                : null,
            RetryProfileVersion = view.RetryProfileVersion,
            FailureReasonCode = string.IsNullOrWhiteSpace(view.FailureReasonCode)
                ? null
                : ChatBotMessageCatalog.IsKnown(view.FailureReasonCode) && view.FailureReasonCode != ChatBotMessageCodes.GenericDenial
                    ? view.FailureReasonCode
                    : ChatBotMessageCodes.AssociationFailed,
            FailureClassification = DeriveAssociationFailureClassification(view),
            OperationalState = DeriveAssociationOperationalState(view),
            RetryEligible = view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped
                ? false
                : null,
            PriorOutcome = BuildAssociationPriorOutcome(view, requestCorrelationId),
            RescoredOnResume = view.RescoredOnResume ? true : null,
            CandidateVisibilityRule = view.CanProject && view.Candidates.Count <= 1
                ? "current-project-only"
                : "authorized-candidates-only",
            ActiveHighThreshold = activeHighThreshold,
            RequiredEvidenceClasses = requiredEvidenceClasses,
            EvidenceConflictFree = !hasConflict,
            ExplanationAiInferenceUsed = false,
            CorrectionInfluenceParticipated = hasParticipatingLearnedSignal,
            AiContextBlocked = view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed || view.IsCorrectedContextStale,
            OriginalDecisionSummary = view.OriginalDecisionSummary,
        };
    }

    internal static bool IsParticipatingLearnedSignal(AssociationLearnedSignalProvenance signal)
        => signal is not null &&
            signal.AppliedContribution > 0.0 &&
            signal.ReasonCode == AssociationReasonCode.CorrectionLearnedSignalApplied &&
            !string.Equals(signal.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase);

    private static OperationPriorOutcome? BuildAssociationPriorOutcome(AssociationCandidateView view, string requestCorrelationId)
    {
        bool hasPriorContext = view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped
            || !string.IsNullOrWhiteSpace(view.PredecessorAssociationId)
            || !string.IsNullOrWhiteSpace(view.SupersededByAssociationId);
        if (!hasPriorContext)
        {
            return null;
        }

        string? operationId = view.DecisionEnvelopeId ?? view.OperationId ?? view.PredecessorAssociationId;
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return null;
        }

        string reasonCode = view.LifecycleState switch
        {
            LifecycleState.Failed => !string.IsNullOrWhiteSpace(view.FailureReasonCode) &&
                ChatBotMessageCatalog.IsKnown(view.FailureReasonCode) &&
                view.FailureReasonCode != ChatBotMessageCodes.GenericDenial
                    ? view.FailureReasonCode
                    : ChatBotMessageCodes.AssociationFailed,
            LifecycleState.Skipped => ChatBotMessageCodes.AssociationSkipped,
            LifecycleState.Rejected => ChatBotMessageCodes.AssociationDecisionRejected,
            _ when !string.IsNullOrWhiteSpace(view.PredecessorAssociationId) => ChatBotMessageCodes.ReprocessCreated,
            _ => ChatBotMessageCodes.CommandAccepted,
        };

        return new OperationPriorOutcome(
            CommandId: operationId,
            CorrelationId: string.IsNullOrWhiteSpace(view.CorrelationId) ? requestCorrelationId : view.CorrelationId,
            OperationId: operationId,
            LifecycleState: view.LifecycleState,
            AcceptedAt: view.DecidedAt ?? view.DetectedAt,
            ReasonCode: reasonCode,
            RetryEligible: false);
    }

    private static RecoveryFailureClassificationState? DeriveAssociationFailureClassification(AssociationCandidateView view)
        => view.LifecycleState switch
        {
            LifecycleState.Skipped => RecoveryFailureClassificationState.Skipped,
            LifecycleState.Failed => RecoveryFailureClassificationState.Failed,
            LifecycleState.Rejected => RecoveryFailureClassificationState.Terminal,
            LifecycleState.NeedsReview or LifecycleState.Deferred => RecoveryFailureClassificationState.Review,
            LifecycleState.Received => RecoveryFailureClassificationState.Pending,
            LifecycleState.Correcting or LifecycleState.CorrectionDelayed => RecoveryFailureClassificationState.Pending,
            _ => null,
        };

    private static OperationalStatusIndicator DeriveAssociationOperationalState(AssociationCandidateView view)
    {
        if (view.IsCorrectedContextStale || view.LifecycleState == LifecycleState.CorrectionDelayed)
        {
            return OperationalStatusIndicator.Stale;
        }

        if (view.ScoringPending || view.LifecycleState is LifecycleState.Deferred or LifecycleState.Correcting or LifecycleState.Received)
        {
            return OperationalStatusIndicator.Waiting;
        }

        if (view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped or LifecycleState.Corrected)
        {
            return OperationalStatusIndicator.Terminal;
        }

        return OperationalStatusIndicator.Ready;
    }

    private static bool RequestMatchesEtag(HttpContext httpContext, string etag)
    {
        if (!httpContext.Request.Headers.TryGetValue("If-None-Match", out Microsoft.Extensions.Primitives.StringValues values))
        {
            return false;
        }

        return values
            .SelectMany(static value => value?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [])
            .Any(candidate => string.Equals(candidate, "*", StringComparison.Ordinal) || string.Equals(candidate, etag, StringComparison.Ordinal));
    }

    private static string ProjectConversationEtagFor(ProjectConversationResponse response)
    {
        ProjectConversationResponse stableResponse = response with
        {
            CorrelationId = string.Empty,
            AiContextPackage = response.AiContextPackage is null
                ? null
                : response.AiContextPackage with { CorrelationId = string.Empty },
        };
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(stableResponse, ProjectConversationEtagJsonOptions);
        return $"\"{Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant()}\"";
    }

    private static IReadOnlyList<TaskIntentAvailableTransition> AvailableTransitionsFor(TaskIntentRecord record)
    {
        if (record.State is TaskIntentState.Captured && !record.ConversionReadinessBlocked)
        {
            return
            [
                new("convert", "Convert to AI action proposal", Enabled: true),
                new("not-actionable", "Not actionable", Enabled: true),
                new("duplicate", "Duplicate", Enabled: true, RequiresPredecessorTaskIntentId: true),
                new("already-handled", "Already handled", Enabled: true),
                new("out-of-scope", "Out of scope", Enabled: true),
            ];
        }

        string reason = record.ConversionReadinessBlocked
            ? TaskIntentReasonCodes.StaleCorrectedContext
            : record.State is TaskIntentState.Converted
                ? TaskIntentReasonCodes.AlreadyConverted
                : TaskIntentReasonCodes.TerminalState;
        return
        [
            new("convert", "Convert to AI action proposal", Enabled: false, reason),
            new("not-actionable", "Not actionable", Enabled: false, reason),
            new("duplicate", "Duplicate", Enabled: false, reason, RequiresPredecessorTaskIntentId: true),
            new("already-handled", "Already handled", Enabled: false, reason),
            new("out-of-scope", "Out of scope", Enabled: false, reason),
        ];
    }

    private static IReadOnlyList<TaskIntentTransitionAuditSummary> AuditHistoryFor(TaskIntentRecord record)
        => string.IsNullOrWhiteSpace(record.AuditOperationId) ||
            string.IsNullOrWhiteSpace(record.ReviewerActorId) ||
            record.DecidedAtUtc is null
                ? []
                : [new TaskIntentTransitionAuditSummary(
                    record.AuditOperationId,
                    "recorded",
                    record.ReviewerActorId,
                    record.DecidedAtUtc.Value,
                    record.ReasonCode,
                    record.CorrelationId,
                    record.RedactionState)];

    private static ProjectConversationItem ToContractItem(
        ProjectConversationItemView item,
        IReadOnlyList<ProjectConversationReviewHistoryEntry>? history,
        EmailSourceContextEnrichment? emailEnrichment = null,
        ParticipantAttributionEnrichment? participantEnrichment = null,
        TaskIntentClassificationEnrichment? intentEnrichment = null,
        AiSummaryReadEnrichment? aiSummaryEnrichment = null)
    {
        bool isEmailStaleByProjection = item.Kind == ProjectConversationItemKind.EmailDerived &&
            (item.IsCorrectedContextStale == true || item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed);
        if (isEmailStaleByProjection &&
            emailEnrichment is { ContentState: EmailSourceContentState.Available or EmailSourceContentState.MetadataOnly })
        {
            emailEnrichment = new EmailSourceContextEnrichment(
                EmailSourceContentState.Stale,
                SourceEvidenceFreshness.Stale,
                emailEnrichment.ObservedAtUtc,
                ContentMediaType: emailEnrichment.ContentMediaType);
        }

        if (isEmailStaleByProjection &&
            intentEnrichment is not null &&
            intentEnrichment.EvaluationState != TaskIntentEvaluationState.Redacted)
        {
            intentEnrichment = intentEnrichment with
            {
                Category = null,
                EvaluationState = TaskIntentEvaluationState.SourceVersionMismatch,
                ConfidenceScore = 0.0,
                RedactionState = "unavailable",
                MessageCode = Governance.IntentDetection.TaskIntentDetectorReasonCodes.SourceVersionMismatch,
                SafeGuidanceCode = Governance.IntentDetection.TaskIntentSafeGuidanceCodes.RefreshAndInspectSource,
                EvidenceOffsets = null,
                SuppressDetectedIntent = true,
            };
        }

        bool isParticipantStaleByProjection = item.Kind == ProjectConversationItemKind.Participant &&
            (item.IsCorrectedContextStale == true || item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed);
        if (isParticipantStaleByProjection &&
            participantEnrichment is { DisplayState: ParticipantDisplayState.Available or ParticipantDisplayState.StableIdFallback })
        {
            participantEnrichment = participantEnrichment with
            {
                DisplayState = ParticipantDisplayState.Stale,
                Freshness = SourceEvidenceFreshness.Stale,
                AuthorityPosture = "stale-no-authority",
                AuthorityUnavailableReason = "stale-participant-display",
                SafeActorLabel = participantEnrichment.SuppressPartyId ? string.Empty : (item.PartyId ?? string.Empty),
            };
        }

        bool suppressEmailSensitiveMetadata = item.Kind == ProjectConversationItemKind.EmailDerived &&
            emailEnrichment?.SuppressSensitiveMetadata == true;
        string effectiveRedactionState = suppressEmailSensitiveMetadata
            ? emailEnrichment!.ContentState switch
            {
                EmailSourceContentState.Unauthorized => "unauthorized",
                EmailSourceContentState.AuditOnly => "audit_only",
                EmailSourceContentState.Unavailable => "unavailable",
                _ => "redacted",
            }
            : item.Kind == ProjectConversationItemKind.Participant &&
              !string.IsNullOrWhiteSpace(participantEnrichment?.EffectiveItemRedactionState)
                ? participantEnrichment.EffectiveItemRedactionState!
                : item.RedactionState;
        ProjectConversationItemView effectiveItem = suppressEmailSensitiveMetadata
            ? item with
            {
                SourceProviderMessageId = null,
                InternetMessageId = null,
                SourceThreadId = null,
                SourceProvenanceDisplayToken = null,
                RedactionState = effectiveRedactionState,
                Authenticity = null,
                DelegatedSender = null,
                ExternalSender = null,
            }
            : item.Kind == ProjectConversationItemKind.Participant && participantEnrichment is not null
                ? item with
                {
                    ActorKind = participantEnrichment.EffectiveActorKind ?? item.ActorKind,
                    ActorLabel = participantEnrichment.SafeActorLabel ?? item.ActorLabel,
                    PartyId = participantEnrichment.SuppressPartyId ? null : item.PartyId,
                    ParticipantDisplayKind = participantEnrichment.EffectiveDisplayKind ?? item.ParticipantDisplayKind,
                    ParticipantEvidenceReference = participantEnrichment.SuppressEvidenceReference ? null : item.ParticipantEvidenceReference,
                    ParticipantEvidenceFingerprint = participantEnrichment.SuppressEvidenceFingerprint ? null : item.ParticipantEvidenceFingerprint,
                    ParticipantAllowedReviewActions = participantEnrichment.SuppressReviewActions ? [] : item.ParticipantAllowedReviewActions,
                    ParticipantRedactionState = participantEnrichment.EffectiveParticipantRedactionState ?? item.ParticipantRedactionState,
                    ParticipantBlockedReason = participantEnrichment.DisplayState == ParticipantDisplayState.Unauthorized ? null : item.ParticipantBlockedReason,
                    SafeNextAction = participantEnrichment.SuppressReviewActions ? "none" : item.SafeNextAction,
                    RedactionState = effectiveRedactionState,
                }
                : item;

        if (aiSummaryEnrichment is not null)
        {
            IReadOnlySet<string> suppressed = aiSummaryEnrichment.SuppressedSourceIds;
            bool hasSuppressed = suppressed.Count > 0;
            bool sourceConversationSuppressed = hasSuppressed &&
                !string.IsNullOrWhiteSpace(effectiveItem.SourceConversationId) &&
                suppressed.Contains(effectiveItem.SourceConversationId);
            string safeSourceConversationId = sourceConversationSuppressed
                ? effectiveItem.AiProposalId ?? effectiveItem.AiOperationId ?? effectiveItem.ItemId
                : effectiveItem.SourceConversationId;
            bool contextPackageSuppressed = aiSummaryEnrichment.ContextPackageId is null &&
                !string.IsNullOrWhiteSpace(effectiveItem.AiContextPackageId);

            effectiveItem = effectiveItem with
            {
                SourceConversationId = safeSourceConversationId,
                SourceThreadId = hasSuppressed &&
                    !string.IsNullOrWhiteSpace(effectiveItem.SourceThreadId) &&
                    suppressed.Contains(effectiveItem.SourceThreadId)
                    ? null
                    : effectiveItem.SourceThreadId,
                AiAuthorizedContextReferences = hasSuppressed
                    ? effectiveItem.AiAuthorizedContextReferences?.Where(reference => !suppressed.Contains(reference)).ToArray()
                    : effectiveItem.AiAuthorizedContextReferences,
                EvidenceReferenceSummary = hasSuppressed
                    ? effectiveItem.EvidenceReferenceSummary?.Where(reference => !suppressed.Contains(reference)).ToArray()
                    : effectiveItem.EvidenceReferenceSummary,
                ApprovalEvidenceReferences = hasSuppressed
                    ? effectiveItem.ApprovalEvidenceReferences?.Where(reference => !suppressed.Contains(reference)).ToArray()
                    : effectiveItem.ApprovalEvidenceReferences,
                AiSourceFragments = hasSuppressed
                    ? effectiveItem.AiSourceFragments?.Where(fragment => !suppressed.Contains(fragment.SourceEvidenceId)).ToArray()
                    : effectiveItem.AiSourceFragments,
                AiSourceConversationItemId = hasSuppressed &&
                    !string.IsNullOrWhiteSpace(effectiveItem.AiSourceConversationItemId) &&
                    suppressed.Contains(effectiveItem.AiSourceConversationItemId)
                    ? null
                    : effectiveItem.AiSourceConversationItemId,
                AiSourceMessageId = hasSuppressed &&
                    !string.IsNullOrWhiteSpace(effectiveItem.AiSourceMessageId) &&
                    suppressed.Contains(effectiveItem.AiSourceMessageId)
                    ? null
                    : effectiveItem.AiSourceMessageId,
                AiContextPackageId = aiSummaryEnrichment.ContextPackageId,
                AiContextPackageVersion = aiSummaryEnrichment.ContextPackageVersion,
                AiContextRedactionState = contextPackageSuppressed ? "redacted" : effectiveItem.AiContextRedactionState,
                AiGeneratedSummaryRedactionState = aiSummaryEnrichment.WithholdGeneratedFields
                    ? "redacted"
                    : effectiveItem.AiGeneratedSummaryRedactionState,
                AiGeneratedContentVisibility = aiSummaryEnrichment.WithholdGeneratedFields
                    ? "redacted"
                    : effectiveItem.AiGeneratedContentVisibility,
            };
        }

        string? participantSourceRole = effectiveItem.Kind == ProjectConversationItemKind.Participant
            ? (participantEnrichment?.SuppressSourceRole == true ? "redacted" : effectiveItem.ParticipantSourceRole)
            : null;
        string? participantResolutionVersion = effectiveItem.Kind == ProjectConversationItemKind.Participant
            ? effectiveItem.ParticipantResolutionVersion
            : null;
        string? participantOrigin = ResolveAttributionOrigin(effectiveItem);
        string? participantAuthorityPosture = participantEnrichment?.AuthorityPosture ?? ResolveDefaultAuthorityPosture(effectiveItem);
        string? participantAuthorityUnavailableReason = participantEnrichment?.AuthorityUnavailableReason ?? ResolveDefaultAuthorityUnavailableReason(effectiveItem);

        return new ProjectConversationItem(
            effectiveItem.ItemId,
            effectiveItem.Kind,
            effectiveItem.ActorKind,
            effectiveItem.ActorLabel,
            effectiveItem.OccurredAt,
            effectiveItem.LifecycleState,
            effectiveItem.ThresholdBand,
            effectiveItem.ConfidenceScore,
            effectiveItem.AssociationId,
            effectiveItem.SourceMailboxId,
            effectiveItem.SourceProviderMessageId,
            effectiveItem.InternetMessageId,
            effectiveItem.SourceConversationId,
            effectiveItem.SourceThreadId,
            effectiveItem.SourceReceivedAtUtc,
            effectiveItem.SourceSentAtUtc,
            effectiveItem.SourceCreatedAtUtc,
            effectiveItem.SourceTimezone,
            effectiveItem.SourceProvenanceDisplayToken,
            effectiveItem.SourceProvenance,
            effectiveItem.RedactionState,
            effectiveItem.RetentionClass,
            effectiveItem.SchemaVersion,
            effectiveItem.SourceVersion,
            effectiveItem.CorrelationId,
            effectiveItem.ProjectId,
            effectiveItem.ProjectDisplayName,
            effectiveItem.DecisionLabel,
            effectiveItem.SafeNextAction,
            effectiveItem.ParticipantResolutionId,
            effectiveItem.SourceParticipantId,
            effectiveItem.PartyId,
            effectiveItem.ParticipantStatus,
            effectiveItem.ParticipantBlockedReason,
            effectiveItem.ParticipantDisplayKind,
            effectiveItem.ParticipantEvidenceReference,
            effectiveItem.ParticipantEvidenceFingerprint,
            effectiveItem.ParticipantAllowedReviewActions,
            effectiveItem.ParticipantRedactionState,
            effectiveItem.SourceProviderAttachmentId,
            effectiveItem.AttachmentDisplayName,
            effectiveItem.AttachmentContentType,
            effectiveItem.AttachmentSizeInBytes,
            effectiveItem.AttachmentCaptureStatus,
            effectiveItem.AttachmentStorageStatus,
            effectiveItem.AttachmentScanStatus,
            effectiveItem.AttachmentFolderId,
            effectiveItem.AttachmentFileId,
            effectiveItem.AttachmentDuplicateState,
            effectiveItem.AttachmentRetryState,
            effectiveItem.AttachmentAiContextEligibility,
            effectiveItem.AttachmentAllowedActions,
            effectiveItem.AttachmentRedactionState,
            effectiveItem.DecisionKind,
            effectiveItem.DecisionActorId,
            effectiveItem.DecisionActorType,
            effectiveItem.DecidedAtUtc,
            effectiveItem.DecisionNoteRedactionState,
            effectiveItem.SurfaceOrigin,
            effectiveItem.PolicySnapshotVersion,
            effectiveItem.EvidenceReferenceSummary,
            effectiveItem.CorrectionKind,
            effectiveItem.PriorProjectId,
            effectiveItem.CorrectedProjectId,
            effectiveItem.PredecessorAssociationId,
            effectiveItem.SupersedesAssociationId,
            effectiveItem.SupersededByAssociationId,
            effectiveItem.CorrectionRationaleRedactionState,
            effectiveItem.CorrectionActorId,
            effectiveItem.CorrectionActorType,
            effectiveItem.CorrectedAtUtc,
            effectiveItem.DownstreamImpactStatus,
            effectiveItem.CorrectionId,
            effectiveItem.WorkflowInstanceId,
            effectiveItem.RequiredStoreKeys,
            effectiveItem.CompletedStoreKeys,
            effectiveItem.FailedStoreKeys,
            effectiveItem.PropagationProgressNumerator,
            effectiveItem.PropagationProgressDenominator,
            effectiveItem.PropagationStartedAtUtc,
            effectiveItem.PropagationCompletedAtUtc,
            effectiveItem.PropagationEstimatedCompletionAtUtc,
            effectiveItem.PropagationStatus,
            effectiveItem.IsCorrectedContextStale,
            effectiveItem.ResponsibleOwnerRole,
            effectiveItem.ApprovalId,
            effectiveItem.ApprovalEventKind,
            effectiveItem.ApprovalStatus,
            effectiveItem.ApprovalDecisionKind,
            effectiveItem.ApprovalRequesterId,
            effectiveItem.ApprovalRequesterActorType,
            effectiveItem.ApprovalRequestedAtUtc,
            effectiveItem.ApprovalDecisionActorId,
            effectiveItem.ApprovalDecisionActorType,
            effectiveItem.ApprovalDecidedAtUtc,
            effectiveItem.ApprovalOutcomeAtUtc,
            effectiveItem.ApprovalProposalId,
            effectiveItem.ApprovalSourceMessageId,
            effectiveItem.ApprovalSourceConversationItemId,
            effectiveItem.ApprovalCommandName,
            effectiveItem.ApprovalCommandAllowlistVersion,
            effectiveItem.ApprovalRiskClass,
            effectiveItem.ApprovalRiskActionClasses,
            effectiveItem.ApprovalAiRiskClass,
            effectiveItem.ApprovalAiRiskActionClasses,
            effectiveItem.ApprovalAiRiskInputTuple,
            effectiveItem.ApprovalPolicySnapshotId,
            effectiveItem.ApprovalPolicySnapshotVisibility,
            effectiveItem.ApprovalEvidenceReferences,
            effectiveItem.ApprovalEvidenceFreshnessStates,
            effectiveItem.ApprovalAffectedResourceReferences,
            effectiveItem.ApprovalRecipientReferences,
            effectiveItem.ApprovalSenderAuthorityClass,
            effectiveItem.ApprovalExpectedPostStateRedactionState,
            effectiveItem.ApprovalActionSummaryRedactionState,
            effectiveItem.ApprovalDecisionRationaleRedactionState,
            effectiveItem.ApprovalAuthorityResult,
            effectiveItem.ApprovalDisabledReason,
            effectiveItem.ApprovalAuditOperationId,
            effectiveItem.ApprovalAuditStatus,
            effectiveItem.ApprovalCommandOutcomeStatus,
            effectiveItem.ApprovalProjectedOutcomeItemId,
            effectiveItem.ApprovalFailureCode,
            effectiveItem.ApprovalRetryability,
            effectiveItem.SupersedesApprovalId,
            effectiveItem.SupersededByApprovalId,
            effectiveItem.FailureStateKind,
            effectiveItem.FailureStatus,
            effectiveItem.MessageCatalogCode,
            effectiveItem.MessageCatalogVersion,
            effectiveItem.MessageDetailVisibility,
            effectiveItem.FailureCategory,
            effectiveItem.FailureScope,
            effectiveItem.FailureReasonCode,
            effectiveItem.BlockedReason,
            effectiveItem.Retryable,
            effectiveItem.RetryCount,
            effectiveItem.MaxRetryCount,
            effectiveItem.NextRetryAtUtc,
            effectiveItem.LastRetryAtUtc,
            effectiveItem.RetryOperationId,
            effectiveItem.SupersedesWorkflowInstanceId,
            effectiveItem.SupersededByWorkflowInstanceId,
            effectiveItem.TaskId,
            effectiveItem.OperationId,
            effectiveItem.AuditOperationId,
            effectiveItem.AuditStatus,
            effectiveItem.ClientAction,
            effectiveItem.DuplicateSafetyState,
            effectiveItem.DuplicateSuppressionId,
            effectiveItem.DependencyName,
            effectiveItem.DegradedUntilUtc,
            effectiveItem.EscalationTargetRole,
            effectiveItem.ReprocessCreatedWorkflowInstanceId,
            effectiveItem.AiOutcomeKind,
            effectiveItem.AiOutcomeStatus,
            effectiveItem.AiActorId,
            effectiveItem.AiActorType,
            effectiveItem.AiProposalId,
            effectiveItem.AiRequestId,
            effectiveItem.AiRequesterId,
            effectiveItem.AiSourceConversationItemId,
            effectiveItem.AiSourceMessageId,
            effectiveItem.AiOperationId,
            effectiveItem.AiCorrelationId,
            effectiveItem.AiRiskClass,
            effectiveItem.AiRiskActionClasses,
            effectiveItem.AiPolicyReasonCode,
            effectiveItem.AiClassifierVersion,
            effectiveItem.AiRiskInputTuple,
            effectiveItem.AiRequesterAuthorityClass,
            effectiveItem.AiIndeterminateReason,
            effectiveItem.AiPolicySnapshotId,
            effectiveItem.AiPolicySnapshotVisibility,
            effectiveItem.AiContextPackageId,
            effectiveItem.AiContextPackageVersion,
            effectiveItem.AiContextRedactionState,
            aiSummaryEnrichment is { SuppressedSourceIds.Count: > 0 }
                ? effectiveItem.AiAuthorizedContextReferences?.Where(reference => !aiSummaryEnrichment.SuppressedSourceIds.Contains(reference)).ToArray()
                : effectiveItem.AiAuthorizedContextReferences,
            effectiveItem.AiExcludedContextReasons,
            aiSummaryEnrichment is { WithholdGeneratedFields: true }
                ? "redacted"
                : effectiveItem.AiGeneratedSummaryRedactionState,
            aiSummaryEnrichment is { WithholdGeneratedFields: true }
                ? "redacted"
                : effectiveItem.AiGeneratedContentVisibility,
            effectiveItem.AiCommandName,
            effectiveItem.AiCommandAllowlistVersion,
            effectiveItem.AiApprovalId,
            effectiveItem.AiApprovalStatus,
            effectiveItem.AiExecutionStatus,
            effectiveItem.AiExecutionOutcomeCode,
            effectiveItem.AiAuditOperationId,
            effectiveItem.AiAuditStatus,
            effectiveItem.AiFailureCode,
            effectiveItem.AiRetryability,
            effectiveItem.AiSafeNextAction,
            effectiveItem.SupersedesAiOutcomeId,
            effectiveItem.SupersededByAiOutcomeId,
            effectiveItem.BuildAiResponseProgress(),
            effectiveItem.BuildStatusSummary(),
            BuildContractClassification(effectiveItem, intentEnrichment, suppressEmailSensitiveMetadata),
            BuildContractDetectedIntent(effectiveItem, intentEnrichment, suppressEmailSensitiveMetadata),
            effectiveItem.BuildAiSummaryProvenance(aiSummaryEnrichment),
            ConversationWorkflowHistory.Visible(effectiveItem)
                ? FilterSuppressedReviewHistory(history ?? effectiveItem.BuildReviewHistory(), aiSummaryEnrichment) : [],
            effectiveItem.Authenticity,
            effectiveItem.DelegatedSender,
            effectiveItem.ExternalSender)
        {
            SourceIntakeId = !suppressEmailSensitiveMetadata &&
                string.Equals(effectiveItem.SourceProvenance, AssociationCandidateView.MailboxSourceProvenance, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(effectiveItem.IntakeId)
                    ? effectiveItem.IntakeId
                    : null,
            SourceEmailVersion = effectiveItem.SourceEmailVersion,
            SourceCapturedAtUtc = effectiveItem.SourceCapturedAtUtc,
            SourceContentState = emailEnrichment?.ContentState,
            SourceEvidenceFreshness = emailEnrichment?.Freshness,
            SourceEvidenceObservedAtUtc = emailEnrichment?.ObservedAtUtc,
            EmailSenderDisplay = suppressEmailSensitiveMetadata ? null : emailEnrichment?.SenderDisplay,
            EmailRecipients = suppressEmailSensitiveMetadata ? null : emailEnrichment?.Recipients,
            EmailSubjectContext = suppressEmailSensitiveMetadata ? null : emailEnrichment?.SubjectContext,
            EmailBodyContext = suppressEmailSensitiveMetadata ? null : emailEnrichment?.BodyContext,
            EmailContentMediaType = suppressEmailSensitiveMetadata
                ? null
                : emailEnrichment?.ContentMediaType ?? EmailContentSanitizer.SanitizeMediaType(effectiveItem.SourceContentMediaType),
            ParticipantSourceRole = participantSourceRole,
            ParticipantResolutionVersion = participantResolutionVersion,
            ParticipantOrigin = participantOrigin,
            ParticipantDisplayState = participantEnrichment?.DisplayState,
            ParticipantDisplayFreshness = participantEnrichment?.Freshness,
            ParticipantDisplayObservedAtUtc = participantEnrichment?.ObservedAtUtc,
            ParticipantAuthorityPosture = participantAuthorityPosture,
            ParticipantAuthorityUnavailableReason = participantAuthorityUnavailableReason,
            ParticipantFieldRedactions = participantEnrichment?.FieldRedactions,
        };
    }

    private static IReadOnlyList<ProjectConversationReviewHistoryEntry> FilterSuppressedReviewHistory(
        IReadOnlyList<ProjectConversationReviewHistoryEntry> entries,
        AiSummaryReadEnrichment? aiSummaryEnrichment)
    {
        if (aiSummaryEnrichment is not { SuppressedSourceIds.Count: > 0 } || entries.Count == 0)
        {
            return entries;
        }

        return entries
            .Select(entry => entry.EvidenceReferences is { Count: > 0 }
                ? entry with
                {
                    EvidenceReferences = entry.EvidenceReferences
                        .Where(reference => !aiSummaryEnrichment.SuppressedSourceIds.Contains(reference))
                        .ToArray(),
                }
                : entry)
            .ToArray();
    }

    private static ProjectConversationItemClassification BuildContractClassification(
        ProjectConversationItemView item,
        TaskIntentClassificationEnrichment? enrichment,
        bool suppressEmailSensitiveMetadata)
    {
        if (enrichment is null)
        {
            return item.BuildClassification();
        }

        bool isRestricted = suppressEmailSensitiveMetadata || enrichment.EvaluationState == TaskIntentEvaluationState.Redacted;
        TaskIntentEvaluationState state = isRestricted ? TaskIntentEvaluationState.Redacted : enrichment.EvaluationState;
        TaskIntentCategory? category = state == TaskIntentEvaluationState.Classified ? enrichment.Category : null;
        bool isActionable = category is TaskIntentCategory.RequestInformation
            or TaskIntentCategory.RequestAction
            or TaskIntentCategory.RequestDecision;
        string[] evidenceIds = isRestricted || enrichment.EvidenceOffsets is null
            ? []
            : enrichment.EvidenceOffsets
                .Select(static offset => offset.EvidenceReference)
                .Where(static reference => !string.IsNullOrWhiteSpace(reference))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();

        return new ProjectConversationItemClassification(
            isActionable ? ProjectConversationClassificationKind.Actionable : ProjectConversationClassificationKind.Informational,
            enrichment.DetectorVersion,
            isRestricted ? 0.0 : enrichment.ConfidenceScore,
            enrichment.MessageCode,
            evidenceIds,
            isRestricted ? "redacted" : enrichment.RedactionState)
        {
            IntentCategory = category,
            EvaluationState = state,
            DetectorVersion = enrichment.DetectorVersion,
            DetectorArtifactId = enrichment.DetectorArtifactId,
            EvaluatedAtUtc = enrichment.EvaluatedAtUtc,
            SourceMessageId = isRestricted ? null : enrichment.SourceMessageId,
            SourceMessageVersion = enrichment.SourceMessageVersion,
            EvidenceVersion = enrichment.EvidenceVersion,
            SourceProvenance = enrichment.SourceProvenance,
            RetentionClass = enrichment.RetentionClass,
            CorrelationId = enrichment.CorrelationId,
            EvidenceOffsets = isRestricted ? null : enrichment.EvidenceOffsets,
            SafeGuidanceCode = isRestricted
                ? Governance.IntentDetection.TaskIntentSafeGuidanceCodes.RedactedSourceRestricted
                : enrichment.SafeGuidanceCode,
        };
    }

    private static ProjectConversationDetectedIntent? BuildContractDetectedIntent(
        ProjectConversationItemView item,
        TaskIntentClassificationEnrichment? enrichment,
        bool suppressEmailSensitiveMetadata)
    {
        if (enrichment is null)
        {
            return item.BuildDetectedIntent();
        }

        if (suppressEmailSensitiveMetadata || enrichment.EvaluationState == TaskIntentEvaluationState.Redacted)
        {
            return null;
        }

        if (item.CapturedTaskIntent is not null)
        {
            return item.BuildDetectedIntent();
        }

        if (enrichment.SuppressDetectedIntent ||
            enrichment.EvaluationState != TaskIntentEvaluationState.Classified ||
            enrichment.Category is null or TaskIntentCategory.Informational)
        {
            return null;
        }

        ProjectConversationDetectedActionKind actionKind = enrichment.Category.Value switch
        {
            TaskIntentCategory.RequestDecision => ProjectConversationDetectedActionKind.RequestDecision,
            TaskIntentCategory.RequestInformation => ProjectConversationDetectedActionKind.RequestInformation,
            TaskIntentCategory.RequestAction => ProjectConversationDetectedActionKind.RequestAction,
            _ => ProjectConversationDetectedActionKind.InformOnly,
        };
        string[] evidenceIds = enrichment.EvidenceOffsets is null
            ? []
            : enrichment.EvidenceOffsets
                .Select(static offset => offset.EvidenceReference)
                .Where(static reference => !string.IsNullOrWhiteSpace(reference))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
        string actionToken = actionKind switch
        {
            ProjectConversationDetectedActionKind.RequestDecision => "request-decision",
            ProjectConversationDetectedActionKind.RequestInformation => "request-information",
            ProjectConversationDetectedActionKind.RequestAction => "request-action",
            _ => "inform-only",
        };
        return new ProjectConversationDetectedIntent(
            $"intent:{actionToken}",
            actionKind,
            evidenceIds,
            "review-intent-evidence",
            enrichment.MessageCode,
            enrichment.RedactionState);
    }

    private static string? ResolveAttributionOrigin(ProjectConversationItemView item)
    {
        if (!string.IsNullOrWhiteSpace(item.ParticipantOrigin))
        {
            return item.ParticipantOrigin;
        }

        if (!string.IsNullOrWhiteSpace(item.SurfaceOrigin))
        {
            return item.SurfaceOrigin;
        }

        return item.ActorKind switch
        {
            ProjectConversationActorKind.Mailbox or ProjectConversationActorKind.MailboxAttachment => "mailbox",
            ProjectConversationActorKind.Cli => "cli",
            ProjectConversationActorKind.Mcp => "mcp",
            ProjectConversationActorKind.UiApi => "ui",
            ProjectConversationActorKind.ServiceClient => "service",
            ProjectConversationActorKind.BackgroundWorker => "worker",
            ProjectConversationActorKind.SystemProcess
                or ProjectConversationActorKind.SystemDecision
                or ProjectConversationActorKind.ApprovalSystem
                or ProjectConversationActorKind.SystemStatus => "system",
            ProjectConversationActorKind.AiActor => "ai",
            _ => string.Equals(item.SourceProvenance, AssociationCandidateView.MailboxSourceProvenance, StringComparison.Ordinal)
                ? "mailbox"
                : null,
        };
    }

    private static string? ResolveDefaultAuthorityPosture(ProjectConversationItemView item)
    {
        if (item.Kind == ProjectConversationItemKind.Participant)
        {
            if (item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.RestrictedParticipant)
            {
                return "restricted-no-authority";
            }

            if (item.ParticipantStatus != ParticipantResolutionStatus.Resolved ||
                item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.UnresolvedParticipant)
            {
                return "unresolved-no-authority";
            }

            if (item.IsCorrectedContextStale == true ||
                item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed)
            {
                return "stale-no-authority";
            }

            return item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.ExternalParticipant
                ? "non-authoritative-external"
                : "resolved-party";
        }

        if (item.ExternalSender?.ExternalSender == true ||
            item.ActorKind is ProjectConversationActorKind.ExternalParticipant)
        {
            return "non-authoritative-external";
        }

        return item.ActorKind switch
        {
            ProjectConversationActorKind.ServiceClient => "non-authoritative-service",
            ProjectConversationActorKind.AiActor => "non-authoritative-ai",
            ProjectConversationActorKind.UnresolvedParticipant => "unresolved-no-authority",
            ProjectConversationActorKind.RestrictedParticipant => "restricted-no-authority",
            _ => null,
        };
    }

    private static string? ResolveDefaultAuthorityUnavailableReason(ProjectConversationItemView item)
    {
        if (item.Kind == ProjectConversationItemKind.Participant)
        {
            if (item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.RestrictedParticipant)
            {
                return "participant-unauthorized";
            }

            if (item.ParticipantStatus == ParticipantResolutionStatus.Quarantined)
            {
                return "participant-quarantined";
            }

            if (item.ParticipantStatus == ParticipantResolutionStatus.Rejected)
            {
                return "participant-rejected";
            }

            if (item.ParticipantStatus != ParticipantResolutionStatus.Resolved ||
                item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.UnresolvedParticipant)
            {
                return "unresolved-participant";
            }

            if (item.IsCorrectedContextStale == true ||
                item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed)
            {
                return "stale-participant-display";
            }

            if (item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.ExternalParticipant)
            {
                return "non-authoritative-actor";
            }

            return null;
        }

        return item.ActorKind is ProjectConversationActorKind.ServiceClient
            or ProjectConversationActorKind.AiActor
            or ProjectConversationActorKind.ExternalParticipant
            || item.ExternalSender?.ExternalSender == true
            ? "non-authoritative-actor"
            : null;
    }

    private static IReadOnlyList<AssociationReasonCode> BuildAssociationReasonCodes(AssociationCandidateView view)
    {
        return (view.ReasonCodes ?? [])
            .Concat(view.Candidates.SelectMany(static candidate => candidate.ReasonCodes))
            .Concat(view.Exclusions.Select(static exclusion => exclusion.ReasonCode))
            .Where(static reason => Enum.IsDefined(reason))
            .DefaultIfEmpty(AssociationReasonCode.NoAuthorizedCandidate)
            .Distinct()
            .ToArray();
    }

    private static IReadOnlyList<AssociationEvidenceReference> BuildAssociationEvidenceRefs(
        AssociationCandidateView view,
        DateTimeOffset? nowUtc = null)
    {
        Dictionary<string, AssociationConfidenceInput> confidenceByReference = view.Candidates
            .SelectMany(static candidate => candidate.ConfidenceInputs)
            .GroupBy(static input => input.EvidenceReference, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);

        AssociationEvidenceReference[] candidateRefs = view.Candidates
            .SelectMany(static candidate => candidate.EvidenceRefs)
            .Select(reference => EnrichAssociationEvidence(reference, confidenceByReference, view.DetectedAt, nowUtc))
            .ToArray();
        AssociationEvidenceReference[] exclusionRefs = view.Exclusions
            .Select(static exclusion => new AssociationEvidenceReference(
                exclusion.EvidenceReference,
                exclusion.EvidenceFingerprint,
                exclusion.State.ToString(),
                VisibilityState: "redacted",
                RedactionState: "redacted",
                FreshnessState: exclusion.State is AssociationExclusionState.Stale ? "stale" : "unavailable"))
            .ToArray();

        return candidateRefs
            .Concat(exclusionRefs)
            .GroupBy(static evidence => evidence.EvidenceReference, StringComparer.Ordinal)
            .Select(static group => group.First())
            .ToArray();
    }

    private static AssociationEvidenceReference EnrichAssociationEvidence(
        AssociationEvidenceReference reference,
        IReadOnlyDictionary<string, AssociationConfidenceInput> confidenceByReference,
        DateTimeOffset detectedAt,
        DateTimeOffset? nowUtc)
    {
        string visibility = reference.VisibilityState ?? "available";
        string redaction = reference.RedactionState ?? "metadata_only";
        string freshness = reference.FreshnessState ?? "fresh";
        if (nowUtc is { } now && reference.ExpiresAtUtc is { } expiresAt && expiresAt <= now)
        {
            freshness = "expired";
        }

        DateTimeOffset? observedAt = reference.ObservedAtUtc ??
            (!string.Equals(visibility, "redacted", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(redaction, "redacted", StringComparison.OrdinalIgnoreCase) &&
             detectedAt != default
                ? detectedAt
                : null);

        if (!confidenceByReference.TryGetValue(reference.EvidenceReference, out AssociationConfidenceInput? input))
        {
            return reference with
            {
                MatchedValueDisplayToken = reference.MatchedValueDisplayToken ?? SafeEvidenceDisplayToken(reference.EvidenceReference),
                VisibilityState = visibility,
                RedactionState = redaction,
                FreshnessState = freshness,
                ObservedAtUtc = observedAt,
            };
        }

        return reference with
        {
            SignalClass = reference.SignalClass ?? SignalClassWireValue(input.SignalClass),
            MatchedValueDisplayToken = reference.MatchedValueDisplayToken ?? SafeEvidenceDisplayToken(reference.EvidenceReference),
            VisibilityState = visibility,
            RedactionState = redaction,
            FreshnessState = freshness,
            ConfidenceContribution = reference.ConfidenceContribution ?? input.Weight,
            ObservedAtUtc = observedAt,
        };
    }

    private static string? SupersedingCorrectionLinkFor(AssociationCandidateView view)
        => string.IsNullOrWhiteSpace(view.SupersededByAssociationId)
            ? null
            : $"association:{view.SupersededByAssociationId}";

    private static string SafeEvidenceDisplayToken(string evidenceReference)
    {
        int separator = evidenceReference.IndexOf(':', StringComparison.Ordinal);
        return separator <= 0 ? "evidence-reference" : $"{evidenceReference[..separator]}:metadata";
    }

    private static string SignalClassWireValue(AssociationSignalClass signalClass)
        => signalClass switch
        {
            AssociationSignalClass.ExplicitProjectIdentifier => "explicit-project-identifier",
            AssociationSignalClass.MailboxRoutingRule => "mailbox-routing-rule",
            AssociationSignalClass.ConversationThreadIdentifier => "conversation-thread-identifier",
            AssociationSignalClass.HumanSelection => "human-selection",
            AssociationSignalClass.Correction => "correction",
            _ => signalClass.ToString(),
        };

    private static string[] BuildAssociationDisabledReasons(
        AssociationCandidateView view,
        IReadOnlyList<AssociationEvidenceReference> evidenceRefs)
    {
        List<string> reasons = [];

        if (evidenceRefs.Any(static evidence => string.Equals(evidence.FreshnessState, "expired", StringComparison.OrdinalIgnoreCase)))
        {
            reasons.Add("evidence-expired");
        }

        if (view.Candidates.Count == 0 && !view.CanProject)
        {
            reasons.Add("candidate-required");
        }

        if (view.LifecycleState is LifecycleState.Rejected or LifecycleState.Failed or LifecycleState.Skipped)
        {
            reasons.Add("terminal-state");
        }

        if (view.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
            string.Equals(view.PropagationStatus, Association.CorrectionPropagationStatuses.Pending, StringComparison.Ordinal) ||
            string.Equals(view.PropagationStatus, Association.CorrectionPropagationStatuses.Correcting, StringComparison.Ordinal) ||
            view.IsCorrectedContextStale)
        {
            reasons.Add("projection-pending");
            reasons.Add("corrected-context-stale");
        }

        if (view.LifecycleState is LifecycleState.CorrectionDelayed ||
            string.Equals(view.PropagationStatus, "delayed", StringComparison.Ordinal))
        {
            reasons.Add("correction-delayed");
        }

        if (view.Exclusions.Any(static exclusion => exclusion.State is AssociationExclusionState.Unauthorized))
        {
            reasons.Add("not-authorized");
        }

        return reasons.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static string[] BuildAssociationNextActionCodes(AssociationCandidateView view)
        => view switch
        {
            { LifecycleState: LifecycleState.Correcting } => [ChatBotMessageCodes.AssociationCorrectionPropagationPending],
            { LifecycleState: LifecycleState.CorrectionDelayed } => [ChatBotMessageCodes.AssociationCorrectionPropagationDelayed],
            { LifecycleState: LifecycleState.Associated } => [ChatBotMessageCodes.AssociationDecisionAccepted],
            { LifecycleState: LifecycleState.Rejected } => [ChatBotMessageCodes.AssociationDecisionRejected],
            { LifecycleState: LifecycleState.Deferred } => [ChatBotMessageCodes.AssociationDecisionDeferred],
            { LifecycleState: LifecycleState.Skipped, DecisionEnvelopeId: not null } => [ChatBotMessageCodes.AssociationDecisionAccepted],
            { LifecycleState: LifecycleState.NeedsReview, DecisionEnvelopeId: not null } => [ChatBotMessageCodes.AssociationDecisionNeedsReview],
            { LifecycleState: LifecycleState.Failed or LifecycleState.Skipped } => [ChatBotMessageCodes.AssociationScorerFailedClosed],
            { LifecycleState: LifecycleState.Corrected, DownstreamImpactStatus: "complete", IsCorrectedContextStale: false } =>
                [ChatBotMessageCodes.AssociationCorrectionPropagationComplete],
            { Candidates.Count: 0 } => [ChatBotMessageCodes.AssociationContextUnavailable],
            { Exclusions.Count: > 0 } => [ChatBotMessageCodes.AssociationCandidateSuppressed],
            { DownstreamImpactStatus: "complete" } => [ChatBotMessageCodes.AssociationCorrectionPropagationComplete],
            _ => [ChatBotMessageCodes.AssociationAmbiguousRouted],
        };
}
