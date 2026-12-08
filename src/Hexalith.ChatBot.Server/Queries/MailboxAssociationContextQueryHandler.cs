using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Routing;
using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Routing;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>Serves only human-authorized, existence-neutral mailbox association point status.</summary>
[EventStoreDomain(MailboxAssociationProjectionBinding.Domain)]
internal sealed class MailboxAssociationContextQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    MailboxAssociationContextReader contextReader,
    ChatBotAttemptRecorder? attempts = null)
    : ChatBotReadQueryHandler<MailboxAssociationContextQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    /// <summary>Declares the protected SDK query receiver without exposing any machine operation.</summary>
    public static RouteContractDeclaration CatalogDeclaration { get; } =
        ChatBotCatalogDeclarations.Query(ChatBotReadQueryTypes.MailboxAssociationContext, typeof(MailboxAssociationContextQueryHandler));

    /// <inheritdoc/>
    public override string QueryType => ChatBotReadQueryTypes.MailboxAssociationContext;

    /// <inheritdoc/>
    protected override async Task<QueryResult> ExecuteAsync(QueryEnvelope query, MailboxAssociationContextQuery request,
        ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken)
    {
        if (principal.Context.ActorClass != "human" || query.AggregateId != request.IntakeId ||
            !MailboxAssociationProjectionBinding.IsIntakeId(request.IntakeId))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        var (status, _) = await contextReader.ReadAsync(query.TenantId, request.IntakeId, query.CorrelationId, cancellationToken).ConfigureAwait(false);
        return status is null ? QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound)
            : Payload(status, MailboxAssociationContextView.CurrentSchema);
    }
}
