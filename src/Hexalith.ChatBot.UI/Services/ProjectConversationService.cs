using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.ChatBot.UI.State.ProjectConversation;
using DecideAiActionApprovalCommand = Hexalith.ChatBot.Contracts.Commands.DecideAiActionApproval;
using CancelAiResponseGenerationCommand = Hexalith.ChatBot.Contracts.Commands.CancelAiResponseGeneration;
using RecordProjectConversationMessageCommand = Hexalith.ChatBot.Contracts.Commands.RecordProjectConversationMessage;
using ProposeAIActionCommand = Hexalith.ChatBot.Contracts.Commands.ProposeAIAction;
using AiActionRiskActionClass = Hexalith.ChatBot.Contracts.Enums.AiActionRiskActionClass;
using AiActionRiskClass = Hexalith.ChatBot.Contracts.Enums.AiActionRiskClass;
using AiActionRiskInputTuple = Hexalith.ChatBot.Contracts.Queries.AiActionRiskInputTuple;
using AiActionRiskClassificationRecord = Hexalith.ChatBot.Contracts.Queries.AiActionRiskClassificationRecord;
using ContractApprovalDecisionKind = Hexalith.ChatBot.Contracts.Enums.ApprovalDecisionKind;
using ContractSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;

namespace Hexalith.ChatBot.UI.Services;

/// <summary>
/// UI-owned S1 project conversation read service. Reads only through <see cref="IChatBotClient"/>.
/// </summary>
public sealed class ProjectConversationService(IChatBotClient client)
{
    private const string AppendConversationMessageCommandName = "Project.AppendConversationMessage";

    private readonly IChatBotClient _client = client ?? throw new ArgumentNullException(nameof(client));

    public static string UserMessageProjectionIdentity(string correlationId)
        => $"ui-message:{SubmissionToken(correlationId)}";

    public static string AskAiProjectionIdentity(string correlationId)
        => $"composer-ai:{SubmissionToken(correlationId)}";

