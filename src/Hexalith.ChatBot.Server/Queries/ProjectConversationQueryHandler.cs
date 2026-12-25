using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Queries;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Queries;

internal sealed class ProjectConversationQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    IProjectConversationProjectionStore projectionStore,
    IProjectAiContextPackageAssembler aiContextPackageAssembler,
    IQueryCursorCodec cursorCodec, ChatBotAttemptRecorder? attempts = null,
    ICorrectedContextReadinessPolicy? correctedContextReadiness = null)
    : ChatBotReadQueryHandler<ProjectConversationQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.ProjectConversation, typeof(ProjectConversationQueryHandler));

    public override string QueryType => ChatBotReadQueryTypes.ProjectConversation;

    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, ProjectConversationQuery request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        if (!AuditMetadata.IsSafeStableIdentifier(request.ProjectId))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        string scope = CursorScope(query.TenantId, request.ProjectId);
        if (!cursorCodec.TryDecode(request.Cursor, QueryType, scope, out string? cursorPositionText, out _))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        if (!ProjectConversationCursorPosition.TryParse(cursorPositionText, out ProjectConversationCursorPosition? cursorPosition))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ProjectConversationPage page = await projectionStore
            .ReadPageAsync(query.TenantId, request.ProjectId, cursorPosition, request.PageSize, cancellationToken)
            .ConfigureAwait(false);
        RequireCurrentAuthority(principal);
        IReadOnlyList<ProjectConversationItemView> aiContextPackageItems = await projectionStore
            .ReadAiContextPackageItemsAsync(query.TenantId, request.ProjectId, cancellationToken)
            .ConfigureAwait(false);
        RequireCurrentAuthority(principal);
        bool correctedContextBlocked = false;
        if (correctedContextReadiness is not null)
        {
            CorrectedContextReadiness readiness = await correctedContextReadiness
                .EvaluateProjectAsync(query.TenantId, request.ProjectId, cancellationToken)
                .ConfigureAwait(false);
            correctedContextBlocked = !readiness.IsUsable;
        }

        RequireCurrentAuthority(principal);
        ProjectAiContextPackage aiContextPackage = await aiContextPackageAssembler
            .AssembleAsync(
                new ProjectAiContextPackageAssemblyRequest(
                    query.TenantId,
                    request.ProjectId,
                    aiContextPackageItems,
                    query.CorrelationId,
                    correctedContextBlocked),
                cancellationToken)
            .ConfigureAwait(false);

        string? nextCursor = ChatBotReadQueryResultMapper.EncodeNextCursor(
            page,
            position => cursorCodec.Encode(QueryType, scope, position.ToProtectedPosition()));
        ProjectConversationResponse response = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(
            request.ProjectId,
            query.TenantId,
            page,
            nextCursor,
            query.CorrelationId,
            aiContextPackage,
            correctedContextBlocked);
        return Payload(response, "chatbot.project-conversation-response.v1");
    }

    private static string CursorScope(string tenantId, string projectId)
        => QueryCursorScope.Create()
            .Add("tenant", tenantId)
            .Add("project", projectId)
            .Add("query", ChatBotReadQueryTypes.ProjectConversation)
            .Build();
}
