using System.Diagnostics;

using Dapr;

using Grpc.Core;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Observability;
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
    IQueryCursorCodec cursorCodec,
    ChatBotAttemptRecorder? attempts = null,
    ICorrectedContextReadinessPolicy? correctedContextReadiness = null,
    ISystemClock? clock = null,
    IChatBotMetrics? metrics = null,
    EventStoreDomainDiagnostics? diagnostics = null)
    : ChatBotReadQueryHandler<ProjectConversationQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    private const string ReadActivityName = "chatbot.project_conversation.read";
    private const string TenantSafeScopeToken = "tenant-project-conversation";
    private readonly ISystemClock _clock = clock ?? new SystemClock();
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;

    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.ProjectConversation, typeof(ProjectConversationQueryHandler));

    public override string QueryType => ChatBotReadQueryTypes.ProjectConversation;

    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, ProjectConversationQuery request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        long startedAt = Stopwatch.GetTimestamp();
        using Activity? activity = diagnostics?.ActivitySource.StartActivity(ReadActivityName, ActivityKind.Internal);
        _ = activity?.SetTag("chatbot.tenant", query.TenantId);
        _ = activity?.SetTag("chatbot.scope", TenantSafeScopeToken);
        _ = activity?.SetTag("chatbot.correlation_id", query.CorrelationId);

        if (!ProjectConversationKeySegment.IsSafeProjectId(request.ProjectId) ||
            request.PageSize is < 1 or > 100)
        {
            RecordTelemetry(query.TenantId, startedAt, "denied", lagSeconds: null, activity);
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        DateTimeOffset nowUtc = _clock.UtcNow.ToUniversalTime();
        string scope = CursorScope(query.TenantId, request.ProjectId);
        if (!cursorCodec.TryDecode(request.Cursor, QueryType, scope, out string? cursorPositionText, out _))
        {
            RecordTelemetry(query.TenantId, startedAt, "denied", lagSeconds: null, activity);
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        if (!ProjectConversationCursorPosition.TryParse(cursorPositionText, nowUtc, out ProjectConversationCursorPosition? cursorPosition))
        {
            RecordTelemetry(query.TenantId, startedAt, "denied", lagSeconds: null, activity);
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        try
        {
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

            DateTimeOffset cursorExpiresAtUtc = nowUtc.Add(ProjectConversationCursorPosition.DefaultLifetime);
            string? nextCursor = ChatBotReadQueryResultMapper.EncodeNextCursor(
                page,
                position => cursorCodec.Encode(QueryType, scope, position.ToProtectedPosition(cursorExpiresAtUtc)));
            ProjectConversationResponse response = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(
                request.ProjectId,
                query.TenantId,
                page,
                nextCursor,
                query.CorrelationId,
                aiContextPackage,
                correctedContextBlocked);

            double? lagSeconds = page.LatestItem is { ProjectedAtUtc: { } projectedAtUtc } latest
                ? Math.Max(0, (projectedAtUtc.ToUniversalTime() - latest.OccurredAt.ToUniversalTime()).TotalSeconds)
                : null;
            RecordTelemetry(query.TenantId, startedAt, StatusToken(response.Status), lagSeconds, activity);
            return Payload(response, "chatbot.project-conversation-response.v1");
        }
        catch (Exception ex) when (IsTransientDependencyFailure(ex, cancellationToken))
        {
            RequireCurrentAuthority(principal);
            ProjectConversationResponse degraded = new(
                request.ProjectId,
                ProjectDisplayName: null,
                TenantContext: query.TenantId,
                Status: ProjectConversationReadStatus.Degraded,
                ConversationState: LifecycleState.Failed,
                Items: [],
                Page: new ProjectConversationCursorPage(null, false, request.PageSize)
                {
                    AuthoritativeCoverage = [],
                    IsAllCoveringEmpty = false,
                },
                SourceProvenance: AssociationCandidateView.MailboxSourceProvenance,
                RedactionState: "metadata_only",
                RetentionClass: "collaboration_input",
                SchemaVersion: "chatbot.project-conversation-response.v1",
                CorrelationId: query.CorrelationId,
                SafeNextAction: "retry-later",
                AiContextPackage: null);
            RecordTelemetry(query.TenantId, startedAt, "degraded", lagSeconds: null, activity);
            return Payload(degraded, "chatbot.project-conversation-response.v1");
        }
    }

    private void RecordTelemetry(
        string tenantId,
        long startedAt,
        string statusToken,
        double? lagSeconds,
        Activity? activity)
    {
        double elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        _metrics.RecordProjectConversationReadLatency(tenantId, elapsedMs, statusToken);
        if (lagSeconds is { } observedLag)
        {
            _metrics.RecordProjectConversationProjectionLag(tenantId, observedLag);
            _ = activity?.SetTag("chatbot.projection.lag_s", observedLag);
        }

        _ = activity?.SetTag("chatbot.read.status", statusToken);
        _ = activity?.SetTag("chatbot.read.latency_ms", elapsedMs);
    }

    private static bool IsTransientDependencyFailure(Exception ex, CancellationToken callerCancellationToken)
        => ex is TimeoutException or IOException or HttpRequestException or DaprException or RpcException
            || (ex is OperationCanceledException && !callerCancellationToken.IsCancellationRequested);

    private static string StatusToken(ProjectConversationReadStatus status)
        => status switch
        {
            ProjectConversationReadStatus.Current => "current",
            ProjectConversationReadStatus.Empty => "empty",
            ProjectConversationReadStatus.Stale => "stale",
            ProjectConversationReadStatus.Blocked => "blocked",
            ProjectConversationReadStatus.Degraded => "degraded",
            _ => "unknown",
        };

    private static string CursorScope(string tenantId, string projectId)
        => QueryCursorScope.Create()
            .Add("tenant", tenantId)
            .Add("project", projectId)
            .Add("query", ChatBotReadQueryTypes.ProjectConversation)
            .Build();
}