    public async Task<ProjectConversationModel> GetProjectConversationAsync(
        string projectId,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        ProjectConversationResponse response = await _client
            .GetProjectConversationAsync(projectId, cursor, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new ProjectConversationModel(
            response.ProjectId,
            string.IsNullOrWhiteSpace(response.ProjectDisplayName) ? response.ProjectId : response.ProjectDisplayName,
            response.TenantContext,
            EnumName(response.Status),
            EnumName(response.ConversationState),
            response.Items.Where(static item => item.Kind is not (ProjectConversationItemKind.SystemDecision or
                ProjectConversationItemKind.ApprovalEvent or ProjectConversationItemKind.FailureState or ProjectConversationItemKind.AiOutcome)
                || item.RedactionState == ProjectConversationItemRedactionState.Metadata_only).Select(MapItem).ToArray(),
            response.Page.NextCursor,
            response.Page.HasMore,
            response.Page.PageSize,
            EnumName(response.SourceProvenance),
            EnumName(response.RedactionState),
            EnumName(response.RetentionClass),
            EnumName(response.SchemaVersion),
            response.CorrelationId,
            string.IsNullOrWhiteSpace(response.SafeNextAction) ? "none" : response.SafeNextAction)
        {
            AuthoritativeCoverage = (response.Page.AuthoritativeCoverage ?? [])
                .Select(static coverage => new ProjectConversationStreamCoverageModel(
                    coverage.StateOwnerAggregateId,
                    coverage.FirstSourceVersion,
                    coverage.LastSourceVersion,
                    coverage.IsContiguous,
                    coverage.CoversAllKnownEvents))
                .ToArray(),
            IsAllCoveringEmpty = response.Page.IsAllCoveringEmpty ?? false,
        };
    }

    public async Task<ProjectAssociationWhyPanelModel> GetAssociationWhyPanelAsync(
        string projectId,
        string associationId,
        CancellationToken cancellationToken = default)
    {
        AssociationRoutingStatus status = await _client
            .GetProjectAssociationExplanationAsync(projectId, associationId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // Confirmation clears the comparison set. Only the current candidate's retained
        // confidence inputs may explain that Project's decision.
        IEnumerable<AssociationLearnedSignalProvenance>? learned = status.LearnedSignalEvaluations;
        if (status.CurrentProjectId is { } current)
        {
            learned = current != projectId ? [] : status.LearnedSignalEvaluations is { Count: > 0 } evaluations
                ? evaluations.Where(signal => signal?.TargetProjectId is null || signal.TargetProjectId == current)
                : status.Candidates?.Where(candidate => candidate?.ProjectId == current)
                    .SelectMany(candidate => candidate.ConfidenceInputs ?? [])
                    .Select(input => input?.LearnedProvenance)
                    .OfType<AssociationLearnedSignalProvenance>()
                    .Where(signal => signal.TargetProjectId == current);
        }

        IReadOnlyList<AssociationLearnedSignalModel> mappedLearned = AssociationReviewService.MapLearnedSignals(learned);
        bool? correctionInfluenceParticipated = status.CorrectionInfluenceParticipated;
        if (correctionInfluenceParticipated == false)
        {
            mappedLearned = [];
        }

        return new ProjectAssociationWhyPanelModel(
            projectId,
            status.AssociationId,
            status.IntakeId,
            status.SourceMailboxId,
            status.SourceConversationId,
            status.SourceThreadId,
            WireToken(status.LifecycleState),
            WireToken(status.Outcome),
            WireToken(status.ThresholdBand),
            status.ConfidenceScore,
            status.ThresholdPolicyVersion,
            status.KernelVersion,
            status.DecidedAt ?? status.CorrectedAt ?? status.DetectedAt,
            status.DecisionActorId ?? status.CorrectionActorId,
            status.DecisionActorType ?? status.CorrectionActorType,
            WireToken(status.SourceProvenance),
            WireToken(status.RedactionState),
            status.SchemaVersion,
            status.SourceVersion,
            status.CorrelationId,
            status.ReasonCodes.Select(WireToken).ToArray(),
            status.EvidenceRefs.Select(MapWhyEvidence).ToArray(),
            status.PriorProjectId,
            status.CorrectedProjectId,
            status.PredecessorAssociationId,
            status.SupersedesAssociationId,
            status.SupersededByAssociationId,
            status.SupersedingCorrectionId,
            status.SupersedingCorrectionLink,
            status.CorrectionPanelAvailable ?? false,
            status.PropagationStatus,
            status.DownstreamImpactStatus,
            status.IsCorrectedContextStale ?? false,
            string.IsNullOrWhiteSpace(status.SafeNextAction) ? "none" : status.SafeNextAction)
        {
            MailboxAssociationContext = MailboxAssociationReviewStatus.FromRouting(status),
            LearnedSignalEvaluations = mappedLearned,
            DecisionKind = WireToken(status.DecisionKind),
            RoutingReason = status.RoutingReason,
            CandidateVisibilityRule = WireToken(status.CandidateVisibilityRule),
            ActiveHighThreshold = status.ActiveHighThreshold,
            RequiredEvidenceClasses = status.RequiredEvidenceClasses?.Select(WireToken).ToArray() ?? [],
            EvidenceConflictFree = status.EvidenceConflictFree,
            ExplanationAiInferenceUsed = status.ExplanationAiInferenceUsed,
            CorrectionInfluenceParticipated = correctionInfluenceParticipated,
            AiContextBlocked = status.AiContextBlocked,
            OriginalDecisionSummary = MapOriginalDecisionSummary(status.OriginalDecisionSummary),
            PermittedRationaleSummary = status.PermittedRationaleSummary,
            DecisionNoteRedactionState = WireToken(status.DecisionNoteRedactionState),
            CorrectionRationaleRedactionState = WireToken(status.CorrectionRationaleRedactionState),
            DecisionEnvelopeId = status.DecisionEnvelopeId,
            SuccessorAssociationId = status.SuccessorAssociationId ?? status.SupersededByAssociationId,
            CorrectionKind = WireToken(status.CorrectionKind),
            CorrectionActorId = status.CorrectionActorId,
            CorrectionActorType = status.CorrectionActorType,
            CorrectedAt = status.CorrectedAt,
            RequiredStoreKeys = status.RequiredStoreKeys?.ToArray() ?? [],
            CompletedStoreKeys = status.CompletedStoreKeys?.ToArray() ?? [],
            FailedStoreKeys = status.FailedStoreKeys?.ToArray() ?? [],
            PropagationProgressNumerator = status.PropagationProgressNumerator,
            PropagationProgressDenominator = status.PropagationProgressDenominator,
            DisabledActionReasonCodes = status.DisabledActionReasonCodes?.ToArray() ?? [],
            CorrectionProgress = AssociationReviewService.MapCorrectionProgress(status),
            CorrectionHistory = AssociationReviewService.MapCorrectionHistory(status),
        };
    }

    public async Task<TaskIntentReviewModel> GetTaskIntentReviewAsync(
        string projectId,
        string taskIntentId,
        CancellationToken cancellationToken = default)
    {
        TaskIntentReview review = await _client
            .GetTaskIntentReviewAsync(projectId, taskIntentId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new TaskIntentReviewModel(
            review.ProjectId,
            review.TaskIntentId,
            review.Available,
            review.ReasonCode,
            review.SourceMessage?.Content,
            review.SourceMessage?.ContentType,
            review.AvailableTransitions
                .Select(static transition => new TaskIntentAvailableTransitionModel(
                    transition.Transition,
                    transition.Label,
                    transition.Enabled,
                    transition.DisabledReasonCode,
                    transition.RequiresPredecessorTaskIntentId ?? false))
                .ToArray(),
            review.AuditHistory
                .Select(static audit => new TaskIntentTransitionAuditSummaryModel(
                    audit.OperationId,
                    audit.Status,
                    audit.ActorId,
                    audit.DecidedAtUtc,
                    audit.ReasonCode,
                    audit.CorrelationId,
                    EnumName(audit.RedactionState)))
                .ToArray(),
            EnumName(review.CurrentState),
            review.SourceVersion,
            review.CorrelationId,
            EnumName(review.RedactionState),
            review.SchemaVersion);
    }

    public Task<CommandSubmissionResponse> SubmitApprovalDecisionAsync(
        ProjectConversationItemModel item,
        ContractApprovalDecisionKind decision,
        string rationaleRedactionState = "metadata_only",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.ProjectId) ||
            string.IsNullOrWhiteSpace(item.ApprovalId) ||
            string.IsNullOrWhiteSpace(item.ApprovalProposalId) ||
            string.IsNullOrWhiteSpace(item.ApprovalSourceMessageId))
        {
            throw new InvalidOperationException("Approval decision metadata is incomplete.");
        }

        string decisionId = $"approval-decision:{item.ApprovalId}:{decision}:{item.SourceVersion}";
        DecideAiActionApprovalCommand command = new(
            item.ProjectId,
            item.ApprovalId,
            item.ApprovalProposalId,
            item.ApprovalSourceMessageId,
            decision,
            item.SourceVersion,
            item.CorrelationId,
            decisionId,
            rationaleRedactionState)
        {
            StateOwnerAggregateId = item.AiResponseProgress?.StateOwnerAggregateId ?? item.SourceConversationId,
        };
        return _client.SubmitAsync(command, item.CorrelationId, origin: ContractSurfaceOrigin.Ui, cancellationToken: cancellationToken);
    }

    public Task<CommandSubmissionResponse> SubmitUserMessageAsync(
        string projectId,
        string text,
        string locale,
        long expectedSourceVersion,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        string fingerprint = TextFingerprint(text);
        RecordProjectConversationMessageCommand command = new(
            projectId,
            UserMessageProjectionIdentity(correlationId),
            fingerprint,
            text.Trim().Length,
            SafeLocale(locale),
            expectedSourceVersion,
            correlationId);
        return _client.SubmitAsync(command, correlationId, origin: ContractSurfaceOrigin.Ui, cancellationToken: cancellationToken);
    }

    public Task<CommandSubmissionResponse> SubmitAskAiAsync(
        string projectId,
        string text,
        string locale,
        long expectedSourceVersion,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        string fingerprint = TextFingerprint(text);
        string submissionToken = SubmissionToken(correlationId);
        string taskIntentId = AskAiProjectionIdentity(correlationId);
        ProposeAIActionCommand command = new(
            projectId,
            taskIntentId,
            $"composer-request:{submissionToken}",
            "ui-requester",
            AppendConversationMessageCommandName,
            "project-conversation",
            // Previously Math.Max(1, ...): a legitimately observed version 0 (an empty project) was rewritten to 1,
            // asserting a version the client never read -- and the sibling SubmitUserMessageAsync path on the same
            // submit button passed the observed value through, so one button carried two concurrency semantics.
            expectedSourceVersion,
            [$"composer:{fingerprint}"],
            [$"project:{projectId}"],
            [],
            null,
            correlationId,
            $"composer-transition:{submissionToken}",
            SourceConversationItemId: $"composer-item:{submissionToken}",
            ProposalInputMetadata: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["composerOrigin"] = "ui",
                ["locale"] = SafeLocale(locale),
                ["textFingerprint"] = fingerprint,
                ["textLength"] = text.Trim().Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            },
            ProposedActionClasses: [AiActionRiskActionClass.ModifiesState],
            EffectSurface: "project-conversation",
            TenantPolicyClassification: "approval-required",
            CommandAllowlistVersion: "ai-action-command-allowlist.m0",
            CommandDefaultRisk: AiActionRiskClass.ApprovalRequired,
            CommandMetadataSupported: true)
        {
            StateOwnerAggregateId = projectId,
        };
        return _client.SubmitAsync(command, correlationId, origin: ContractSurfaceOrigin.Ui, cancellationToken: cancellationToken);
    }

