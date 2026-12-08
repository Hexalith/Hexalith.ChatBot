using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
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
    MailboxAssociationContextReader? mailboxContext = null, MailboxAssociationSourceReader? mailboxSource = null)
    : ChatBotReadQueryHandler<AssociationRoutingStatusQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    private const string ResponseSchemaVersion = "chatbot.association-routing-status.v1";
    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.AssociationRoutingStatus, typeof(AssociationRoutingStatusQueryHandler));

    public override string QueryType => ChatBotReadQueryTypes.AssociationRoutingStatus;

    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, AssociationRoutingStatusQuery request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        if (!AssociationWorkflowId.TryParse(request.AssociationId, out AssociationWorkflowId parsedAssociationId))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        AssociationCandidateView? view = await projectionStore
            .GetAsync(query.TenantId, parsedAssociationId.Value, cancellationToken)
            .ConfigureAwait(false);

        if (view is null || view.TenantId != query.TenantId || view.AssociationId != parsedAssociationId.Value)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        RequireCurrentAuthority(principal);
        if (principal.Context.IsMachine)
        {
            // Legacy machine reads retain their original authorized status and never load the human-only context.
            return Payload(ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, query.CorrelationId), ResponseSchemaVersion);
        }

        if (principal.Context.ActorClass != "human" || mailboxContext is null || mailboxSource is null ||
            !MailboxAssociationProjectionBinding.IsIntakeId(view.IntakeId))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        // Routing authority is not intake authority, and neither the request nor the view proves the link.
        ChatBotAuthorityDecision intake = await RequestAuthorizer.AuthorizeAsync(principal.Context,
            ChatBotReadQueryTypes.MailboxAssociationContext, true, new MailboxAssociationContextQuery(view.IntakeId), cancellationToken)
            .ConfigureAwait(false);
        if (intake.Principal is not { } intakePrincipal)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        RequireCurrentAuthority(principal);
        RequireCurrentAuthority(intakePrincipal);
        bool linked;
        try
        {
            linked = await mailboxSource.IsAssociationLinkedAsync(query.TenantId, view.AssociationId, view.IntakeId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            linked = false;
        }

        if (!linked) { return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound); }
        RequireCurrentAuthority(principal);
        RequireCurrentAuthority(intakePrincipal);
        var (status, _) = await mailboxContext.ReadAsync(query.TenantId, view.IntakeId, query.CorrelationId, cancellationToken).ConfigureAwait(false);
        if (status is null) { return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound); }

        RequireCurrentAuthority(intakePrincipal);
        principal.RetainValidatedPrincipal(intakePrincipal);
        return status.State == MailboxAssociationContextState.Current
            ? Payload(ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, query.CorrelationId) with
                { MailboxAssociationContext = status }, ResponseSchemaVersion)
            : Payload(SafeDegraded(view.AssociationId, view.IntakeId, view.SourceVersion, query.CorrelationId, status), ResponseSchemaVersion);
    }

    private static object SafeDegraded(string associationId, string verifiedIntakeId, long associationVersion,
        string correlationId, MailboxAssociationContextStatus status)
        => new
        {
            AssociationId = associationId,
            IntakeId = verifiedIntakeId,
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
            SourceVersion = associationVersion,
            CorrelationId = correlationId,
            DisabledActionReasonCodes = new[] { "projection-pending", MailboxAssociationContextStatus.UnavailableRoutingReason },
            NextActionReasonCodes = Array.Empty<string>(),
            RoutingReason = MailboxAssociationContextStatus.UnavailableRoutingReason,
            MailboxAssociationContext = status,
        };
}
