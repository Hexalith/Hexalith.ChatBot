using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Queries;

internal sealed class AssociationRoutingStatusQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    IAssociationProjectionStore projectionStore, ChatBotAttemptRecorder? attempts = null,
    MailboxAssociationContextReader? mailboxContext = null, MailboxAssociationSourceReader? mailboxSource = null, ISystemClock? clock = null,
    IProjectDirectory? directory = null)
    : ChatBotReadQueryHandler<AssociationRoutingStatusQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    private const int MaximumCorrectionTargets = 32;
    private const string ResponseSchemaVersion = "chatbot.association-routing-status.v1";
    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.AssociationRoutingStatus, typeof(AssociationRoutingStatusQueryHandler));

    public override string QueryType => ChatBotReadQueryTypes.AssociationRoutingStatus;

    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, AssociationRoutingStatusQuery request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        if (!AssociationWorkflowId.TryParse(request.AssociationId, out AssociationWorkflowId parsedAssociationId) ||
            parsedAssociationId.Value != request.AssociationId || query.AggregateId != parsedAssociationId.Value)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        string? requestedIntakeId = null;
        if (request.IntakeId is not null)
        {
            if (!MailboxAssociationProjectionBinding.IsIntakeId(request.IntakeId) ||
                string.Equals(request.IntakeId, parsedAssociationId.Value, StringComparison.Ordinal))
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            requestedIntakeId = request.IntakeId;
        }

        string? requestedProjectId = null;
        if (request.ProjectId is not null)
        {
            if (!ProjectConversationKeySegment.IsSafeProjectId(request.ProjectId))
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            requestedProjectId = request.ProjectId;
            // REVIEW.md §1: verify primary Project authority BEFORE inspecting routing or correction state.
            RequireCurrentAuthority(principal);
            if (!await RequestAuthorizer.HasProjectAuthoritiesAsync(
                principal.Context, [requestedProjectId], QueryType, cancellationToken, principal).ConfigureAwait(false))
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }
        }

        RequireCurrentAuthority(principal);
        if (mailboxSource is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        AssociationRoutingScopeLookupStatus scopeStatus;
        AssociationRoutingScope? scope;
        try
        {
            (scopeStatus, scope) = await mailboxSource.ReadRoutingScopeStateAsync(query.TenantId, parsedAssociationId.Value, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        if (scopeStatus == AssociationRoutingScopeLookupStatus.VerifiedEmpty)
        {
            return requestedIntakeId is null || requestedProjectId is not null
                ? QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound)
                : await ExecuteReceivedFallbackAsync(query, parsedAssociationId.Value, requestedIntakeId, principal, cancellationToken)
                    .ConfigureAwait(false);
        }

        if (scopeStatus != AssociationRoutingScopeLookupStatus.Scope || scope is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        if (requestedIntakeId is not null && !string.Equals(requestedIntakeId, scope.IntakeId, StringComparison.Ordinal))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ChatBotAuthorityPrincipal? intakePrincipal = null;
        if (!principal.Context.IsMachine)
        {
            if (principal.Context.ActorClass != "human" || mailboxContext is null)
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            // The association grant and native link do not themselves grant intake context.
            ChatBotAuthorityDecision intake = await RequestAuthorizer.AuthorizeAsync(principal.Context,
                ChatBotReadQueryTypes.MailboxAssociationContext, true, new MailboxAssociationContextQuery(scope.IntakeId), cancellationToken)
                .ConfigureAwait(false);
            if (intake.Principal is not { } exactIntake)
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            intakePrincipal = exactIntake;
            principal.RetainValidatedPrincipal(exactIntake);
        }

        HashSet<string> authorizedProjects;
        bool hasOmittedProjects = false;
        if (requestedProjectId is not null)
        {
            if (!scope.ProjectIds.Contains(requestedProjectId))
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            authorizedProjects = new HashSet<string>(StringComparer.Ordinal) { requestedProjectId };
            foreach (string candidateProject in scope.ProjectIds)
            {
                if (string.Equals(candidateProject, requestedProjectId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (await RequestAuthorizer.HasProjectAuthoritiesAsync(
                    principal.Context, [candidateProject], QueryType, cancellationToken, principal).ConfigureAwait(false))
                {
                    authorizedProjects.Add(candidateProject);
                }
                else
                {
                    hasOmittedProjects = true;
                }
            }
        }
        else
        {
            if (scope.ProjectIds.Count > 0 && !await RequestAuthorizer.HasProjectAuthoritiesAsync(
                principal.Context, scope.ProjectIds, QueryType, cancellationToken, principal).ConfigureAwait(false))
            {
                return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
            }

            authorizedProjects = new HashSet<string>(scope.ProjectIds, StringComparer.Ordinal);
        }

        RequireCurrentAuthority(principal);
        AssociationCandidateView? view = await projectionStore
            .GetAsync(query.TenantId, parsedAssociationId.Value, cancellationToken)
            .ConfigureAwait(false);

        if (view is null || view.TenantId != query.TenantId || view.AssociationId != parsedAssociationId.Value ||
            view.IntakeId != scope.IntakeId || view.RedactionState != "metadata_only" ||
            view.RetentionClass != "collaboration_input")
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        RequireCurrentAuthority(principal);
        if (requestedProjectId is not null)
        {
            view = RedactViewForAuthorizedProjects(view, authorizedProjects, hasOmittedProjects);
        }

        view = view with
        {
            LearnedSignalEvaluations = CorrectionLearnedSignalScorer.ForAuthorizedScope(
                view.LearnedSignalEvaluations, view.AssociationId, view.ThresholdPolicyVersion, authorizedProjects),
        };
        async Task<AssociationRoutingStatus> BuildAuthorizedStatusAsync()
        {
            AssociationRoutingStatus status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, query.CorrelationId, clock?.UtcNow);
            status = await EnrichExplanationFromStreamAsync(status, scope, authorizedProjects, hasOmittedProjects, requestedProjectId is not null, principal, cancellationToken)
                .ConfigureAwait(false);
            if (scope.CorrectionCount < 2 || scope.Head != view.SourceVersion || view.CorrectionProgress is null)
            {
                return status;
            }

            // Prior endpoints have their own authority. A missing grant must neither disclose the
            // previous generation nor suppress the separately authorized current routing status.
            List<AssociationCorrectionHistoryEntry> history = [];
            HashSet<string> earlierProjects = new(StringComparer.Ordinal);
            try
            {
                RequireCurrentAuthority(principal);
                var state = await mailboxSource.ReadDecisionStateAsync(query.TenantId, view.AssociationId,
                    scope.Head, cancellationToken, (history, earlierProjects)).ConfigureAwait(false);
                RequireCurrentAuthority(principal);
                if (state?.CorrectionImpactManifest is not { } current || current.IntakeId != view.IntakeId ||
                    current.InventoryDigest != view.CorrectionProgress.ManifestDigest || current.OperationId != view.OperationId ||
                    history.Count == 0 ||
                    !await RequestAuthorizer.HasProjectAuthoritiesAsync(principal.Context, earlierProjects,
                        QueryType, cancellationToken, principal).ConfigureAwait(false))
                {
                    return status;
                }
            }
            catch (Exception exception) when (exception is not (Gateway.Stages.ChatBotAuthorityLapsedException or OperationCanceledException or OutOfMemoryException or StackOverflowException))
            {
                return status;
            }
            RequireCurrentAuthority(principal);
            return status with { CorrectionHistory = history };
        }

        if (principal.Context.IsMachine)
        {
            // Exact machine operation and Project authority permit routing status, never human-only mailbox context.
            return ViewMatchesAuthorizedScope(view, authorizedProjects)
                ? Payload(await BuildAuthorizedStatusAsync().ConfigureAwait(false), ResponseSchemaVersion)
                : QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        var (status, capture) = await mailboxContext!.ReadAsync(query.TenantId, scope.IntakeId, query.CorrelationId, cancellationToken).ConfigureAwait(false);
        if (status is null) { return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound); }

        RequireCurrentAuthority(intakePrincipal!);
        if (status.State != MailboxAssociationContextState.Current)
        {
            // The authorized link and intake status are proven. No candidate or correction data is disclosed.
            return Payload(SafeDegraded(view, query.CorrelationId, status), ResponseSchemaVersion);
        }

        if (!ViewMatchesAuthorizedScope(view, authorizedProjects))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        AssociationRoutingStatus response = (await BuildAuthorizedStatusAsync().ConfigureAwait(false)) with
        {
            MailboxAssociationContext = status,
            CanResume = view.LifecycleState == LifecycleState.Deferred && view.ReviewOwnerId == principal.Context.SubjectId &&
                view.RevisitAt <= (clock?.UtcNow ?? DateTimeOffset.UtcNow),
        };
        if (requestedProjectId is null && directory is not null && principal.Context.Origin == ChatBotSurfaceOrigin.Ui &&
            response.CurrentProjectId is { } source && scope.CurrentProjectId == source && scope.Head == view.SourceVersion &&
            view.LifecycleState is LifecycleState.Associated or LifecycleState.Corrected &&
            response.DisabledActionReasonCodes.Count == 0 && capture is not null && AssociationDecisionAudit.Digest(capture.CaptureDigest) &&
            view.IsCompatibleSource(capture.TenantId, view.AssociationId, capture.IntakeId, capture.MailboxId,
                capture.ConversationId, capture.ThreadId, view.RetentionClass, view.RedactionState, capture.CaptureDigest))
        {
            IReadOnlyList<string> targets = await CorrectionTargetsAsync(
                directory, query, view, source, principal, cancellationToken).ConfigureAwait(false);
            if (targets.Count > 0)
            {
                response = response with
                {
                    CorrectionTargetProjectIds = targets,
                    DecisionEvidenceFingerprint = capture.CaptureDigest,
                };
            }
        }

        return Payload(response, ResponseSchemaVersion);
    }

    private static AssociationCandidateView RedactViewForAuthorizedProjects(
        AssociationCandidateView view,
        IReadOnlySet<string> authorizedProjects,
        bool hasOmittedProjects)
    {
        AssociationCandidate[] filteredCandidates = (view.Candidates ?? [])
            .Where(candidate => candidate is not null && authorizedProjects.Contains(candidate.ProjectId))
            .Select(static (candidate, index) => candidate with { Rank = index + 1 })
            .ToArray();
        AssociationExclusion[] filteredExclusions = (view.Exclusions ?? [])
            .Where(exclusion => exclusion is not null && authorizedProjects.Contains(exclusion.ProjectId))
            .ToArray();

        bool omittedAny = hasOmittedProjects ||
            filteredCandidates.Length != (view.Candidates?.Count ?? 0) ||
            filteredExclusions.Length != (view.Exclusions?.Count ?? 0);

        string? safeProjectId = view.ProjectId is not null && authorizedProjects.Contains(view.ProjectId) ? view.ProjectId : null;
        string? safePriorProjectId = view.PriorProjectId is not null && authorizedProjects.Contains(view.PriorProjectId) ? view.PriorProjectId : null;
        string? safeCorrectedProjectId = view.CorrectedProjectId is not null && authorizedProjects.Contains(view.CorrectedProjectId) ? view.CorrectedProjectId : null;
        bool destinationUnauthorized = view.CorrectedProjectId is not null && safeCorrectedProjectId is null;

        double confidenceScore = view.ConfidenceScore;
        AssociationThresholdBand thresholdBand = view.ThresholdBand;
        IReadOnlyList<AssociationReasonCode>? filteredReasons = view.ReasonCodes;
        if (destinationUnauthorized)
        {
            confidenceScore = 0;
            thresholdBand = AssociationThresholdBand.FailClosed;
            filteredReasons = [AssociationReasonCode.NoAuthorizedCandidate];
        }
        else if (omittedAny)
        {
            if (filteredCandidates.Length > 0)
            {
                confidenceScore = filteredCandidates[0].ConfidenceScore;
                filteredReasons = filteredCandidates
                    .SelectMany(static candidate => candidate.ReasonCodes)
                    .Where(static reason => reason is not (AssociationReasonCode.MultipleAuthorizedCandidates or AssociationReasonCode.UnauthorizedCandidateSuppressed))
                    .Distinct()
                    .DefaultIfEmpty(AssociationReasonCode.RequiredEvidencePresent)
                    .ToArray();
            }
            else
            {
                confidenceScore = 0;
                thresholdBand = AssociationThresholdBand.FailClosed;
                filteredReasons = [AssociationReasonCode.NoAuthorizedCandidate];
            }
        }

        return view with
        {
            ProjectId = safeProjectId,
            ProjectDisplayName = safeProjectId is null ? null : view.ProjectDisplayName,
            PriorProjectId = safePriorProjectId,
            CorrectedProjectId = safeCorrectedProjectId,
            ConfidenceScore = confidenceScore,
            ThresholdBand = thresholdBand,
            SupersededByAssociationId = destinationUnauthorized ? null : view.SupersededByAssociationId,
            SuccessorAssociationId = destinationUnauthorized ? null : view.SuccessorAssociationId,
            CorrectionId = destinationUnauthorized ? null : view.CorrectionId,
            WorkflowInstanceId = destinationUnauthorized ? null : view.WorkflowInstanceId,
            CorrectionProgress = destinationUnauthorized ? null : view.CorrectionProgress,
            RequiredStoreKeys = destinationUnauthorized ? null : view.RequiredStoreKeys,
            CompletedStoreKeys = destinationUnauthorized ? null : view.CompletedStoreKeys,
            FailedStoreKeys = destinationUnauthorized ? null : view.FailedStoreKeys,
            PropagationProgressNumerator = destinationUnauthorized ? null : view.PropagationProgressNumerator,
            PropagationProgressDenominator = destinationUnauthorized ? null : view.PropagationProgressDenominator,
            PropagationStatus = destinationUnauthorized ? null : view.PropagationStatus,
            DownstreamImpactStatus = destinationUnauthorized ? null : view.DownstreamImpactStatus,
            RoutingReason = destinationUnauthorized ? null : view.RoutingReason,
            LearnedSignalEvaluations = destinationUnauthorized ? null : view.LearnedSignalEvaluations,
            Candidates = filteredCandidates,
            Exclusions = filteredExclusions,
            ReasonCodes = filteredReasons,
            DecisionActorId = SafeActorToken(view.DecisionActorId),
            CorrectionActorId = SafeActorToken(view.CorrectionActorId),
        };
    }

    private async Task<AssociationRoutingStatus> EnrichExplanationFromStreamAsync(
        AssociationRoutingStatus status,
        AssociationRoutingScope scope,
        IReadOnlySet<string> authorizedProjects,
        bool hasOmittedProjects,
        bool isProjectScopedRead,
        ChatBotAuthorityPrincipal principal,
        CancellationToken cancellationToken)
    {
        AssociationStreamExplanationContext? explanation = scope.ExplanationContext;
        double? activeHighThreshold = status.ActiveHighThreshold ?? explanation?.ActiveHighThreshold;
        IReadOnlyList<AssociationSignalClass>? requiredEvidence = status.RequiredEvidenceClasses is { Count: > 0 }
            ? status.RequiredEvidenceClasses
            : explanation?.RequiredEvidenceClasses is { Count: > 0 } streamRequired
                ? streamRequired
                : null;

        // Sanitize original decision summary: never disclose an unauthorized prior Project ID or envelope ID.
        AssociationDecisionSummary? original = status.OriginalDecisionSummary ?? explanation?.OriginalDecisionSummary;
        if (original is not null)
        {
            bool originalProjectAuthorized = original.ProjectId is null || authorizedProjects.Contains(original.ProjectId);
            if (!originalProjectAuthorized && !isProjectScopedRead && original.ProjectId is not null)
            {
                originalProjectAuthorized = await RequestAuthorizer.HasProjectAuthoritiesAsync(
                    principal.Context, [original.ProjectId], QueryType, cancellationToken, principal).ConfigureAwait(false);
            }

            if (!originalProjectAuthorized)
            {
                original = original with
                {
                    ProjectId = null,
                    DecisionEnvelopeId = null,
                    ActorId = SafeActorToken(original.ActorId),
                    RedactionState = "redacted",
                    ReasonCodes = original.ReasonCodes
                        .Where(static reason => reason is not (AssociationReasonCode.MultipleAuthorizedCandidates or AssociationReasonCode.UnauthorizedCandidateSuppressed))
                        .DefaultIfEmpty(AssociationReasonCode.RequiredEvidencePresent)
                        .ToArray(),
                };
            }
            else
            {
                original = original with { ActorId = SafeActorToken(original.ActorId) };
            }
        }

        // Permitted rationale: return ONLY to authorized human callers when every governing project is authorized
        // and the normalized text contains no unsafe '@' tokens. Mark redaction state 'redacted' whenever withheld.
        string? permittedRationale = null;
        string? decisionNoteRedaction = status.DecisionNoteRedactionState;
        string? correctionRationaleRedaction = status.CorrectionRationaleRedactionState;
        if (explanation is { LatestRationaleText: { } rationaleText })
        {
            bool isAuthorizedHuman = !principal.Context.IsMachine &&
                string.Equals(principal.Context.ActorClass, "human", StringComparison.Ordinal);
            bool rationaleAuthorized = isAuthorizedHuman &&
                !rationaleText.Contains('@', StringComparison.Ordinal) &&
                explanation.LatestRationaleProjectIds.Count > 0 &&
                explanation.LatestRationaleProjectIds.All(authorizedProjects.Contains);
            if (rationaleAuthorized)
            {
                permittedRationale = rationaleText;
            }
            else
            {
                if (status.CorrectionKind is not null)
                {
                    correctionRationaleRedaction = "redacted";
                }
                else
                {
                    decisionNoteRedaction = "redacted";
                }
            }
        }

        // In Project-scoped "Why this project" mode, omit non-participating learned signals so AC3 never implies
        // correction-derived influence unless a versioned policy signal actually participated.
        IReadOnlyList<AssociationLearnedSignalProvenance>? learned = status.LearnedSignalEvaluations;
        bool learnedParticipated = status.CorrectionInfluenceParticipated == true;
        if (isProjectScopedRead && learned is { Count: > 0 })
        {
            AssociationLearnedSignalProvenance[] participating = learned
                .Where(ChatBotReadQueryResultMapper.IsParticipatingLearnedSignal)
                .Where(signal => signal.TargetProjectId is not null && authorizedProjects.Contains(signal.TargetProjectId))
                .ToArray();
            learned = participating.Length > 0 ? participating : null;
            learnedParticipated = participating.Length > 0;
        }

        // Derive visibility rule strictly from visible authorized state, never branching on hasOmittedProjects
        // so unauthorized candidate existence cannot be inferred.
        string candidateVisibilityRule = isProjectScopedRead && status.Candidates.Count <= 1
            ? "current-project-only"
            : status.CandidateVisibilityRule ?? "authorized-candidates-only";

        IReadOnlyList<string> nextActions = status.NextActionReasonCodes;
        if (isProjectScopedRead && hasOmittedProjects && status.Candidates.Count <= 1)
        {
            nextActions = nextActions
                .Where(static code => code is not (Contracts.Messages.ChatBotMessageCodes.AssociationCandidateSuppressed or Contracts.Messages.ChatBotMessageCodes.AssociationAmbiguousRouted))
                .ToArray();
        }

        return status with
        {
            DecisionActorId = SafeActorToken(status.DecisionActorId),
            CorrectionActorId = SafeActorToken(status.CorrectionActorId),
            DecisionNoteRedactionState = decisionNoteRedaction,
            CorrectionRationaleRedactionState = correctionRationaleRedaction,
            NextActionReasonCodes = nextActions,
            LearnedSignalEvaluations = learned,
            CandidateVisibilityRule = candidateVisibilityRule,
            ActiveHighThreshold = activeHighThreshold,
            RequiredEvidenceClasses = requiredEvidence,
            CorrectionInfluenceParticipated = learnedParticipated,
            OriginalDecisionSummary = original,
            PermittedRationaleSummary = permittedRationale,
        };
    }

    private static string? SafeActorToken(string? actorId)
        => string.IsNullOrWhiteSpace(actorId) || !AuditMetadata.IsSafeStableIdentifier(actorId) || actorId.Contains('@', StringComparison.Ordinal)
            ? null
            : actorId;

    private async Task<IReadOnlyList<string>> CorrectionTargetsAsync(
        IProjectDirectory projects, QueryEnvelope query, AssociationCandidateView view, string source,
        ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        // A routing read grants no write authority. Check the same operation as admission,
        // including both endpoint grants, the human UI claim, workflow and intake.
        try
        {
            RequireCurrentAuthority(principal);
            IReadOnlyList<string> active = await projects.ListCorrectionTargetsAsync(
                query.TenantId, query.CorrelationId, cancellationToken).ConfigureAwait(false);
            List<string> permitted = [];
            foreach (string target in active.Where(id => id != source && id != "*" &&
                AssociationScoringInput.IsTenantProject(id, query.TenantId) && !id.Contains('@'))
                .Distinct(StringComparer.Ordinal))
            {
                RequireCurrentAuthority(principal);
                ChatBotAuthorityDecision command = await RequestAuthorizer.AuthorizeAsync(principal.Context,
                    nameof(CorrectEmailProjectAssociation), false, new
                    {
                        view.AssociationId,
                        view.IntakeId,
                        PriorProjectId = source,
                        TargetProjectId = target,
                    }, cancellationToken).ConfigureAwait(false);
                if (command.Principal is { } authorized)
                {
                    principal.RetainValidatedPrincipal(authorized);
                    permitted.Add(target);
                    if (permitted.Count == MaximumCorrectionTargets)
                    {
                        break;
                    }
                }
            }

            RequireCurrentAuthority(principal);
            return permitted;
        }
        catch (Exception exception) when (exception is not (Gateway.Stages.ChatBotAuthorityLapsedException or OperationCanceledException or OutOfMemoryException or StackOverflowException) && !cancellationToken.IsCancellationRequested)
        {
            // Owner lookup failure disables correction without suppressing an authorized routing read.
            return [];
        }
    }

    private async Task<QueryResult> ExecuteReceivedFallbackAsync(
        QueryEnvelope query,
        string associationId,
        string intakeId,
        ChatBotAuthorityPrincipal principal,
        CancellationToken cancellationToken)
    {
        if (principal.Context.IsMachine || principal.Context.ActorClass != "human" || mailboxContext is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ChatBotAuthorityDecision intake = await RequestAuthorizer.AuthorizeAsync(
            principal.Context,
            ChatBotReadQueryTypes.MailboxAssociationContext,
            true,
            new MailboxAssociationContextQuery(intakeId),
            cancellationToken).ConfigureAwait(false);
        if (intake.Principal is not { } exactIntake)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        principal.RetainValidatedPrincipal(exactIntake);
        RequireCurrentAuthority(principal);

        AssociationCandidateView? orphanView = await projectionStore
            .GetAsync(query.TenantId, associationId, cancellationToken)
            .ConfigureAwait(false);
        if (orphanView is not null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        var (status, scoring) = await mailboxContext.ReadScoringAsync(query.TenantId, intakeId, query.CorrelationId, cancellationToken)
            .ConfigureAwait(false);
        if (status is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        RequireCurrentAuthority(exactIntake);
        MailboxAssociationContextView? current = scoring?.Context;
        if (status.State != MailboxAssociationContextState.Current ||
            scoring is null ||
            current is null ||
            current.TenantId != query.TenantId ||
            current.IntakeId != intakeId ||
            current.Status != "current" ||
            current.SourceVersion <= 0 ||
            string.IsNullOrWhiteSpace(current.CaptureDigest) ||
            string.IsNullOrWhiteSpace(current.MailboxId) ||
            string.IsNullOrWhiteSpace(current.ConversationId))
        {
            return Payload(SafeDegradedReceived(associationId, intakeId, query.CorrelationId, status), ResponseSchemaVersion);
        }

        return Payload(BuildReceivedRoutingStatus(associationId, current, scoring.CapturedAtUtc, query.CorrelationId, status), ResponseSchemaVersion);
    }

    private static AssociationRoutingStatus BuildReceivedRoutingStatus(
        string associationId,
        MailboxAssociationContextView current,
        DateTimeOffset? capturedAtUtc,
        string correlationId,
        MailboxAssociationContextStatus status)
        => new(
            associationId,
            current.IntakeId,
            current.MailboxId,
            current.ConversationId,
            current.ThreadId,
            LifecycleState.Received,
            AssociationScoringOutcome.FailedClosed,
            AssociationThresholdBand.FailClosed,
            0,
            [AssociationReasonCode.NoAuthorizedCandidate],
            [],
            [],
            "unscored",
            [],
            Association.Scoring.DeterministicAssociationScorer.CurrentKernelVersion,
            capturedAtUtc ?? DateTimeOffset.UnixEpoch,
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            ResponseSchemaVersion,
            current.SourceVersion,
            correlationId,
            [],
            [],
            ResponsibleOwnerRole: "association-reviewer",
            SafeNextAction: "review-evidence")
        {
            DecisionEvidenceFingerprint = current.CaptureDigest,
            MailboxAssociationContext = status,
            CanResume = false,
            ScoringPending = false,
        };

    private static object SafeDegradedReceived(
        string associationId,
        string intakeId,
        string correlationId,
        MailboxAssociationContextStatus status)
        => new
        {
            AssociationId = associationId,
            IntakeId = intakeId,
            SourceMailboxId = "redacted",
            SourceConversationId = "redacted",
            LifecycleState = LifecycleState.Received,
            Outcome = AssociationScoringOutcome.FailedClosed,
            ThresholdBand = AssociationThresholdBand.FailClosed,
            ConfidenceScore = 0,
            ReasonCodes = new[] { AssociationReasonCode.AuthorizationEvidenceUnavailable },
            Candidates = Array.Empty<object>(),
            Exclusions = Array.Empty<object>(),
            ThresholdPolicyVersion = "unavailable",
            EvidenceRefs = Array.Empty<object>(),
            KernelVersion = "unavailable",
            DetectedAt = DateTimeOffset.UnixEpoch,
            SourceProvenance = AssociationCandidateView.MailboxSourceProvenance,
            RedactionState = "metadata_only",
            RetentionClass = "collaboration_input",
            SchemaVersion = ResponseSchemaVersion,
            SourceVersion = status.SourceVersion is > 0 ? status.SourceVersion.Value : 1L,
            CorrelationId = correlationId,
            DisabledActionReasonCodes = new[] { "projection-pending", MailboxAssociationContextStatus.UnavailableRoutingReason },
            NextActionReasonCodes = Array.Empty<string>(),
            RoutingReason = MailboxAssociationContextStatus.UnavailableRoutingReason,
            MailboxAssociationContext = status,
        };

    private static bool ViewMatchesAuthorizedScope(AssociationCandidateView view, IReadOnlySet<string> authorized)
        => view.Candidates is not null && view.Exclusions is not null &&
            new[] { view.ProjectId, view.PriorProjectId, view.CorrectedProjectId }
                .All(project => project is null || authorized.Contains(project)) &&
            view.Candidates.All(candidate => candidate is not null && authorized.Contains(candidate.ProjectId) &&
                candidate.ConfidenceInputs is not null && candidate.ConfidenceInputs.All(input => input is not null &&
                    (input.LearnedProvenance is null || input.LearnedProvenance.TargetProjectId == candidate.ProjectId))) &&
            (view.LearnedSignalEvaluations is null || view.LearnedSignalEvaluations.All(signal =>
                signal is { TargetProjectId: { } target } ? authorized.Contains(target) :
                    signal is { SourceCorrectionId: "redacted", FeatureKey: "redacted", AppliedContribution: 0 })) &&
            view.Exclusions.All(exclusion => exclusion is not null && authorized.Contains(exclusion.ProjectId));

    private static object SafeDegraded(AssociationCandidateView view, string correlationId, MailboxAssociationContextStatus status)
    {
        bool pending = view.ScoringPending && view.LifecycleState == LifecycleState.NeedsReview &&
            ChatBotOperationId.TryParse(view.OperationId, out _) && ChatBotCorrelationId.TryParse(view.CorrelationId, out _);
        return new
        {
            view.AssociationId,
            view.IntakeId,
            SourceMailboxId = "redacted",
            SourceConversationId = "redacted",
            LifecycleState = LifecycleState.NeedsReview,
            Outcome = AssociationScoringOutcome.FailedClosed,
            ThresholdBand = AssociationThresholdBand.FailClosed,
            ConfidenceScore = 0,
            ReasonCodes = new[] { AssociationReasonCode.AuthorizationEvidenceUnavailable },
            Candidates = Array.Empty<object>(),
            Exclusions = Array.Empty<object>(),
            ThresholdPolicyVersion = "unavailable",
            EvidenceRefs = Array.Empty<object>(),
            KernelVersion = "unavailable",
            DetectedAt = DateTimeOffset.UnixEpoch,
            SourceProvenance = AssociationCandidateView.MailboxSourceProvenance,
            RedactionState = "metadata_only",
            RetentionClass = "collaboration_input",
            SchemaVersion = ResponseSchemaVersion,
            view.SourceVersion,
            CorrelationId = pending ? view.CorrelationId : correlationId,
            OperationId = pending ? view.OperationId : null,
            ScoringPending = pending,
            ResponsibleOwnerRole = pending ? "operations" : null,
            SafeNextAction = pending ? "retry-status" : null,
            DisabledActionReasonCodes = new[] { "projection-pending", MailboxAssociationContextStatus.UnavailableRoutingReason },
            NextActionReasonCodes = Array.Empty<string>(),
            RoutingReason = pending ? AssociationRoutingAudit.PendingReason : MailboxAssociationContextStatus.UnavailableRoutingReason,
            MailboxAssociationContext = status,
        };
    }
}