    public Task<CommandSubmissionResponse> SubmitStopAiResponseAsync(
        ProjectConversationAiResponseProgressModel progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (progress.IsTerminal ||
            string.IsNullOrWhiteSpace(progress.ProjectId) ||
            string.IsNullOrWhiteSpace(progress.ConversationId) ||
            string.IsNullOrWhiteSpace(progress.ResponseId) ||
            string.IsNullOrWhiteSpace(progress.GenerationId) ||
            (progress.StartedSourceVersion ?? progress.SourceVersion) <= 0 ||
            string.IsNullOrWhiteSpace(progress.CorrelationId))
        {
            throw new InvalidOperationException("AI response cancellation metadata is incomplete.");
        }

        // Bind the key to the response AND generation it targets. Keyed on correlation id + sequence alone, two
        // different generations that happened to reuse a (CorrelationId, Sequence) pair collapsed onto the same
        // cancellation id, and the aggregate answered the second one with a NoOp the effect reports as success.
        string cancellationId =
            $"ai-response-cancel:{SubmissionToken($"{progress.CorrelationId}:{progress.ResponseId}:{progress.GenerationId}")}:{progress.Sequence}";
        CancelAiResponseGenerationCommand command = new(
            progress.ProjectId,
            progress.StateOwnerAggregateId ?? progress.ConversationId,
            progress.ResponseId,
            progress.GenerationId,
            progress.StartedSourceVersion ?? progress.SourceVersion,
            progress.CorrelationId,
            cancellationId);
        return _client.SubmitAsync(command, progress.CorrelationId, origin: ContractSurfaceOrigin.Ui, cancellationToken: cancellationToken);
    }

