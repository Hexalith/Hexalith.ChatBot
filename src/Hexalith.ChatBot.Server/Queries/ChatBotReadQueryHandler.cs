using System.Text.Json;

using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>Mandatory authorization boundary shared by HTTP and SDK reads.</summary>
internal abstract class ChatBotReadQueryHandler<TRequest>(ChatBotRequestContextResolver contextResolver, ChatBotRequestAuthorizer authorizer, ChatBotAttemptRecorder? attempts = null) : IDomainQueryHandler
{
    /// <summary>Canonical query payload serializer.</summary>
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    /// <summary>The mandatory shared authority boundary for project-specific detail.</summary>
    protected ChatBotRequestAuthorizer RequestAuthorizer => authorizer;
    /// <summary>The separate attempt recorder for audit-required reads.</summary>
    protected ChatBotAttemptRecorder? AttemptRecorder => attempts;
    /// <inheritdoc/>
    public string Domain => ChatBotReadQueryTypes.Domain;
    /// <inheritdoc/>
    public abstract string QueryType { get; }

    /// <inheritdoc/>
    public async Task<QueryResult> ExecuteAsync(QueryEnvelope query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ChatBotRequestContext? context = contextResolver.ResolveQuery(query);
        if (context is null || query.Domain != Domain || query.QueryType != QueryType || query.TenantId != context.TenantId || query.UserId != context.SubjectId)
        {
            return await DenyReadAsync().ConfigureAwait(false);
        }

        TRequest? request;
        JsonElement original;
        try
        {
            using JsonDocument document = JsonDocument.Parse(query.Payload);
            original = document.RootElement.Clone();
            if (HasDuplicateCaseInsensitiveProperty(original))
            {
                return await DenyReadAsync().ConfigureAwait(false);
            }

            request = original.Deserialize<TRequest>(JsonOptions);
        }
        catch (JsonException)
        {
            return await DenyReadAsync().ConfigureAwait(false);
        }

        if (request is null)
        {
            return await DenyReadAsync().ConfigureAwait(false);
        }

        ChatBotAuthorityDecision decision = await authorizer.AuthorizeAsync(context, QueryType, true, original, cancellationToken).ConfigureAwait(false);
        if (!decision.IsAllowed)
        {
            return await DenyReadAsync(decision.ReasonCode).ConfigureAwait(false);
        }

        QueryEnvelope bound = new(context.TenantId!, Domain, query.AggregateId, QueryType, query.Payload, query.CorrelationId, context.SubjectId);
        try
        {
            RequireCurrentAuthority(decision.Principal!);
            QueryResult result = await ExecuteAsync(bound, request, decision.Principal!, cancellationToken).ConfigureAwait(false);
            QueryResult final = FinalizeResult(result, decision.Principal!);
            return final.ErrorMessage == ChatBotAuthorizationReasonCodes.SafeNotFound
                ? await DenyReadAsync().ConfigureAwait(false) : final;
        }
        catch (ChatBotAuthorityLapsedException)
        {
            return await DenyReadAsync(ChatBotAuthorizationReasonCodes.AuthorizationDenied).ConfigureAwait(false);
        }

        // The handler's neutral failure is inconclusive. Keep the actual authorization decision internally
        // only when one was made, and leave the public outcome existence-neutral in every case.
        async ValueTask<QueryResult> DenyReadAsync(string reason = ChatBotAuthorizationReasonCodes.SafeNotFound)
        {
            if (attempts is not null)
            {
                _ = await attempts.RecordAsync(context?.IsMachine == true ? ChatBotAttemptKind.ServiceClientFailure :
                    ChatBotAttemptKind.RestrictedReadDenied, context, QueryType,
                    reason, query.CorrelationId, cancellationToken).ConfigureAwait(false);
            }
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }
    }

    /// <summary>Stops subsequent protected reads when retained authority lapses.</summary>
    protected void RequireCurrentAuthority(ChatBotAuthorityPrincipal principal)
    {
        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
    }

    /// <summary>Revalidates retained authority at final disclosure.</summary>
    protected virtual QueryResult FinalizeResult(QueryResult result, ChatBotAuthorityPrincipal principal)
        => authorizer.IsCurrent(principal) ? result : QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);

    /// <summary>Serializes a successfully authorized response.</summary>
    protected static QueryResult Payload<T>(T payload, string projectionType)
        => QueryResult.FromPayload(JsonSerializer.SerializeToElement(payload, JsonOptions), projectionType);
    /// <summary>Executes only after trusted binding and current owner authorization.</summary>
    protected abstract Task<QueryResult> ExecuteAsync(QueryEnvelope query, TRequest request, ChatBotAuthorityPrincipal principal, CancellationToken cancellationToken);

    private static bool HasDuplicateCaseInsensitiveProperty(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name) || HasDuplicateCaseInsensitiveProperty(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (HasDuplicateCaseInsensitiveProperty(item))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }
}
