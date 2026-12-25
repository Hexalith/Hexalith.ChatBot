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

internal sealed class TaskIntentReviewQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    IProjectConversationProjectionStore projectionStore,
    IMailboxMessageContentSource messageContentSource, ChatBotAttemptRecorder? attempts = null,
    ICorrectedContextReadinessPolicy? correctedContextReadiness = null)
    : ChatBotReadQueryHandler<TaskIntentReviewQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.TaskIntentReview, typeof(TaskIntentReviewQueryHandler));

    public override string QueryType => ChatBotReadQueryTypes.TaskIntentReview;

    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, TaskIntentReviewQuery request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        if (!AuditMetadata.IsSafeStableIdentifier(request.ProjectId) ||
            !AuditMetadata.IsSafeStableIdentifier(request.TaskIntentId))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        TaskIntentRecord? record = await projectionStore
            .GetTaskIntentAsync(query.TenantId, request.ProjectId, request.TaskIntentId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        async ValueTask<bool> CorrectionBlockedAsync()
            => correctedContextReadiness is not null && !(await correctedContextReadiness
                .EvaluateProjectAsync(query.TenantId, request.ProjectId, cancellationToken)
                .ConfigureAwait(false)).IsUsable;

        QueryResult Stale() => Payload(ChatBotReadQueryResultMapper.TaskIntentReviewUnavailable(
            request.ProjectId, request.TaskIntentId, TaskIntentReasonCodes.StaleCorrectedContext, query.CorrelationId),
            "chatbot.task-intent-review.v1");

        if (record.ConversionReadinessBlocked || await CorrectionBlockedAsync().ConfigureAwait(false))
        {
            return Stale();
        }

        RequireCurrentAuthority(principal);
        MailboxMessageContentResult source = await messageContentSource
            .GetAsync(query.TenantId, request.ProjectId, record.SourceMessageId, cancellationToken)
            .ConfigureAwait(false);
        RequireCurrentAuthority(principal);
        if (await CorrectionBlockedAsync().ConfigureAwait(false))
        {
            return Stale();
        }

        return !source.Available || string.IsNullOrWhiteSpace(source.Content)
            ? Payload(ChatBotReadQueryResultMapper.TaskIntentReviewUnavailable(request.ProjectId, request.TaskIntentId, source.ReasonCode, query.CorrelationId), "chatbot.task-intent-review.v1")
            : Payload(ChatBotReadQueryResultMapper.BuildTaskIntentReview(record, source, query.CorrelationId), "chatbot.task-intent-review.v1");
    }
}
