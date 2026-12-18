using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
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
    MailboxAssociationContextReader? mailboxContext = null, MailboxAssociationSourceReader? mailboxSource = null, ISystemClock? clock = null)
    : ChatBotReadQueryHandler<AssociationRoutingStatusQuery>(requestContextResolver, requestAuthorizer, attempts)
{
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

        RequireCurrentAuthority(principal);
        if (mailboxSource is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        AssociationRoutingScope? scope;
        try
        {
            scope = await mailboxSource.ReadRoutingScopeAsync(query.TenantId, parsedAssociationId.Value, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            scope = null;
        }

        if (scope is null)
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

        if (scope.ProjectIds.Count > 0 && !await RequestAuthorizer.HasProjectAuthoritiesAsync(
            principal.Context, scope.ProjectIds, QueryType, cancellationToken, principal).ConfigureAwait(false))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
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
        if (principal.Context.IsMachine)
        {
            // Exact machine operation and Project authority permit routing status, never human-only mailbox context.
            return ViewMatchesAuthorizedScope(view, scope.ProjectIds)
                ? Payload(ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, query.CorrelationId), ResponseSchemaVersion)
                : QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        var (status, _) = await mailboxContext!.ReadAsync(query.TenantId, scope.IntakeId, query.CorrelationId, cancellationToken).ConfigureAwait(false);
        if (status is null) { return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound); }

        RequireCurrentAuthority(intakePrincipal!);
        if (status.State != MailboxAssociationContextState.Current)
        {
            // The authorized link and intake status are proven. No candidate or correction data is disclosed.
            return Payload(SafeDegraded(view, query.CorrelationId, status), ResponseSchemaVersion);
        }

        return ViewMatchesAuthorizedScope(view, scope.ProjectIds)
            ? Payload(ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, query.CorrelationId) with
                {
                    MailboxAssociationContext = status,
                    DecisionEnvelopeId = view.DecisionEnvelopeId,
                    DecisionEvidenceFingerprint = view.DecisionEvidenceFingerprint,
                    CanResume = view.LifecycleState == LifecycleState.Deferred && view.ReviewOwnerId == principal.Context.SubjectId &&
                        view.RevisitAt <= (clock?.UtcNow ?? DateTimeOffset.UtcNow),
                }, ResponseSchemaVersion)
            : QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    private static bool ViewMatchesAuthorizedScope(AssociationCandidateView view, IReadOnlySet<string> authorized)
        => view.Candidates is not null && view.Exclusions is not null &&
            new[] { view.ProjectId, view.PriorProjectId, view.CorrectedProjectId }
                .All(project => project is null || authorized.Contains(project)) &&
            view.Candidates.All(candidate => candidate is not null && authorized.Contains(candidate.ProjectId)) &&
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