    private static ProjectConversationItemModel MapItem(ProjectConversationItem item)
        => new(
            item.ItemId,
            EnumName(item.Kind),
            EnumName(item.ActorKind),
            item.ActorLabel,
            item.OccurredAt,
            EnumName(item.LifecycleState),
            EnumName(item.ThresholdBand),
            item.ConfidenceScore,
            item.AssociationId,
            item.SourceMailboxId,
            item.SourceProviderMessageId,
            item.InternetMessageId,
            item.SourceConversationId,
            item.SourceThreadId,
            item.SourceReceivedAtUtc,
            item.SourceSentAtUtc,
            item.SourceCreatedAtUtc,
            item.SourceTimezone,
            item.SourceProvenanceDisplayToken,
            EnumName(item.SourceProvenance),
            EnumName(item.RedactionState),
            EnumName(item.RetentionClass),
            EnumName(item.SchemaVersion),
            item.SourceVersion,
            item.CorrelationId,
            item.ProjectId,
            item.ProjectDisplayName,
            item.DecisionLabel,
            item.SafeNextAction,
            item.ParticipantResolutionId,
            item.SourceParticipantId,
            item.PartyId,
            EnumName(item.ParticipantStatus),
            EnumName(item.ParticipantBlockedReason),
            EnumName(item.ParticipantDisplayKind),
            item.ParticipantEvidenceReference,
            item.ParticipantEvidenceFingerprint,
            item.ParticipantAllowedReviewActions?.Select(static action => EnumName(action)).ToArray() ?? [],
            EnumName(item.ParticipantRedactionState),
            item.SourceProviderAttachmentId,
            item.AttachmentDisplayName,
            item.AttachmentContentType,
            item.AttachmentSizeInBytes,
            EnumName(item.AttachmentCaptureStatus),
            EnumName(item.AttachmentStorageStatus),
            EnumName(item.AttachmentScanStatus),
            item.AttachmentFolderId,
            item.AttachmentFileId,
            item.AttachmentDuplicateState,
            item.AttachmentRetryState,
            item.AttachmentAiContextEligibility,
            item.AttachmentAllowedActions?.ToArray() ?? [],
            EnumName(item.AttachmentRedactionState),
            WireToken(item.DecisionKind),
            item.DecisionActorId,
            item.DecisionActorType,
            item.DecidedAtUtc,
            WireToken(item.DecisionNoteRedactionState),
            item.SurfaceOrigin,
            item.PolicySnapshotVersion,
            item.EvidenceReferenceSummary?.ToArray() ?? [],
            WireToken(item.CorrectionKind),
            item.PriorProjectId,
            item.CorrectedProjectId,
            item.PredecessorAssociationId,
            item.SupersedesAssociationId,
            item.SupersededByAssociationId,
            WireToken(item.CorrectionRationaleRedactionState),
            item.CorrectionActorId,
            item.CorrectionActorType,
            item.CorrectedAtUtc,
            item.DownstreamImpactStatus,
            item.CorrectionId,
            item.WorkflowInstanceId,
            item.RequiredStoreKeys?.ToArray() ?? [],
            item.CompletedStoreKeys?.ToArray() ?? [],
            item.FailedStoreKeys?.ToArray() ?? [],
            item.PropagationProgressNumerator,
            item.PropagationProgressDenominator,
            item.PropagationStartedAtUtc,
            item.PropagationCompletedAtUtc,
            item.PropagationEstimatedCompletionAtUtc,
            item.PropagationStatus,
            item.IsCorrectedContextStale,
            item.ResponsibleOwnerRole,
            item.ApprovalId,
            WireToken(item.ApprovalEventKind),
            WireToken(item.ApprovalStatus),
            WireToken(item.ApprovalDecisionKind),
            item.ApprovalRequesterId,
            item.ApprovalRequesterActorType,
            item.ApprovalRequestedAtUtc,
            item.ApprovalDecisionActorId,
            item.ApprovalDecisionActorType,
            item.ApprovalDecidedAtUtc,
            item.ApprovalOutcomeAtUtc,
            item.ApprovalProposalId,
            item.ApprovalSourceMessageId,
            item.ApprovalSourceConversationItemId,
            item.ApprovalCommandName,
            item.ApprovalCommandAllowlistVersion,
            WireToken(item.ApprovalRiskClass),
            item.ApprovalRiskActionClasses?.ToArray() ?? [],
            WireToken(item.ApprovalAiRiskClass),
            item.ApprovalAiRiskActionClasses?.ToArray() ?? [],
            item.ApprovalAiRiskInputTuple,
            item.ApprovalPolicySnapshotId,
            WireToken(item.ApprovalPolicySnapshotVisibility),
            item.ApprovalEvidenceReferences?.ToArray() ?? [],
            item.ApprovalEvidenceFreshnessStates?.Select(WireToken).ToArray() ?? [],
            item.ApprovalAffectedResourceReferences?.ToArray() ?? [],
            item.ApprovalRecipientReferences?.ToArray() ?? [],
            item.ApprovalSenderAuthorityClass,
            WireToken(item.ApprovalExpectedPostStateRedactionState),
            WireToken(item.ApprovalActionSummaryRedactionState),
            WireToken(item.ApprovalDecisionRationaleRedactionState),
            item.ApprovalAuthorityResult,
            WireToken(item.ApprovalDisabledReason),
            item.ApprovalAuditOperationId,
            item.ApprovalAuditStatus,
            item.ApprovalCommandOutcomeStatus,
            item.ApprovalProjectedOutcomeItemId,
            item.ApprovalFailureCode,
            item.ApprovalRetryability,
            item.SupersedesApprovalId,
            item.SupersededByApprovalId,
            WireToken(item.FailureStateKind),
            WireToken(item.FailureStatus),
            WireToken(item.MessageCatalogCode),
            WireToken(item.MessageCatalogVersion),
            WireToken(item.MessageDetailVisibility),
            item.FailureCategory,
            item.FailureScope,
            item.FailureReasonCode,
            WireToken(item.BlockedReason),
            item.Retryable,
            item.RetryCount,
            item.MaxRetryCount,
            item.NextRetryAtUtc,
            item.LastRetryAtUtc,
            item.RetryOperationId,
            item.SupersedesWorkflowInstanceId,
            item.SupersededByWorkflowInstanceId,
            item.TaskId,
            item.OperationId,
            item.AuditOperationId,
            item.AuditStatus,
            item.ClientAction,
            item.DuplicateSafetyState,
            item.DuplicateSuppressionId,
            item.DependencyName,
            item.DegradedUntilUtc,
            item.EscalationTargetRole,
            item.ReprocessCreatedWorkflowInstanceId,
            WireToken(item.AiOutcomeKind),
            WireToken(item.AiOutcomeStatus),
            item.AiActorId,
            item.AiActorType,
            item.AiProposalId,
            item.AiRequestId,
            item.AiRequesterId,
            item.AiSourceConversationItemId,
            item.AiSourceMessageId,
            item.AiOperationId,
            item.AiCorrelationId,
            WireToken(item.AiRiskClass),
            item.AiRiskActionClasses?.ToArray() ?? [],
            item.AiPolicyReasonCode,
            item.AiClassifierVersion,
            item.AiRiskInputTuple,
            item.AiRequesterAuthorityClass,
            item.AiIndeterminateReason,
            item.AiPolicySnapshotId,
            item.AiPolicySnapshotVisibility,
            item.AiContextPackageId,
            item.AiContextPackageVersion,
            item.AiContextRedactionState,
            item.AiAuthorizedContextReferences?.ToArray() ?? [],
            item.AiExcludedContextReasons?.ToArray() ?? [],
            item.AiGeneratedSummaryRedactionState,
            item.AiGeneratedContentVisibility,
            item.AiCommandName,
            item.AiCommandAllowlistVersion,
            item.AiApprovalId,
            item.AiApprovalStatus,
            item.AiExecutionStatus,
            item.AiExecutionOutcomeCode,
            item.AiAuditOperationId,
            item.AiAuditStatus,
            item.AiFailureCode,
            item.AiRetryability,
            item.AiSafeNextAction,
            item.SupersedesAiOutcomeId,
            item.SupersededByAiOutcomeId,
            MapAiResponseProgress(item.AiResponseProgress),
            MapStatusSummary(item.StatusSummary),
            MapClassification(item.Classification),
            MapDetectedIntent(item.DetectedIntent),
            MapAiSummaryProvenance(item.AiSummaryProvenance),
            item.ReviewHistory?.Select(MapReviewHistoryEntry).ToArray() ?? [])
        {
            SourceIntakeId = item.SourceIntakeId,
            SourceEmailVersion = item.SourceEmailVersion,
            SourceCapturedAtUtc = item.SourceCapturedAtUtc,
            SourceContentState = WireToken(item.SourceContentState),
            SourceEvidenceFreshness = WireToken(item.SourceEvidenceFreshness),
            SourceEvidenceObservedAtUtc = item.SourceEvidenceObservedAtUtc,
            EmailSenderDisplay = item.EmailSenderDisplay,
            EmailRecipients = item.EmailRecipients?.ToArray() ?? [],
            EmailSubjectContext = item.EmailSubjectContext,
            EmailBodyContext = item.EmailBodyContext,
            EmailContentMediaType = item.EmailContentMediaType,
            IsExternalSender = item.ExternalSender?.ExternalSender == true,
            IsDelegatedSender = item.DelegatedSender is not null,
            ParticipantSourceRole = WireToken(item.ParticipantSourceRole),
            ParticipantResolutionVersion = item.ParticipantResolutionVersion,
            ParticipantOrigin = item.ParticipantOrigin,
            ParticipantDisplayState = WireToken(item.ParticipantDisplayState),
            ParticipantDisplayFreshness = WireToken(item.ParticipantDisplayFreshness),
            ParticipantDisplayObservedAtUtc = item.ParticipantDisplayObservedAtUtc,
            ParticipantAuthorityPosture = WireToken(item.ParticipantAuthorityPosture),
            ParticipantAuthorityUnavailableReason = item.ParticipantAuthorityUnavailableReason,
            ParticipantFieldRedactions = item.ParticipantFieldRedactions?.Select(WireToken).Where(static token => !string.IsNullOrWhiteSpace(token)).Select(static token => token!).ToArray() ?? [],
        };

