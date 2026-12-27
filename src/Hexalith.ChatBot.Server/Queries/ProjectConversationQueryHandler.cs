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
    EventStoreDomainDiagnostics? diagnostics = null,
    IMailboxMessageContentSource? messageContentSource = null)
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

            RequireCurrentAuthority(principal);
            IReadOnlyDictionary<string, EmailSourceContextEnrichment> emailEnrichments = await BuildEmailEnrichmentsAsync(
                query.TenantId,
                request.ProjectId,
                page,
                principal,
                correctedContextBlocked,
                cancellationToken).ConfigureAwait(false);
            RequireCurrentAuthority(principal);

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
                correctedContextBlocked,
                emailEnrichments);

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

    private async Task<IReadOnlyDictionary<string, EmailSourceContextEnrichment>> BuildEmailEnrichmentsAsync(
        string tenantId,
        string projectId,
        ProjectConversationPage page,
        ChatBotAuthorityPrincipal principal,
        bool correctedContextBlocked,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ProjectConversationItemView> authoritative = page.AuthoritativeItems ?? page.Items;
        HashSet<(string AssociationId, long SourceVersion)> priorCorrections = authoritative
            .Where(item => item.PriorProjectId == projectId && item.CorrectedProjectId != projectId)
            .Select(static item => (item.AssociationId, item.SourceVersion))
            .ToHashSet();

        Dictionary<string, EmailSourceContextEnrichment> enrichments = new(StringComparer.Ordinal);
        foreach (ProjectConversationItemView item in page.Items)
        {
            if (item.Kind != ProjectConversationItemKind.EmailDerived)
            {
                continue;
            }

            DateTimeOffset observedAt = item.SourceCapturedAtUtc ?? item.SourceReceivedAtUtc ?? item.OccurredAt;
            string? metadataMediaType = EmailContentSanitizer.SanitizeMediaType(item.SourceContentMediaType);

            if (string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.Unauthorized,
                    SourceEvidenceFreshness.Stale,
                    observedAt,
                    SuppressSensitiveMetadata: true);
                continue;
            }

            if (string.Equals(item.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.Redacted,
                    SourceEvidenceFreshness.Fresh,
                    observedAt,
                    SuppressSensitiveMetadata: true);
                continue;
            }

            if (string.Equals(item.RedactionState, "audit_only", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.AuditOnly,
                    SourceEvidenceFreshness.Fresh,
                    observedAt,
                    SuppressSensitiveMetadata: true);
                continue;
            }

            if (string.Equals(item.RedactionState, "unavailable", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.Unavailable,
                    SourceEvidenceFreshness.Stale,
                    observedAt,
                    SuppressSensitiveMetadata: true);
                continue;
            }

            bool isStaleContext = correctedContextBlocked ||
                item.IsCorrectedContextStale == true ||
                item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
                ProjectConversationItemView.IsSupersededPriorProject(item, projectId, null) ||
                priorCorrections.Contains((item.AssociationId, item.SourceVersion));
            if (isStaleContext)
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.Stale,
                    SourceEvidenceFreshness.Stale,
                    observedAt,
                    ContentMediaType: metadataMediaType);
                continue;
            }

            string? sourceMessageKey = !string.IsNullOrWhiteSpace(item.SourceProviderMessageId)
                ? item.SourceProviderMessageId
                : item.IntakeId;
            if (messageContentSource is null || string.IsNullOrWhiteSpace(sourceMessageKey))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.MetadataOnly,
                    SourceEvidenceFreshness.Fresh,
                    observedAt,
                    ContentMediaType: metadataMediaType);
                continue;
            }

            MailboxMessageContentResult result;
            try
            {
                result = await messageContentSource
                    .GetAsync(tenantId, projectId, sourceMessageKey, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransientDependencyFailure(ex, cancellationToken))
            {
                enrichments[item.ItemId] = new EmailSourceContextEnrichment(
                    EmailSourceContentState.Unavailable,
                    SourceEvidenceFreshness.Stale,
                    observedAt,
                    ContentMediaType: metadataMediaType);
                continue;
            }

            RequireCurrentAuthority(principal);
            enrichments[item.ItemId] = MapEmailContentResult(result, observedAt, metadataMediaType);
        }

        return enrichments;
    }

    private static EmailSourceContextEnrichment MapEmailContentResult(
        MailboxMessageContentResult result,
        DateTimeOffset defaultObservedAt,
        string? metadataMediaType)
    {
        EmailSourceContentState state = ResolveContentState(result);
        DateTimeOffset observedAt = result.ObservedAtUtc ?? defaultObservedAt;
        SourceEvidenceFreshness freshness = result.Freshness ?? (state is EmailSourceContentState.Stale or EmailSourceContentState.Unavailable or EmailSourceContentState.Unauthorized
            ? SourceEvidenceFreshness.Stale
            : SourceEvidenceFreshness.Fresh);

        if (state != EmailSourceContentState.Available)
        {
            bool suppressSensitive = state is EmailSourceContentState.Unauthorized or EmailSourceContentState.Redacted or EmailSourceContentState.AuditOnly;
            return new EmailSourceContextEnrichment(
                state,
                freshness,
                observedAt,
                ContentMediaType: suppressSensitive ? null : metadataMediaType,
                SuppressSensitiveMetadata: suppressSensitive);
        }

        string? mediaType = EmailContentSanitizer.SanitizeMediaType(result.ContentType) ?? metadataMediaType;
        string? sender = EmailContentSanitizer.SanitizeSingleLine(result.SenderDisplay, EmailContentSanitizer.MaxSenderOrRecipientLength);
        string[]? recipients = result.AuthorizedRecipients?
            .Select(static r => EmailContentSanitizer.SanitizeSingleLine(r, EmailContentSanitizer.MaxSenderOrRecipientLength))
            .Where(static r => !string.IsNullOrWhiteSpace(r))
            .Select(static r => r!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (recipients is { Length: 0 })
        {
            recipients = null;
        }

        string? subject = EmailContentSanitizer.SanitizeSingleLine(result.Subject, EmailContentSanitizer.MaxSubjectLength);
        string? body = EmailContentSanitizer.SanitizeBody(result.Content, mediaType);
        bool hasAnyPermittedContent = sender is not null || recipients is not null || subject is not null || body is not null;

        return new EmailSourceContextEnrichment(
            hasAnyPermittedContent ? EmailSourceContentState.Available : EmailSourceContentState.MetadataOnly,
            freshness,
            observedAt,
            SenderDisplay: sender,
            Recipients: recipients,
            SubjectContext: subject,
            BodyContext: body,
            ContentMediaType: mediaType);
    }

    private static EmailSourceContentState ResolveContentState(MailboxMessageContentResult result)
    {
        if (result.ContentState is { } explicitState)
        {
            return explicitState;
        }

        if (string.Equals(result.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "authorization_denied", StringComparison.OrdinalIgnoreCase))
        {
            return EmailSourceContentState.Unauthorized;
        }

        if (string.Equals(result.RedactionState, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.RedactionState, "audit-only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "audit-only", StringComparison.OrdinalIgnoreCase))
        {
            return EmailSourceContentState.AuditOnly;
        }

        if (string.Equals(result.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, TaskIntentReasonCodes.RedactedSource, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "redacted", StringComparison.OrdinalIgnoreCase))
        {
            return EmailSourceContentState.Redacted;
        }

        if (string.Equals(result.ReasonCode, TaskIntentReasonCodes.StaleCorrectedContext, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.ReasonCode, "stale", StringComparison.OrdinalIgnoreCase))
        {
            return EmailSourceContentState.Stale;
        }

        if (!result.Available ||
            string.Equals(result.RedactionState, "unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return EmailSourceContentState.Unavailable;
        }

        return EmailSourceContentState.Available;
    }

    private static string CursorScope(string tenantId, string projectId)
        => QueryCursorScope.Create()
            .Add("tenant", tenantId)
            .Add("project", projectId)
            .Add("query", ChatBotReadQueryTypes.ProjectConversation)
            .Build();
}
