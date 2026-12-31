using System.Text.Json;

using Dapr;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Correlation;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Operations.PeriodicEnforcement;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;
using Microsoft.AspNetCore.Routing;

namespace Hexalith.ChatBot.Server.Gateway;

internal static class ChatBotCompatibilityEndpointExtensions
{
    /// <summary>The shared-secret header the M2 release-gate endpoint requires.</summary>
    internal const string M2ReleaseGateTokenHeader = "X-ChatBot-M2-Release-Gate-Token";

    public static WebApplication MapChatBotCompatibilityEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The EventStore conforming-host inventory leaves only its exact /health, /alive and /ready probes anonymous,
        // so these ChatBot status routes are served behind the ChatBot boundary policy to authenticated callers.
        _ = app.MapGet("/health/chatbot", () => Results.Ok(new ChatBotHealth(
            ChatBotClientDescriptor.Default.ModuleName,
            ChatBotClientDescriptor.Default.DaprAppId,
            ChatBotHealthStatuses.ToWireValue(ChatBotHealthStatus.Healthy))))
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        _ = app.MapGet(
            "/health/chatbot/workflows",
            async (ICorrectionPropagationWorkflowRuntime runtime, CancellationToken cancellationToken) =>
            {
                CorrectionPropagationWorkflowRuntimeStatus status = await runtime
                    .CheckAsync(cancellationToken)
                    .ConfigureAwait(false);
                return status.IsAvailable
                    ? Results.Ok(status)
                    : Results.Json(status, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        // Liveness only. This endpoint deliberately carries no M2 state: the Aspire topology publishes the service
        // with WithExternalHttpEndpoints(), so any authenticated caller can read it. An earlier revision returned a
        // per-job HasBreaches plus a 503, which told any caller whether cross-tenant isolation or the WORM chain was
        // currently broken — the exact confirmation someone probing those boundaries wants. The stop-ship signal
        // moved to the gated endpoint below.
        _ = app.MapGet(
            "/health/chatbot/periodic-enforcement",
            (PeriodicEnforcementCoordinator coordinator)
                => Results.Ok(PeriodicEnforcementHealthResponse.From(coordinator.Status)))
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);

        // AC3: the M2 breach state must be a real stop-ship signal, not merely provable. This endpoint returns 503
        // whenever any sweep is not demonstrably clean, so a release job gates on the status code alone. The release
        // job holds no user token, so the endpoint is protected by a shared secret, checked by its own scheme-bound
        // policy (ChatBotM2ReleaseGateAuthentication); a missing or wrong secret is a 401 challenge. When no secret is
        // configured the endpoint is not mapped at all, so it can never be reached.
        string? releaseGateToken = app.Configuration[ChatBotM2ReleaseGateAuthentication.TokenConfigurationKey];
        if (!string.IsNullOrWhiteSpace(releaseGateToken))
        {
            _ = app.MapGet(
                "/health/chatbot/periodic-enforcement/m2",
                (PeriodicEnforcementCoordinator coordinator) =>
                {
                    PeriodicEnforcementM2ReleaseGateResponse gate = coordinator.M2ReleaseGateStatus;
                    return gate.IsStopShip
                        ? Results.Json(gate, statusCode: StatusCodes.Status503ServiceUnavailable)
                        : Results.Ok(gate);
                })
                .RequireAuthorization(ChatBotM2ReleaseGateAuthentication.PolicyName);
        }

        // These routes bind and authorize through ChatBot's own admission pipeline. An explicit endpoint policy
        // keeps the SDK fallback on all unclaimed routes without preempting ChatBot's typed safe outcomes.
        RouteGroupBuilder guardedRoutes = app.MapGroup("")
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        PolicyRefusalQualificationObservation? qualificationObservation = app.Services.GetService<PolicyRefusalQualificationObservation>();
        _ = guardedRoutes.MapPost(
            "/api/v1/commands",
            async (
                HttpContext httpContext,
                CommandGateway gateway,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                var (request, declaredOrigin, bodySha256) = await CommandSubmissionContractAdapter
                    .ReadForQualificationAsync(httpContext, cancellationToken, qualificationObservation?.IsObservationEnabled() == true)
                    .ConfigureAwait(false);
                if (request is null)
                {
                    ChatBotCorrelationContext invalidContext = httpContext.GetCorrelationContext();
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateValidationProblem(invalidContext.CorrelationId, invalidContext.TaskId)));
                }

                ChatBotCorrelationContext correlationContext = httpContext.ResolveCorrelationContext(request.CommandId);
                ChatBotSurfaceOrigin origin = ResolveSurfaceOrigin(declaredOrigin, httpContext);
                string? replayRunId = ResolveReplayRunId(httpContext);
                ChatBotGatewayResult result = await gateway
                    .SubmitAsync(
                        new ChatBotCommandSubmission(
                            httpContext.User,
                            request,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId,
                            origin,
                            replayRunId)
                        {
                            QualificationBodySha256 = bodySha256,
                        },
                        cancellationToken)
                    .ConfigureAwait(false);

                if (result.Accepted is { } accepted)
                {
                    httpContext.SetResponseCorrelationContext(accepted.CorrelationId, accepted.TaskId);
                }

                return CommandGatewayHttpResults.ToHttpResult(result);
            });