    private static ProjectConversationItemStatusSummaryModel MapStatusSummary(ProjectConversationItemStatusSummary? summary)
        => new((summary?.Facets ?? [])
            .Select(static facet => new ProjectConversationItemStatusFacetModel(
                WireToken(facet.Domain),
                WireToken(facet.Health),
                facet.SourceState,
                facet.MessageCode,
                facet.SafeNextAction,
                facet.SafeMetadataIds is null
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : new Dictionary<string, string>(facet.SafeMetadataIds, StringComparer.Ordinal),
                facet.NotApplicable ?? false,
                facet.OperationId,
                facet.CompletionStatus,
                facet.ProjectionStatus,
                facet.AuditStatus,
                facet.CorrelationId,
                facet.RetryCount,
                facet.TerminalReasonCode,
                facet.ResponsibleOwnerRole,
                facet.DuplicateSafetyState))
            .ToArray());

    private static ProjectConversationAiResponseProgressModel? MapAiResponseProgress(AiResponseProgress? progress)
        => progress is null
            ? null
            : new ProjectConversationAiResponseProgressModel(
                progress.ProjectId,
                progress.ConversationId,
                progress.ResponseId,
                progress.GenerationId,
                progress.CorrelationId,
                progress.SourceVersion,
                progress.Sequence,
                WireToken(progress.State),
                WireToken(progress.TerminalReason),
                string.IsNullOrWhiteSpace(progress.SafeNextAction) ? "none" : progress.SafeNextAction,
                WireToken(progress.RedactionState),
                WireToken(progress.VisibilityState),
                progress.IsTerminal)
            {
                StateOwnerAggregateId = progress.StateOwnerAggregateId,
                StartedSourceVersion = progress.StartedSourceVersion,
                RecoveryDeadlineUtc = progress.RecoveryDeadlineUtc,
            };

    private static ProjectConversationItemClassificationModel? MapClassification(ProjectConversationItemClassification? classification)
    {
        if (classification is null)
        {
            return null;
        }

        string redactionState = WireToken(classification.RedactionState);
        string? evaluationState = classification.EvaluationState is { } state ? WireToken(state) : null;
        bool suppressExcerpts = string.Equals(redactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(redactionState, "unavailable", StringComparison.OrdinalIgnoreCase) ||
            evaluationState is "redacted" or "source-version-mismatch" or "malformed-offsets" or "detector-failure" or "detector-unavailable" or "provider-unavailable";
        ProjectConversationIntentEvidenceModel[] offsets = suppressExcerpts || classification.EvidenceOffsets is null
            ? []
            : classification.EvidenceOffsets
                .Where(static offset => offset is not null && offset.StartOffset >= 0 && offset.EndOffset > offset.StartOffset)
                .Select(static offset =>
                {
                    string offsetRedaction = WireToken(offset.RedactionState);
                    bool excerptAllowed = string.Equals(offsetRedaction, "permitted", StringComparison.OrdinalIgnoreCase);
                    return new ProjectConversationIntentEvidenceModel(
                        offset.EvidenceReference,
                        offset.StartOffset,
                        offset.EndOffset,
                        offsetRedaction,
                        excerptAllowed ? offset.Excerpt : null);
                })
                .ToArray();

        return new ProjectConversationItemClassificationModel(
            WireToken(classification.Kind),
            classification.KernelVersion,
            classification.ConfidenceScore,
            classification.MessageCode,
            suppressExcerpts ? [] : classification.SourceEvidenceIds?.ToArray() ?? [],
            redactionState)
        {
            IntentCategory = classification.IntentCategory is { } category ? WireToken(category) : null,
            EvaluationState = evaluationState,
            DetectorVersion = classification.DetectorVersion,
            DetectorArtifactId = classification.DetectorArtifactId,
            EvaluatedAtUtc = classification.EvaluatedAtUtc,
            SourceMessageId = string.Equals(redactionState, "redacted", StringComparison.OrdinalIgnoreCase) || evaluationState == "redacted"
                ? null
                : classification.SourceMessageId,
            SourceMessageVersion = classification.SourceMessageVersion,
            EvidenceVersion = classification.EvidenceVersion,
            SourceProvenance = classification.SourceProvenance,
            RetentionClass = classification.RetentionClass,
            CorrelationId = classification.CorrelationId,
            EvidenceOffsets = offsets,
            SafeGuidanceCode = classification.SafeGuidanceCode,
        };
    }

    private static ProjectConversationDetectedIntentModel? MapDetectedIntent(ProjectConversationDetectedIntent? intent)
        => intent is null
            ? null
            : new ProjectConversationDetectedIntentModel(
                intent.Summary,
                WireToken(intent.ActionKind),
                intent.SourceEvidenceIds?.ToArray() ?? [],
                intent.SafeNextAction,
                intent.MessageCode,
                WireToken(intent.RedactionState));

    private static ProjectConversationAiSummaryProvenanceModel? MapAiSummaryProvenance(ProjectConversationAiSummaryProvenance? provenance)
    {
        if (provenance is null)
        {
            return null;
        }

        string redactionState = WireToken(provenance.RedactionState);
        string? completionState = WireToken(provenance.CompletionState);
        bool suppressSummary = string.Equals(redactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(redactionState, "unavailable", StringComparison.OrdinalIgnoreCase) ||
            completionState is "redacted" or "failed" or "unavailable";

        ProjectConversationAiSourceFragmentModel[] fragments = (provenance.SourceFragments ?? [])
            .Where(static fragment => fragment is not null && !string.IsNullOrWhiteSpace(fragment.SourceEvidenceId))
            .Select(static fragment => new ProjectConversationAiSourceFragmentModel(
                fragment.SourceEvidenceId,
                WireToken(fragment.Origin),
                "untrusted-data",
                "data-only",
                WireToken(fragment.RedactionState),
                fragment.ExtractionBoundary)
            {
                SourceVersion = fragment.SourceVersion,
                FreshnessState = WireToken(fragment.FreshnessState),
                ObservedAtUtc = fragment.ObservedAtUtc,
            })
            .ToArray();

        return new ProjectConversationAiSummaryProvenanceModel(
            provenance.GeneratedBy,
            provenance.GeneratedAtUtc,
            provenance.SourceEvidenceIds?.ToArray() ?? [],
            provenance.ContextPackageId,
            provenance.ContextPackageVersion,
            redactionState)
        {
            ProviderIdentifier = provenance.ProviderIdentifier,
            ModelIdentifier = provenance.ModelIdentifier,
            ModelVersion = provenance.ModelVersion,
            SourceFragments = fragments,
            PolicyVersion = provenance.PolicyVersion,
            RedactionVersion = provenance.RedactionVersion,
            RetentionVersion = provenance.RetentionVersion,
            CompletionState = completionState,
            InvocationOrigin = WireToken(provenance.InvocationOrigin),
            OutcomeCategory = WireToken(provenance.OutcomeCategory),
            AuthorityStatus = provenance.AuthorityStatus,
            SafeReasonCode = provenance.SafeReasonCode,
            SummaryText = suppressSummary ? null : provenance.SummaryText,
            SummaryLanguage = suppressSummary ? null : provenance.SummaryLanguage,
            IsCommittedProjectMessage = false,
            ReplacesSourceAuthority = false,
            RemediationAction = provenance.RemediationAction,
        };
    }

    private static ProjectConversationReviewHistoryEntryModel MapReviewHistoryEntry(ProjectConversationReviewHistoryEntry entry)
        => new(
            entry.ReviewedResourceKind,
            entry.ReviewedResourceId,
            entry.ActionCode,
            entry.DecisionCode,
            entry.ActorKind,
            entry.ActorLabel,
            entry.ReviewedAtUtc,
            entry.SurfaceOrigin,
            entry.CorrelationId,
            entry.OperationId,
            WireToken(entry.RedactionState),
            entry.ReasonCode,
            entry.State,
            entry.IsTerminal,
            entry.SafeNextAction,
            entry.DecisionSlotId,
            entry.PredecessorId,
            entry.SuccessorId,
            entry.PolicyReference,
            entry.EvidenceReferences?.ToArray(),
            entry.RedactionState == ProjectConversationReviewHistoryEntryRedactionState.Metadata_only ? entry.Rationale : null);

    private static ProjectAssociationOriginalDecisionModel? MapOriginalDecisionSummary(
        Hexalith.ChatBot.Client.Generated.AssociationDecisionSummary? summary)
        => summary is null
            ? null
            : new ProjectAssociationOriginalDecisionModel(
                WireToken(summary.Outcome),
                WireToken(summary.ThresholdBand),
                summary.ConfidenceScore,
                summary.ThresholdPolicyVersion,
                summary.KernelVersion,
                summary.DecidedAt,
                WireToken(summary.RedactionState),
                summary.ReasonCodes?.Select(WireToken).ToArray() ?? [],
                WireToken(summary.DecisionKind),
                summary.ActorId,
                summary.ActorType,
                summary.DecisionEnvelopeId,
                summary.ProjectId);

    private static ProjectAssociationWhyEvidenceModel MapWhyEvidence(Hexalith.ChatBot.Client.Generated.AssociationEvidenceReference evidence)
        => new(
            evidence.EvidenceKind,
            WireToken(evidence.SignalClass),
            string.IsNullOrWhiteSpace(evidence.MatchedValueDisplayToken) ? evidence.EvidenceReference : evidence.MatchedValueDisplayToken,
            evidence.EvidenceFingerprint,
            evidence.EvidenceReference,
            WireToken(evidence.VisibilityState) ?? "available",
            WireToken(evidence.RedactionState) ?? "metadata_only",
            WireToken(evidence.FreshnessState) ?? "fresh",
            evidence.ConfidenceContribution)
        {
            ObservedAtUtc = evidence.ObservedAt,
            ExpiresAtUtc = evidence.ExpiresAt,
            RetentionClass = evidence.RetentionClass,
        };

    private static string? WireToken<TEnum>(TEnum? value)
        where TEnum : struct, Enum
        => value is null ? null : WireToken(value.Value);

    private static string WireToken<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        string memberName = EnumName(value);

        MemberInfo? member = typeof(TEnum).GetMember(memberName).FirstOrDefault();
        return member?.GetCustomAttribute<EnumMemberAttribute>()?.Value ?? memberName;
    }

    private static string? EnumName<TEnum>(TEnum? value)
        where TEnum : struct, Enum
        => value is null ? null : EnumName(value.Value);

    private static string EnumName<TEnum>(TEnum value)
        where TEnum : struct, Enum
        => Enum.GetName(value) ?? throw new InvalidOperationException("unsupported-wire-value");

    private static string TextFingerprint(string text)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text.Trim().Normalize(NormalizationForm.FormC)));
        return "sha256:" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // The conversation message / task-intent identity is derived from the per-submission correlation id, not the
    // text content. A content-derived id collides whenever the same text is sent twice, and because the gateway
    // routes on that id and the aggregate dedups on it, the second identical message would be silently dropped as
    // a replay. Keying on the unique correlation id keeps true replays idempotent (same correlation id -> same id)
    // while letting a user legitimately repeat a message; the text fingerprint stays as metadata-only evidence.
    private static string SubmissionToken(string correlationId)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(correlationId));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..24];
    }

    private static string SafeLocale(string locale)
    {
        string sanitized = new(locale.Trim().Where(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return sanitized.Length == 0 ? "und" : sanitized;
    }
}