        MapReadCompatibilityEndpoints(guardedRoutes);
        return app;
    }

    public static WebApplication MapChatBotProjectionSubscriptionCompatibilityEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The pubsub/topic/dead-letter literals live in ChatBotProjectionSubscriptionDefaults, not as unshared
        // fallbacks here: this call site previously re-hardcoded the same strings the Aspire module declares as
        // constants, so the two copies could drift with nothing failing.
        ChatBotProjectionSubscriptionBinding binding = ChatBotProjectionSubscriptionDefaults.Resolve(app.Configuration);
        string pubSubName = binding.PubSubName;
        string topic = binding.Topic;
        string deadLetterTopic = binding.DeadLetterTopic;
        _ = app.MapSubscribeHandler().RequireEventStoreSidecarChannel();

        // Dapr's subscribe handler keeps only the first default route per pub/sub topic, so one fan-out route carries
        // the topic subscription and runs every projection family. The family routes stay mapped and sidecar-guarded
        // without subscriptions of their own.
        _ = app.MapChatBotProjectionFanOutEndpoints(pubSubName, topic, deadLetterTopic);
        _ = app.MapGovernedOperationProjectionEndpoints();
        _ = app.MapMailboxIntakeProjectionEndpoints();
        _ = app.MapAssociationProjectionEndpoints();
        _ = app.MapParticipantResolutionProjectionEndpoints();
        _ = app.MapAiOutcomeProjectionEndpoints();
        _ = app.MapTaskIntentProjectionEndpoints();
        _ = app.MapApprovalProjectionEndpoints();

        // The fan-out subscription above routes poison messages to deadLetterTopic. Drain it: without a
        // subscriber those messages accumulate in Redis with nothing observing or alerting on them.
        _ = app.MapChatBotDeadLetterProjectionEndpoints(pubSubName, deadLetterTopic);

        return app;
    }

    private static void MapReadCompatibilityEndpoints(IEndpointRouteBuilder app)
    {
        _ = app.MapGet("/api/v1/admin/review-queues/{family}/summary",
            (string family, HttpContext http, IServiceProvider services, IChatBotProblemDetailsFactory problems, CancellationToken token)
                => ExecuteReadQueryAsync("queue:" + family, ChatBotReadQueryTypes.AdminQueueSummary,
                    new GetAdminQueueSummary("queue:" + family, AdminScope.SeeOnly, http.GetCorrelationContext().CorrelationId, 0),
                    http, services, problems, token)).RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        _ = app.MapGet("/api/v1/projects/{projectId}/review-queues/{family}",
            (string projectId, string family, string? sourceStreamId, HttpContext http, IServiceProvider services,
                IChatBotProblemDetailsFactory problems, CancellationToken token)
                => OperationalQueueFamilies.TryFromWireValue(family, out var parsed) && OperationalQueueFamilies.ToWireValue(parsed) == family
                    ? ExecuteReadQueryAsync(projectId, ChatBotReadQueryTypes.QueueItems, new GetProjectReviewQueue(projectId, parsed, sourceStreamId),
                        http, services, problems, token)
                    : Task.FromResult(Denied(http.GetCorrelationContext(), problems, ChatBotAuthorizationReasonCodes.SafeNotFound)))
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        _ = app.MapGet("/api/v1/review-queues/{family}/items/{itemRef}",
            (string family, string itemRef, long sourceVersion, string? revision, HttpContext http, IServiceProvider services, IChatBotProblemDetailsFactory problems, CancellationToken token)
                => OperationalQueueFamilies.TryFromWireValue(family, out var parsed) && OperationalQueueFamilies.ToWireValue(parsed) == family
                    ? ExecuteReadQueryAsync(itemRef, ChatBotReadQueryTypes.QueueItemDetail, new GetOperationalQueueItemDetail(parsed, "queue:" + family, itemRef, sourceVersion, revision),
                        http, services, problems, token)
                    : Task.FromResult(Denied(http.GetCorrelationContext(), problems, ChatBotAuthorizationReasonCodes.SafeNotFound)))
            .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
        _ = app.MapGet(
            "/api/v1/associations/{associationId}/routing-status",
            async (
                string associationId,
                string? intakeId,
                string? projectId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!AssociationWorkflowId.TryParse(associationId, out AssociationWorkflowId parsedAssociationId) ||
                    (intakeId is not null && (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsedIntakeId) ||
                        !string.Equals(parsedIntakeId.Value, intakeId, StringComparison.Ordinal) ||
                        string.Equals(parsedIntakeId.Value, parsedAssociationId.Value, StringComparison.Ordinal))) ||
                    (projectId is not null && !ProjectConversationKeySegment.IsSafeProjectId(projectId)))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    parsedAssociationId.Value,
                    ChatBotReadQueryTypes.AssociationRoutingStatus,
                    new AssociationRoutingStatusQuery(associationId, correlationContext.TaskId, intakeId, projectId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/projects/{projectId}/conversation",
            async (
                string projectId,
                string? cursor,
                int? pageSize,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!ProjectConversationKeySegment.IsSafeProjectId(projectId))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteProjectConversationQueryAsync(
                    projectId,
                    new ProjectConversationQuery(projectId, cursor, pageSize ?? 25, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/projects/{projectId}/task-intents/{taskIntentId}",
            async (
                string projectId,
                string taskIntentId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!AuditMetadata.IsSafeStableIdentifier(projectId) ||
                    !AuditMetadata.IsSafeStableIdentifier(taskIntentId))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    projectId,
                    ChatBotReadQueryTypes.TaskIntentReview,
                    new TaskIntentReviewQuery(projectId, taskIntentId, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/operations/{operationId}",
            async (
                string operationId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!ChatBotIdentity.IsValidUlid(operationId))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    operationId,
                    ChatBotReadQueryTypes.OperationStatus,
                    new OperationStatusQuery(operationId, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/operations/{operationId}/audit-history",
            async (
                string operationId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!ChatBotIdentity.IsValidUlid(operationId))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    operationId,
                    ChatBotReadQueryTypes.OperationAuditHistory,
                    new OperationAuditHistoryQuery(operationId, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/governed-operations/{noteId}",
            async (
                string noteId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!ChatBotIdentity.IsValidUlid(noteId))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    noteId,
                    ChatBotReadQueryTypes.GovernedOperation,
                    new GovernedOperationQuery(noteId, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapPost(
            "/api/v1/compliance/audit/search",
            async (
                ComplianceAuditQueryFilters? query,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                return await ExecuteReadQueryAsync(
                    query?.QueryRef ?? ChatBotReadQueryTypes.ComplianceAuditSearch,
                    ChatBotReadQueryTypes.ComplianceAuditSearch,
                    new ComplianceAuditSearchQuery(query, correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/compliance/audit/{auditRecordRef}",
            async (
                string auditRecordRef,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!ComplianceAdministrationSchema.IsSafeComplianceToken(auditRecordRef))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    auditRecordRef,
                    ChatBotReadQueryTypes.ComplianceAuditDetail,
                    new ComplianceAuditDetailQuery(
                        auditRecordRef,
                        correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/mailbox-sources/{intakeId}",
            async (
                string intakeId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problemDetailsFactory,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
                if (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsedIntakeId) ||
                    !string.Equals(parsedIntakeId.Value, intakeId, StringComparison.Ordinal))
                {
                    return CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                        problemDetailsFactory.CreateAuthorizationProblem(
                            ChatBotAuthorizationReasonCodes.SafeNotFound,
                            correlationContext.CorrelationId,
                            correlationContext.TaskId)));
                }

                return await ExecuteReadQueryAsync(
                    parsedIntakeId.Value,
                    ChatBotReadQueryTypes.MailboxSourceRecord,
                    new MailboxSourceRecordQuery(
                        parsedIntakeId.Value,
                        correlationContext.TaskId),
                    httpContext,
                    serviceProvider,
                    problemDetailsFactory,
                    cancellationToken).ConfigureAwait(false);
            });
        _ = app.MapGet(
            "/api/v1/mailbox-sources/{intakeId}/association-context",
            (string intakeId,
                HttpContext httpContext,
                IServiceProvider serviceProvider,
                IChatBotProblemDetailsFactory problems,
                CancellationToken cancellationToken) =>
            {
                ChatBotCorrelationContext correlation = httpContext.GetCorrelationContext();
                return MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsed) &&
                    string.Equals(parsed.Value, intakeId, StringComparison.Ordinal)
                    ? ExecuteReadQueryAsync(
                        parsed.Value,
                        ChatBotReadQueryTypes.MailboxAssociationContext,
                        new MailboxAssociationContextQuery(parsed.Value, correlation.TaskId),
                        httpContext,
                        serviceProvider,
                        problems,
                        cancellationToken)
                    : Task.FromResult(Denied(correlation, problems, ChatBotAuthorizationReasonCodes.SafeNotFound));
            });
    }

    private static async Task<IResult> ExecuteReadQueryAsync(
        string aggregateId,
        string queryType,
        object payload,
        HttpContext httpContext,
        IServiceProvider serviceProvider,
        IChatBotProblemDetailsFactory problemDetailsFactory,
        CancellationToken cancellationToken)
    {
        QueryResult result = await DispatchReadQueryAsync(
            aggregateId,
            queryType,
            payload,
            httpContext,
            serviceProvider,
            cancellationToken)
            .ConfigureAwait(false);
        if (result.Success)
        {
            return Results.Bytes(result.PayloadBytes ?? [], contentType: "application/json");
        }

        ChatBotCorrelationContext correlation = httpContext.GetCorrelationContext();
        return result.ErrorMessage == QueryAdapterFailureReason.SerializationFailure
            ? CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
                problemDetailsFactory.CreateInternalFailure(correlation.CorrelationId, correlation.TaskId)))
            : Denied(correlation, problemDetailsFactory, result.ErrorMessage ?? ChatBotAuthorizationReasonCodes.SafeNotFound);
    }

    private static async Task<IResult> ExecuteProjectConversationQueryAsync(
        string projectId,
        ProjectConversationQuery payload,
        HttpContext httpContext,
        IServiceProvider serviceProvider,
        IChatBotProblemDetailsFactory problemDetailsFactory,
        CancellationToken cancellationToken)
    {
        QueryResult result = await DispatchReadQueryAsync(
            projectId,
            ChatBotReadQueryTypes.ProjectConversation,
            payload,
            httpContext,
            serviceProvider,
            cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
        {
            return Denied(httpContext.GetCorrelationContext(), problemDetailsFactory, result.ErrorMessage ?? ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ProjectConversationResponse? response = JsonSerializer.Deserialize<ProjectConversationResponse>(result.PayloadBytes ?? [], Program.QueryJsonOptions);
        return response is null
            ? Denied(httpContext.GetCorrelationContext(), problemDetailsFactory, ChatBotAuthorizationReasonCodes.SafeNotFound)
            : ChatBotReadQueryResultMapper.ProjectConversationHttpResult(httpContext, response);
    }

    private static async Task<QueryResult> DispatchReadQueryAsync(
        string aggregateId,
        string queryType,
        object payload,
        HttpContext httpContext,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        ChatBotCorrelationContext correlationContext = httpContext.GetCorrelationContext();
        if (!ChatBotReadAuthorization.TryResolveTenant(httpContext.User, out string? tenantId, out string? userId, out string reasonCode))
        {
            if (serviceProvider.GetService<ChatBotAttemptRecorder>() is { } attempts)
            {
                _ = ChatBotRequestContextResolver.TryResolve(httpContext.User, ChatBotSurfaceOrigin.Api, out ChatBotRequestContext? actor, out _);
                _ = await attempts.RecordAsync(actor?.IsMachine == true ? ChatBotAttemptKind.ServiceClientFailure :
                    ChatBotAttemptKind.RestrictedReadDenied, actor, queryType, reasonCode,
                    correlationContext.CorrelationId, cancellationToken).ConfigureAwait(false);
            }
            return QueryResult.Failure(ChatBotReadAuthorization.ReadDenialReason(reasonCode));
        }

        QueryEnvelope envelope = new(
            tenantId!,
            ChatBotReadQueryTypes.Domain,
            aggregateId,
            queryType,
            JsonSerializer.SerializeToUtf8Bytes(payload, Program.QueryJsonOptions),
            correlationContext.CorrelationId,
            userId!);
        return await DomainQueryDispatcher.ExecuteAsync(serviceProvider, envelope, cancellationToken).ConfigureAwait(false);
    }

    private static IResult Denied(
        ChatBotCorrelationContext correlationContext,
        IChatBotProblemDetailsFactory problemDetailsFactory,
        string reasonCode)
        => CommandGatewayHttpResults.ToHttpResult(ChatBotGatewayResult.Denied(
            reasonCode == AuditFailureReasonCodes.AuditUnavailable
                ? problemDetailsFactory.CreateAuditUnavailable(correlationContext.CorrelationId, correlationContext.TaskId)
                : problemDetailsFactory.CreateAuthorizationProblem(reasonCode, correlationContext.CorrelationId, correlationContext.TaskId)));

    private static ChatBotSurfaceOrigin ResolveSurfaceOrigin(string? declaredOrigin, HttpContext httpContext)
    {
        string? declared = declaredOrigin;
        if (string.IsNullOrWhiteSpace(declared)
            && httpContext.Request.Headers.TryGetValue("X-Hexalith-Surface-Origin", out Microsoft.Extensions.Primitives.StringValues header)
            && header.Count == 1)
        {
            declared = header[0];
        }

        return ChatBotSurfaceOrigins.FromWireValueOrDefault(declared);
    }

    private static string? ResolveReplayRunId(HttpContext httpContext)
    {
        if (httpContext.Request.Headers.TryGetValue("X-Hexalith-Replay-Run-Id", out Microsoft.Extensions.Primitives.StringValues header)
            && header.Count == 1)
        {
            return AuditMetadata.SafeOptionalToken(header[0]);
        }

        return null;
    }
}
