using System.Diagnostics;

using Dapr;

using Grpc.Core;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.IntentDetection;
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
    IMailboxMessageContentSource? messageContentSource = null,
    IParticipantDisplayDirectory? participantDisplayDirectory = null,
    MailboxAssociationSourceReader? mailboxSource = null,
    ITaskIntentDetector? taskIntentDetector = null,
    IAiSummaryContentSource? aiSummaryContentSource = null,
    IA5ProviderGateEvaluator? a5ProviderGateEvaluator = null)
    : ChatBotReadQueryHandler<ProjectConversationQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    private const string ReadActivityName = "chatbot.project_conversation.read";
    private const string TenantSafeScopeToken = "tenant-project-conversation";
    private readonly ISystemClock _clock = clock ?? new SystemClock();
    private readonly IChatBotMetrics _metrics = metrics ?? NullChatBotMetrics.Instance;
    private readonly IAiSummaryContentSource _aiSummaryContentSource = aiSummaryContentSource ?? UnavailableAiSummaryContentSource.Instance;
    private readonly IA5ProviderGateEvaluator _a5ProviderGateEvaluator = a5ProviderGateEvaluator ?? OpenA5ProviderGateEvaluator.Instance;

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
            var (annotations, denied) = await ReadAnnotationsAsync(query.TenantId, request.ProjectId, page, principal,
                correctedContextBlocked, cancellationToken).ConfigureAwait(false);
            RequireCurrentAuthority(principal);
            if (denied.Count > 0)
            {
                bool Permitted(ProjectConversationItemView row) => !denied.Contains((row.AssociationId, row.IntakeId));
                page = page with
                {
                    Items = page.Items.Where(Permitted).ToArray(),
                    AuthoritativeItems = page.AuthoritativeItems?.Where(Permitted).ToArray(),
                    LatestItem = page.LatestItem is { } latestRow && Permitted(latestRow) ? latestRow : null,
                };
                aiContextPackageItems = aiContextPackageItems.Where(Permitted).ToArray();
            }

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
            IReadOnlyDictionary<string, ParticipantAttributionEnrichment> participantEnrichments = await BuildParticipantEnrichmentsAsync(
                query.TenantId,
                request.ProjectId,
                page,
                principal,
                correctedContextBlocked,
                nowUtc,
                cancellationToken).ConfigureAwait(false);
            RequireCurrentAuthority(principal);
            IReadOnlyDictionary<string, TaskIntentClassificationEnrichment> intentEnrichments = BuildIntentEnrichments(
                query.TenantId,
                request.ProjectId,
                page,
                emailEnrichments,
                correctedContextBlocked,
                nowUtc);
            RequireCurrentAuthority(principal);
            IReadOnlyDictionary<string, AiSummaryReadEnrichment> aiSummaryEnrichments = await BuildAiSummaryEnrichmentsAsync(
                query.TenantId,
                request.ProjectId,
                page,
                principal,
                denied,
                correctedContextBlocked,
                nowUtc,
                cancellationToken).ConfigureAwait(false);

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
                emailEnrichments,
                participantEnrichments,
                annotations,
                principal.HasAdminScope("compliance"),
                intentEnrichments,
                aiSummaryEnrichments);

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

    private async Task<(Dictionary<string, IReadOnlyList<ProjectConversationReviewHistoryEntry>> Notes,
        HashSet<(string Association, string Intake)> Denied)> ReadAnnotationsAsync(
        string tenantId, string projectId, ProjectConversationPage page, ChatBotAuthorityPrincipal principal,
        bool blocked, CancellationToken cancellationToken)
    {
        Dictionary<string, IReadOnlyList<ProjectConversationReviewHistoryEntry>> result = new(StringComparer.Ordinal);
        HashSet<(string Association, string Intake)> denied = [];
        if (mailboxSource is null || principal.Context.IsMachine || principal.Context.ActorClass != "human")
        {
            return (result, denied);
        }

        var requested = page.Items.Where(row => ConversationWorkflowHistory.Visible(row) &&
            ConversationWorkflowHistory.Subject(row).Family == "association").Select(row => row.AssociationId).ToHashSet();
        var decisions = (page.AuthoritativeItems ?? page.Items).Where(row => row.TenantId == tenantId &&
            row.ProjectId == projectId && requested.Contains(row.AssociationId) && row.SourceProvenance != "ui-composer" &&
            row.Kind == ProjectConversationItemKind.SystemDecision && ConversationWorkflowHistory.Visible(row));
        foreach (var row in decisions.DistinctBy(row => (row.AssociationId, row.IntakeId)))
        {
            RequireCurrentAuthority(principal);
            var association = await RequestAuthorizer.AuthorizeAsync(principal.Context,
                ChatBotReadQueryTypes.AssociationRoutingStatus, true,
                new AssociationRoutingStatusQuery(row.AssociationId, null, row.IntakeId, projectId), cancellationToken).ConfigureAwait(false);
            if (association.Principal is not { } exactAssociation)
            {
                denied.Add((row.AssociationId, row.IntakeId));
                continue;
            }

            principal.RetainValidatedPrincipal(exactAssociation);
            RequireCurrentAuthority(principal);
            var intake = await RequestAuthorizer.AuthorizeAsync(principal.Context, ChatBotReadQueryTypes.MailboxAssociationContext,
                true, new MailboxAssociationContextQuery(row.IntakeId), cancellationToken).ConfigureAwait(false);
            if (intake.Principal is not { } exactIntake)
            {
                denied.Add((row.AssociationId, row.IntakeId));
                continue;
            }

            principal.RetainValidatedPrincipal(exactIntake);
            RequireCurrentAuthority(principal);
            if (blocked)
            {
                continue;
            }

            var scope = await mailboxSource.ReadRoutingScopeAsync(tenantId, row.AssociationId, cancellationToken).ConfigureAwait(false);
            if (scope?.IntakeId != row.IntakeId || scope?.ExplanationContext is not { Notes.Count: > 0 } explanation)
            {
                continue;
            }

            List<ProjectConversationReviewHistoryEntry> permitted = [];
            foreach (var (entry, projects) in explanation.Notes)
            {
                if (projects.Contains(projectId, StringComparer.Ordinal) &&
                    await RequestAuthorizer.HasProjectAuthoritiesAsync(principal.Context, projects,
                        ChatBotReadQueryTypes.AssociationRoutingStatus, cancellationToken, principal).ConfigureAwait(false))
                {
                    permitted.Add(entry);
                }
            }

            result[row.AssociationId] = permitted;
        }

        return (result, denied);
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

    private static readonly HashSet<string> AllowedParticipantFieldRedactions = new(StringComparer.Ordinal)
    {
        "display-label",
        "party-id",
        "source-role",
        "evidence-reference",
        "evidence-fingerprint",
        "review-actions",
    };

    private static readonly string[] AllParticipantFieldRedactions =
    [
        "display-label",
        "party-id",
        "source-role",
        "evidence-reference",
        "evidence-fingerprint",
        "review-actions",
    ];

    private async Task<IReadOnlyDictionary<string, ParticipantAttributionEnrichment>> BuildParticipantEnrichmentsAsync(
        string tenantId,
        string projectId,
        ProjectConversationPage page,
        ChatBotAuthorityPrincipal principal,
        bool correctedContextBlocked,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ProjectConversationItemView> authoritative = page.AuthoritativeItems ?? page.Items;
        HashSet<(string AssociationId, long SourceVersion)> priorCorrections = authoritative
            .Where(item => item.PriorProjectId == projectId && item.CorrectedProjectId != projectId)
            .Select(static item => (item.AssociationId, item.SourceVersion))
            .ToHashSet();
        HashSet<(string AssociationId, string IntakeId)> priorEmails = ProjectConversationItemView
            .CurrentContextRows(authoritative)
            .Where(item => ProjectConversationItemView.IsSourceEmailEnrichableKind(item.Kind) &&
                priorCorrections.Contains((item.AssociationId, item.SourceVersion)))
            .Select(static item => (item.AssociationId, item.IntakeId))
            .ToHashSet();

        Dictionary<string, ParticipantAttributionEnrichment> enrichments = new(StringComparer.Ordinal);
        foreach (ProjectConversationItemView item in page.Items)
        {
            if (item.Kind != ProjectConversationItemKind.Participant)
            {
                continue;
            }

            DateTimeOffset defaultObservedAt = item.ProjectedAtUtc ?? item.OccurredAt;
            if (string.Equals(item.RedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.ParticipantRedactionState, "unauthorized", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = UnauthorizedParticipantEnrichment(defaultObservedAt);
                continue;
            }

            if (string.Equals(item.RedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.ParticipantRedactionState, "redacted", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.RedactionState, "audit_only", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.ParticipantRedactionState, "audit_only", StringComparison.OrdinalIgnoreCase))
            {
                enrichments[item.ItemId] = PreRedactedParticipantEnrichment(defaultObservedAt);
                continue;
            }

            bool isResolved = item.ParticipantStatus == ParticipantResolutionStatus.Resolved &&
                !string.IsNullOrWhiteSpace(item.PartyId) &&
                item.ParticipantDisplayKind is ProjectConversationParticipantDisplayKind.InternalParticipant
                    or ProjectConversationParticipantDisplayKind.ExternalParticipant;
            if (!isResolved)
            {
                bool isRestrictedProjection = item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.RestrictedParticipant;
                enrichments[item.ItemId] = isRestrictedProjection
                    ? UnauthorizedParticipantEnrichment(defaultObservedAt)
                    : new ParticipantAttributionEnrichment(
                        ParticipantDisplayState.Unavailable,
                        SourceEvidenceFreshness.Stale,
                        defaultObservedAt,
                        AuthorityPosture: "unresolved-no-authority",
                        AuthorityUnavailableReason: item.ParticipantStatus == ParticipantResolutionStatus.Quarantined
                            ? "participant-quarantined"
                            : item.ParticipantStatus == ParticipantResolutionStatus.Rejected
                                ? "participant-rejected"
                                : "unresolved-participant",
                        SafeActorLabel: string.Empty,
                        EffectiveActorKind: ProjectConversationActorKind.UnresolvedParticipant,
                        EffectiveDisplayKind: ProjectConversationParticipantDisplayKind.UnresolvedParticipant,
                        SuppressPartyId: true);
                continue;
            }

            bool isStaleContext = correctedContextBlocked ||
                item.IsCorrectedContextStale == true ||
                item.LifecycleState is LifecycleState.Correcting or LifecycleState.CorrectionDelayed ||
                ProjectConversationItemView.IsSupersededPriorProject(item, projectId, null) ||
                priorEmails.Contains((item.AssociationId, item.IntakeId));

            if (participantDisplayDirectory is null)
            {
                enrichments[item.ItemId] = BuildFallbackResolvedEnrichment(
                    item,
                    isStaleContext ? ParticipantDisplayState.Stale : ParticipantDisplayState.Unavailable,
                    SourceEvidenceFreshness.Stale,
                    defaultObservedAt,
                    isStaleContext ? "stale-participant-display" : "participant-display-unavailable");
                continue;
            }

            ParticipantDisplaySnapshot snapshot;
            try
            {
                snapshot = await participantDisplayDirectory
                    .GetSafeDisplayAsync(tenantId, item.PartyId!, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransientDependencyFailure(ex, cancellationToken))
            {
                enrichments[item.ItemId] = BuildFallbackResolvedEnrichment(
                    item,
                    ParticipantDisplayState.Unavailable,
                    SourceEvidenceFreshness.Stale,
                    nowUtc,
                    "participant-display-unavailable");
                continue;
            }

            RequireCurrentAuthority(principal);
            enrichments[item.ItemId] = MapParticipantDisplaySnapshot(item, snapshot, isStaleContext, defaultObservedAt);
        }

        return enrichments;
    }

    private static ParticipantAttributionEnrichment MapParticipantDisplaySnapshot(
        ProjectConversationItemView item,
        ParticipantDisplaySnapshot snapshot,
        bool isStaleContext,
        DateTimeOffset defaultObservedAt)
    {
        DateTimeOffset observedAt = snapshot.ObservedAtUtc ?? defaultObservedAt;
        string[] fieldRedactions = (snapshot.RedactedFields ?? [])
            .Where(static token => !string.IsNullOrWhiteSpace(token) && AllowedParticipantFieldRedactions.Contains(token))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static token => token, StringComparer.Ordinal)
            .ToArray();

        ParticipantDisplayState explicitState = snapshot.DisplayState ?? ResolveImplicitDisplayState(snapshot, fieldRedactions);
        if (explicitState == ParticipantDisplayState.Unauthorized)
        {
            return UnauthorizedParticipantEnrichment(observedAt);
        }

        if (snapshot.DisplayKind == ProjectConversationParticipantDisplayKind.UnresolvedParticipant &&
            snapshot.DisplayState is null)
        {
            return new ParticipantAttributionEnrichment(
                ParticipantDisplayState.Unavailable,
                SourceEvidenceFreshness.Stale,
                observedAt,
                AuthorityPosture: "unresolved-no-authority",
                AuthorityUnavailableReason: "unresolved-participant",
                SafeActorLabel: string.Empty,
                EffectiveActorKind: ProjectConversationActorKind.UnresolvedParticipant,
                EffectiveDisplayKind: ProjectConversationParticipantDisplayKind.UnresolvedParticipant,
                EffectiveParticipantRedactionState: "unavailable",
                EffectiveItemRedactionState: "unavailable",
                SuppressPartyId: true);
        }

        bool isExternal = item.ParticipantDisplayKind == ProjectConversationParticipantDisplayKind.ExternalParticipant ||
            snapshot.DisplayKind == ProjectConversationParticipantDisplayKind.ExternalParticipant;
        ProjectConversationParticipantDisplayKind effectiveDisplayKind = isExternal
            ? ProjectConversationParticipantDisplayKind.ExternalParticipant
            : ProjectConversationParticipantDisplayKind.InternalParticipant;
        ProjectConversationActorKind effectiveActorKind = isExternal
            ? ProjectConversationActorKind.ExternalParticipant
            : ProjectConversationActorKind.InternalParticipant;

        HashSet<string> redactedSet = new(fieldRedactions, StringComparer.Ordinal);
        if (explicitState == ParticipantDisplayState.Redacted && redactedSet.Count == 0)
        {
            _ = redactedSet.Add("display-label");
        }

        bool suppressDisplayLabel = redactedSet.Contains("display-label");
        bool suppressPartyId = redactedSet.Contains("party-id");
        bool suppressSourceRole = redactedSet.Contains("source-role");
        bool suppressEvidenceRef = redactedSet.Contains("evidence-reference");
        bool suppressEvidenceFingerprint = redactedSet.Contains("evidence-fingerprint");
        bool suppressReviewActions = redactedSet.Contains("review-actions");

        SourceEvidenceFreshness freshness = snapshot.Freshness ?? explicitState switch
        {
            ParticipantDisplayState.Stale or ParticipantDisplayState.Unavailable => SourceEvidenceFreshness.Stale,
            _ => SourceEvidenceFreshness.Fresh,
        };
        if (isStaleContext && freshness == SourceEvidenceFreshness.Fresh)
        {
            freshness = SourceEvidenceFreshness.Stale;
        }

        bool isStaleOrExpired = isStaleContext ||
            explicitState == ParticipantDisplayState.Stale ||
            freshness is SourceEvidenceFreshness.Stale or SourceEvidenceFreshness.Expired;

        string? sanitizedLabel = suppressDisplayLabel || isStaleOrExpired || explicitState == ParticipantDisplayState.Unavailable
            ? null
            : SanitizeParticipantDisplayLabel(snapshot.SafeDisplayLabel);

        ParticipantDisplayState effectiveState = explicitState switch
        {
            ParticipantDisplayState.Redacted => ParticipantDisplayState.Redacted,
            _ when redactedSet.Count > 0 => ParticipantDisplayState.Redacted,
            ParticipantDisplayState.Unavailable => ParticipantDisplayState.Unavailable,
            _ when isStaleOrExpired => ParticipantDisplayState.Stale,
            _ when !string.IsNullOrWhiteSpace(sanitizedLabel) => ParticipantDisplayState.Available,
            _ => ParticipantDisplayState.StableIdFallback,
        };

        string safeActorLabel = effectiveState == ParticipantDisplayState.Available && sanitizedLabel is not null
            ? sanitizedLabel
            : !suppressPartyId && !string.IsNullOrWhiteSpace(item.PartyId) && effectiveState is ParticipantDisplayState.StableIdFallback or ParticipantDisplayState.Stale or ParticipantDisplayState.Unavailable
                ? item.PartyId!
                : string.Empty;

        string authorityPosture;
        string? unavailableReason = null;
        if (effectiveState == ParticipantDisplayState.Redacted && suppressPartyId)
        {
            authorityPosture = "restricted-no-authority";
            unavailableReason = "participant-redacted";
        }
        else if (isStaleOrExpired)
        {
            authorityPosture = "stale-no-authority";
            unavailableReason = effectiveState == ParticipantDisplayState.Unavailable
                ? "participant-display-unavailable"
                : "stale-participant-display";
        }
        else if (effectiveState == ParticipantDisplayState.Unavailable)
        {
            authorityPosture = "stale-no-authority";
            unavailableReason = "participant-display-unavailable";
        }
        else if (isExternal)
        {
            authorityPosture = "non-authoritative-external";
            unavailableReason = "non-authoritative-actor";
        }
        else if (effectiveState == ParticipantDisplayState.Redacted)
        {
            authorityPosture = "non-authoritative-display";
            unavailableReason = "participant-redacted";
        }
        else
        {
            authorityPosture = "resolved-party";
        }

        string effectiveParticipantRedaction = redactedSet.Count > 0 || effectiveState == ParticipantDisplayState.Redacted
            ? "redacted"
            : effectiveState == ParticipantDisplayState.Unavailable
                ? "unavailable"
                : "metadata_only";

        string[]? sortedRedactions = redactedSet.Count > 0
            ? redactedSet.OrderBy(static token => token, StringComparer.Ordinal).ToArray()
            : null;

        return new ParticipantAttributionEnrichment(
            effectiveState,
            freshness,
            observedAt,
            authorityPosture,
            unavailableReason,
            safeActorLabel,
            effectiveActorKind,
            effectiveDisplayKind,
            effectiveParticipantRedaction,
            EffectiveItemRedactionState: effectiveParticipantRedaction,
            FieldRedactions: sortedRedactions,
            SuppressPartyId: suppressPartyId,
            SuppressSourceRole: suppressSourceRole,
            SuppressEvidenceReference: suppressEvidenceRef,
            SuppressEvidenceFingerprint: suppressEvidenceFingerprint,
            SuppressReviewActions: suppressReviewActions);
    }

    private static ParticipantDisplayState ResolveImplicitDisplayState(
        ParticipantDisplaySnapshot snapshot,
        string[] fieldRedactions)
    {
        if (snapshot.DisplayKind == ProjectConversationParticipantDisplayKind.RestrictedParticipant)
        {
            return ParticipantDisplayState.Unauthorized;
        }

        if (snapshot.DisplayKind == ProjectConversationParticipantDisplayKind.UnresolvedParticipant)
        {
            return ParticipantDisplayState.Unavailable;
        }

        if (fieldRedactions.Length > 0)
        {
            return ParticipantDisplayState.Redacted;
        }

        return string.IsNullOrWhiteSpace(snapshot.SafeDisplayLabel)
            ? ParticipantDisplayState.StableIdFallback
            : ParticipantDisplayState.Available;
    }

    private static ParticipantAttributionEnrichment PreRedactedParticipantEnrichment(DateTimeOffset observedAt)
        => new(
            ParticipantDisplayState.Redacted,
            SourceEvidenceFreshness.Fresh,
            observedAt,
            AuthorityPosture: "restricted-no-authority",
            AuthorityUnavailableReason: "participant-redacted",
            SafeActorLabel: string.Empty,
            EffectiveParticipantRedactionState: "redacted",
            EffectiveItemRedactionState: "redacted",
            FieldRedactions: AllParticipantFieldRedactions,
            SuppressPartyId: true,
            SuppressSourceRole: true,
            SuppressEvidenceReference: true,
            SuppressEvidenceFingerprint: true,
            SuppressReviewActions: true);

    private static ParticipantAttributionEnrichment BuildFallbackResolvedEnrichment(
        ProjectConversationItemView item,
        ParticipantDisplayState state,
        SourceEvidenceFreshness freshness,
        DateTimeOffset observedAt,
        string unavailableReason)
        => new(
            state,
            freshness,
            observedAt,
            AuthorityPosture: "stale-no-authority",
            AuthorityUnavailableReason: unavailableReason,
            SafeActorLabel: item.PartyId ?? string.Empty,
            EffectiveActorKind: item.ActorKind,
            EffectiveDisplayKind: item.ParticipantDisplayKind,
            EffectiveParticipantRedactionState: state == ParticipantDisplayState.Unavailable ? "unavailable" : "metadata_only",
            EffectiveItemRedactionState: state == ParticipantDisplayState.Unavailable ? "unavailable" : "metadata_only");

    private static ParticipantAttributionEnrichment UnauthorizedParticipantEnrichment(DateTimeOffset observedAt)
        => new(
            ParticipantDisplayState.Unauthorized,
            SourceEvidenceFreshness.Expired,
            observedAt,
            AuthorityPosture: "restricted-no-authority",
            AuthorityUnavailableReason: "participant-unauthorized",
            SafeActorLabel: string.Empty,
            EffectiveActorKind: ProjectConversationActorKind.RestrictedParticipant,
            EffectiveDisplayKind: ProjectConversationParticipantDisplayKind.RestrictedParticipant,
            EffectiveParticipantRedactionState: "unauthorized",
            EffectiveItemRedactionState: "unauthorized",
            FieldRedactions: AllParticipantFieldRedactions,
            SuppressPartyId: true,
            SuppressSourceRole: true,
            SuppressEvidenceReference: true,
            SuppressEvidenceFingerprint: true,
            SuppressReviewActions: true);

    private static string? SanitizeParticipantDisplayLabel(string? raw)
    {
        string? sanitized = EmailContentSanitizer.SanitizeSingleLine(raw, 120);
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        return sanitized;
    }

    private IReadOnlyDictionary<string, TaskIntentClassificationEnrichment> BuildIntentEnrichments(
        string tenantId,
        string projectId,
        ProjectConversationPage page,
        IReadOnlyDictionary<string, EmailSourceContextEnrichment> emailEnrichments,
        bool correctedContextBlocked,
        DateTimeOffset nowUtc)
    {
        Dictionary<string, TaskIntentClassificationEnrichment> results = new(StringComparer.Ordinal);
        TaskIntentDetectorArtifactDescriptor fallbackDescriptor = taskIntentDetector?.Descriptor ?? TaskIntentDetectorArtifactDescriptor.DefaultM0;

        foreach (ProjectConversationItemView item in page.Items)
        {
            if (item.Kind != ProjectConversationItemKind.EmailDerived)
            {
                continue;
            }

            _ = emailEnrichments.TryGetValue(item.ItemId, out EmailSourceContextEnrichment? emailEnrichment);
            long currentSourceVersion = item.SourceEmailVersion ?? item.SourceVersion;
            string? sourceMessageId = !string.IsNullOrWhiteSpace(item.SourceProviderMessageId)
                ? item.SourceProviderMessageId
                : item.IntakeId;
            string? canonicalSourceText = emailEnrichment is { ContentState: EmailSourceContentState.Available, SuppressSensitiveMetadata: false }
                ? ResolveCanonicalIntentSourceText(emailEnrichment)
                : null;
            bool isRestrictedSource = emailEnrichment?.SuppressSensitiveMetadata == true ||
                IsRestrictedIntentRedaction(item.RedactionState) ||
                item.IntentMarker is { EvaluationState: TaskIntentEvaluationState.Redacted } ||
                IsRestrictedIntentRedaction(item.IntentMarker?.RedactionState);

            if (isRestrictedSource)
            {
                TaskIntentMarkerView? marker = item.IntentMarker;
                results[item.ItemId] = new TaskIntentClassificationEnrichment(
                    Category: null,
                    EvaluationState: TaskIntentEvaluationState.Redacted,
                    ConfidenceScore: 0.0,
                    DetectorVersion: marker?.DetectorVersion ?? fallbackDescriptor.DetectorVersion,
                    DetectorArtifactId: marker?.DetectorArtifactId ?? fallbackDescriptor.ArtifactId,
                    EvaluatedAtUtc: marker?.EvaluatedAtUtc ?? nowUtc,
                    SourceMessageId: null,
                    SourceMessageVersion: currentSourceVersion,
                    EvidenceVersion: marker?.EvidenceVersion ?? currentSourceVersion,
                    SourceProvenance: marker?.SourceProvenance ?? item.SourceProvenance,
                    RedactionState: "redacted",
                    RetentionClass: marker?.RetentionClass ?? item.RetentionClass,
                    CorrelationId: marker?.CorrelationId ?? item.CorrelationId,
                    MessageCode: marker is not null
                        ? TaskIntentDetectorReasonCodes.RedactedSource
                        : "conversation_item_informational",
                    SafeGuidanceCode: TaskIntentSafeGuidanceCodes.RedactedSourceRestricted,
                    EvidenceOffsets: null,
                    SuppressDetectedIntent: true);
                continue;
            }

            if (item.IntentMarker is { } projectedMarker)
            {
                results[item.ItemId] = EvaluateProjectedMarker(
                    tenantId,
                    projectId,
                    item,
                    projectedMarker,
                    currentSourceVersion,
                    canonicalSourceText,
                    correctedContextBlocked || emailEnrichment?.ContentState == EmailSourceContentState.Stale);
                continue;
            }

            if (correctedContextBlocked ||
                emailEnrichment is not { ContentState: EmailSourceContentState.Available } ||
                string.IsNullOrWhiteSpace(canonicalSourceText) ||
                string.IsNullOrWhiteSpace(sourceMessageId))
            {
                continue;
            }

            if (taskIntentDetector is null)
            {
                results[item.ItemId] = BuildFailedIntentEnrichment(
                    item,
                    fallbackDescriptor.DetectorVersion,
                    fallbackDescriptor.ArtifactId,
                    nowUtc,
                    currentSourceVersion,
                    currentSourceVersion,
                    item.SourceProvenance,
                    item.RetentionClass,
                    item.CorrelationId,
                    TaskIntentEvaluationState.DetectorUnavailable,
                    TaskIntentDetectorReasonCodes.DetectorUnavailable,
                    TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable);
                continue;
            }

            results[item.ItemId] = EvaluateLiveReadOnly(
                tenantId,
                projectId,
                item,
                sourceMessageId,
                currentSourceVersion,
                canonicalSourceText,
                nowUtc);
        }

        return results;
    }

    private static TaskIntentClassificationEnrichment EvaluateProjectedMarker(
        string tenantId,
        string projectId,
        ProjectConversationItemView item,
        TaskIntentMarkerView marker,
        long currentSourceVersion,
        string? canonicalSourceText,
        bool isStaleContext)
    {
        if (!string.Equals(marker.TenantId, tenantId, StringComparison.Ordinal) ||
            !string.Equals(marker.ProjectId, projectId, StringComparison.Ordinal))
        {
            return BuildFailedIntentEnrichment(
                item,
                marker.DetectorVersion,
                marker.DetectorArtifactId,
                marker.EvaluatedAtUtc,
                currentSourceVersion,
                marker.EvidenceVersion,
                marker.SourceProvenance,
                marker.RetentionClass,
                marker.CorrelationId,
                TaskIntentEvaluationState.DetectorFailure,
                TaskIntentDetectorReasonCodes.InvalidScope,
                TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable);
        }

        if (marker.SourceVersion != currentSourceVersion)
        {
            return BuildFailedIntentEnrichment(
                item,
                marker.DetectorVersion,
                marker.DetectorArtifactId,
                marker.EvaluatedAtUtc,
                currentSourceVersion,
                marker.EvidenceVersion,
                marker.SourceProvenance,
                marker.RetentionClass,
                marker.CorrelationId,
                TaskIntentEvaluationState.SourceVersionMismatch,
                TaskIntentDetectorReasonCodes.SourceVersionMismatch,
                TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
        }

        if (marker.EvaluationState is TaskIntentEvaluationState.DetectorUnavailable
            or TaskIntentEvaluationState.ProviderUnavailable
            or TaskIntentEvaluationState.DetectorFailure
            or TaskIntentEvaluationState.SourceVersionMismatch
            or TaskIntentEvaluationState.MalformedOffsets)
        {
            return BuildFailedIntentEnrichment(
                item,
                marker.DetectorVersion,
                marker.DetectorArtifactId,
                marker.EvaluatedAtUtc,
                currentSourceVersion,
                marker.EvidenceVersion,
                marker.SourceProvenance,
                marker.RetentionClass,
                marker.CorrelationId,
                marker.EvaluationState,
                marker.ReasonCode,
                marker.SafeGuidanceCode);
        }

        if (!TaskIntentOffsetValidator.AreOffsetsStructurallyValid(marker.EvaluationState, marker.EvidenceOffsets))
        {
            return BuildFailedIntentEnrichment(
                item,
                marker.DetectorVersion,
                marker.DetectorArtifactId,
                marker.EvaluatedAtUtc,
                currentSourceVersion,
                marker.EvidenceVersion,
                marker.SourceProvenance,
                marker.RetentionClass,
                marker.CorrelationId,
                TaskIntentEvaluationState.MalformedOffsets,
                TaskIntentDetectorReasonCodes.MalformedOffsets,
                TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
        }

        if (isStaleContext)
        {
            return BuildFailedIntentEnrichment(
                item,
                marker.DetectorVersion,
                marker.DetectorArtifactId,
                marker.EvaluatedAtUtc,
                currentSourceVersion,
                marker.EvidenceVersion,
                marker.SourceProvenance,
                marker.RetentionClass,
                marker.CorrelationId,
                TaskIntentEvaluationState.SourceVersionMismatch,
                TaskIntentDetectorReasonCodes.SourceVersionMismatch,
                TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
        }

        if (!string.IsNullOrWhiteSpace(canonicalSourceText))
        {
            if (marker.EvidenceOffsets.Count == 0 && marker.EvaluationState == TaskIntentEvaluationState.Classified)
            {
                return BuildFailedIntentEnrichment(
                    item,
                    marker.DetectorVersion,
                    marker.DetectorArtifactId,
                    marker.EvaluatedAtUtc,
                    currentSourceVersion,
                    marker.EvidenceVersion,
                    marker.SourceProvenance,
                    marker.RetentionClass,
                    marker.CorrelationId,
                    TaskIntentEvaluationState.MalformedOffsets,
                    TaskIntentDetectorReasonCodes.MalformedOffsets,
                    TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
            }

            if (marker.EvidenceOffsets.Count > 0)
            {
                if (!TaskIntentOffsetValidator.TryValidateOffsets(canonicalSourceText, marker.EvidenceOffsets, redactedSpans: null, out IReadOnlyList<TaskIntentEvidenceSpan> validated))
                {
                    return BuildFailedIntentEnrichment(
                        item,
                        marker.DetectorVersion,
                        marker.DetectorArtifactId,
                        marker.EvaluatedAtUtc,
                        currentSourceVersion,
                        marker.EvidenceVersion,
                        marker.SourceProvenance,
                        marker.RetentionClass,
                        marker.CorrelationId,
                        TaskIntentEvaluationState.MalformedOffsets,
                        TaskIntentDetectorReasonCodes.MalformedOffsets,
                        TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
                }

                ProjectConversationIntentEvidence[] permittedOffsets = validated
                    .Select(static span => new ProjectConversationIntentEvidence(
                        span.EvidenceReference,
                        span.StartOffset,
                        span.EndOffset,
                        span.RedactionState,
                        span.Excerpt))
                    .ToArray();
                return new TaskIntentClassificationEnrichment(
                    marker.EvaluationState == TaskIntentEvaluationState.Classified ? marker.Category : null,
                    marker.EvaluationState,
                    marker.ConfidenceScore,
                    marker.DetectorVersion,
                    marker.DetectorArtifactId,
                    marker.EvaluatedAtUtc,
                    marker.SourceMessageId,
                    marker.SourceVersion,
                    marker.EvidenceVersion,
                    marker.SourceProvenance,
                    "metadata_only",
                    marker.RetentionClass,
                    marker.CorrelationId,
                    marker.ReasonCode,
                    marker.SafeGuidanceCode,
                    permittedOffsets,
                    SuppressDetectedIntent: marker.EvaluationState != TaskIntentEvaluationState.Classified);
            }
        }

        ProjectConversationIntentEvidence[] metadataOffsets = marker.EvidenceOffsets
            .Where(static offset => offset.StartOffset is >= 0 && offset.EndOffset is { } end && end > offset.StartOffset.Value)
            .Select(static offset => new ProjectConversationIntentEvidence(
                offset.EvidenceReference,
                offset.StartOffset!.Value,
                offset.EndOffset!.Value,
                "metadata_only"))
            .ToArray();
        return new TaskIntentClassificationEnrichment(
            marker.EvaluationState == TaskIntentEvaluationState.Classified ? marker.Category : null,
            marker.EvaluationState,
            marker.ConfidenceScore,
            marker.DetectorVersion,
            marker.DetectorArtifactId,
            marker.EvaluatedAtUtc,
            marker.SourceMessageId,
            marker.SourceVersion,
            marker.EvidenceVersion,
            marker.SourceProvenance,
            "metadata_only",
            marker.RetentionClass,
            marker.CorrelationId,
            marker.ReasonCode,
            marker.SafeGuidanceCode,
            metadataOffsets.Length > 0 ? metadataOffsets : null,
            SuppressDetectedIntent: marker.EvaluationState != TaskIntentEvaluationState.Classified);
    }

    private TaskIntentClassificationEnrichment EvaluateLiveReadOnly(
        string tenantId,
        string projectId,
        ProjectConversationItemView item,
        string sourceMessageId,
        long currentSourceVersion,
        string canonicalSourceText,
        DateTimeOffset nowUtc)
    {
        TaskIntentDetectorArtifactDescriptor descriptor = taskIntentDetector!.Descriptor;
        try
        {
            TaskIntentEvaluationResult evaluated = taskIntentDetector.Evaluate(new TaskIntentEvaluationInput(
                TenantId: tenantId,
                ProjectId: projectId,
                SourceMessageId: sourceMessageId,
                SourceVersion: currentSourceVersion,
                SourceContent: canonicalSourceText,
                SourceProvenance: item.SourceProvenance,
                RedactionState: "metadata_only",
                RetentionClass: item.RetentionClass,
                CorrelationId: item.CorrelationId,
                ExpectedSourceVersion: currentSourceVersion,
                EvidenceVersion: currentSourceVersion,
                EvaluatedAtUtc: nowUtc));

            if (!double.IsFinite(evaluated.ConfidenceScore) ||
                evaluated.ConfidenceScore is < 0.0 or > 1.0 ||
                (evaluated.State == TaskIntentEvaluationState.Classified && evaluated.Category is null))
            {
                return BuildFailedIntentEnrichment(
                    item,
                    descriptor.DetectorVersion,
                    descriptor.ArtifactId,
                    nowUtc,
                    currentSourceVersion,
                    currentSourceVersion,
                    item.SourceProvenance,
                    item.RetentionClass,
                    item.CorrelationId,
                    TaskIntentEvaluationState.DetectorFailure,
                    TaskIntentDetectorReasonCodes.DetectorFailure,
                    TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable);
            }

            if (evaluated.SourceVersion != currentSourceVersion)
            {
                return BuildFailedIntentEnrichment(
                    item,
                    evaluated.DetectorVersion,
                    evaluated.DetectorArtifactId,
                    evaluated.EvaluatedAtUtc,
                    currentSourceVersion,
                    evaluated.EvidenceVersion,
                    evaluated.SourceProvenance,
                    evaluated.RetentionClass,
                    evaluated.CorrelationId,
                    TaskIntentEvaluationState.SourceVersionMismatch,
                    TaskIntentDetectorReasonCodes.SourceVersionMismatch,
                    TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
            }

            List<ProjectConversationIntentEvidence>? validatedEvidence = null;
            if (evaluated.EvidenceSpans.Count > 0)
            {
                validatedEvidence = new List<ProjectConversationIntentEvidence>(evaluated.EvidenceSpans.Count);
                foreach (TaskIntentEvidenceSpan span in evaluated.EvidenceSpans)
                {
                    if (!TaskIntentOffsetValidator.IsSafeEvidenceReference(span.EvidenceReference) ||
                        !TaskIntentOffsetValidator.TrySliceValidatedExcerpt(
                            canonicalSourceText,
                            span.StartOffset,
                            span.EndOffset,
                            redactedSpans: null,
                            out string excerpt) ||
                        !string.Equals(span.Excerpt, excerpt, StringComparison.Ordinal))
                    {
                        return BuildFailedIntentEnrichment(
                            item,
                            evaluated.DetectorVersion,
                            evaluated.DetectorArtifactId,
                            evaluated.EvaluatedAtUtc,
                            currentSourceVersion,
                            evaluated.EvidenceVersion,
                            evaluated.SourceProvenance,
                            evaluated.RetentionClass,
                            evaluated.CorrelationId,
                            TaskIntentEvaluationState.MalformedOffsets,
                            TaskIntentDetectorReasonCodes.MalformedOffsets,
                            TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
                    }

                    validatedEvidence.Add(new ProjectConversationIntentEvidence(
                        span.EvidenceReference,
                        span.StartOffset,
                        span.EndOffset,
                        "permitted",
                        excerpt));
                }
            }
            else if (evaluated.State == TaskIntentEvaluationState.Classified)
            {
                return BuildFailedIntentEnrichment(
                    item,
                    evaluated.DetectorVersion,
                    evaluated.DetectorArtifactId,
                    evaluated.EvaluatedAtUtc,
                    currentSourceVersion,
                    evaluated.EvidenceVersion,
                    evaluated.SourceProvenance,
                    evaluated.RetentionClass,
                    evaluated.CorrelationId,
                    TaskIntentEvaluationState.MalformedOffsets,
                    TaskIntentDetectorReasonCodes.MalformedOffsets,
                    TaskIntentSafeGuidanceCodes.RefreshAndInspectSource);
            }

            return new TaskIntentClassificationEnrichment(
                evaluated.State == TaskIntentEvaluationState.Classified ? evaluated.Category : null,
                evaluated.State,
                evaluated.ConfidenceScore,
                evaluated.DetectorVersion,
                evaluated.DetectorArtifactId,
                evaluated.EvaluatedAtUtc,
                evaluated.State == TaskIntentEvaluationState.Redacted ? null : evaluated.SourceMessageId,
                evaluated.SourceVersion,
                evaluated.EvidenceVersion,
                evaluated.SourceProvenance,
                evaluated.State == TaskIntentEvaluationState.Redacted ? "redacted" : "metadata_only",
                evaluated.RetentionClass,
                evaluated.CorrelationId,
                evaluated.ReasonCode,
                evaluated.SafeGuidanceCode,
                evaluated.State == TaskIntentEvaluationState.Redacted ? null : validatedEvidence,
                SuppressDetectedIntent: evaluated.State != TaskIntentEvaluationState.Classified);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BuildFailedIntentEnrichment(
                item,
                descriptor.DetectorVersion,
                descriptor.ArtifactId,
                nowUtc,
                currentSourceVersion,
                currentSourceVersion,
                item.SourceProvenance,
                item.RetentionClass,
                item.CorrelationId,
                TaskIntentEvaluationState.DetectorFailure,
                TaskIntentDetectorReasonCodes.DetectorFailure,
                TaskIntentSafeGuidanceCodes.ManualReviewWhileDetectorUnavailable);
        }
    }

    private static TaskIntentClassificationEnrichment BuildFailedIntentEnrichment(
        ProjectConversationItemView item,
        string detectorVersion,
        string detectorArtifactId,
        DateTimeOffset evaluatedAtUtc,
        long currentSourceVersion,
        long evidenceVersion,
        string sourceProvenance,
        string retentionClass,
        string correlationId,
        TaskIntentEvaluationState state,
        string reasonCode,
        string safeGuidanceCode)
        => new(
            Category: null,
            EvaluationState: state,
            ConfidenceScore: 0.0,
            DetectorVersion: detectorVersion,
            DetectorArtifactId: detectorArtifactId,
            EvaluatedAtUtc: evaluatedAtUtc,
            SourceMessageId: !string.IsNullOrWhiteSpace(item.SourceProviderMessageId) ? item.SourceProviderMessageId : item.IntakeId,
            SourceMessageVersion: currentSourceVersion,
            EvidenceVersion: evidenceVersion,
            SourceProvenance: sourceProvenance,
            RedactionState: "unavailable",
            RetentionClass: retentionClass,
            CorrelationId: correlationId,
            MessageCode: reasonCode,
            SafeGuidanceCode: safeGuidanceCode,
            EvidenceOffsets: null,
            SuppressDetectedIntent: true);

    private static string? ResolveCanonicalIntentSourceText(EmailSourceContextEnrichment enrichment)
        => !string.IsNullOrWhiteSpace(enrichment.BodyContext)
            ? enrichment.BodyContext
            : enrichment.SubjectContext;

    private static bool IsRestrictedIntentRedaction(string? state)
        => string.Equals(state, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit-only", StringComparison.OrdinalIgnoreCase);

    private async Task<IReadOnlyDictionary<string, AiSummaryReadEnrichment>> BuildAiSummaryEnrichmentsAsync(
        string tenantId,
        string projectId,
        ProjectConversationPage page,
        ChatBotAuthorityPrincipal principal,
        HashSet<(string Association, string Intake)> deniedSources,
        bool correctedContextBlocked,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Dictionary<string, AiSummaryReadEnrichment> results = new(StringComparer.Ordinal);
        A5ProviderGateAssessment a5Assessment = _a5ProviderGateEvaluator.Evaluate(tenantId, projectId, nowUtc);
        HashSet<string> deniedIds = new(StringComparer.Ordinal);
        foreach ((string association, string intake) in deniedSources)
        {
            if (!string.IsNullOrWhiteSpace(association))
            {
                deniedIds.Add(association);
            }

            if (!string.IsNullOrWhiteSpace(intake))
            {
                deniedIds.Add(intake);
            }
        }

        bool viewerAllowsModelDetail = !HasDenyClaim(principal, "chatbot:restrict_ai_model_detail");
        bool viewerAllowsGeneratedFields = !HasDenyClaim(principal, "chatbot:restrict_ai_generated_content");

        foreach (ProjectConversationItemView item in page.Items)
        {
            if (item.Kind != ProjectConversationItemKind.AiOutcome)
            {
                continue;
            }

            RequireCurrentAuthority(principal);
            bool itemAllowsModelDetail = viewerAllowsModelDetail &&
                !IsRestrictedAiDetailState(item.AiModelDetailVisibility);
            bool itemAllowsGenerated = viewerAllowsGeneratedFields &&
                !IsRestrictedAiDetailState(item.AiGeneratedSummaryRedactionState) &&
                !IsRestrictedAiDetailState(item.AiGeneratedContentVisibility);

            ProjectConversationAiSummaryProvenance? baseline = item.BuildAiSummaryProvenance(enrichment: null, _a5ProviderGateEvaluator);
            IReadOnlyList<string> candidateSourceIds = baseline?.SourceEvidenceIds ?? [];

            AiSummaryContentResult contentResult;
            try
            {
                contentResult = await _aiSummaryContentSource
                    .ReadAsync(
                        new AiSummaryContentRequest(
                            tenantId,
                            projectId,
                            item.ItemId,
                            item.AiProposalId,
                            item.AiOperationId,
                            principal.Context.SubjectId,
                            principal.Context.ActorClass,
                            itemAllowsModelDetail,
                            itemAllowsGenerated,
                            candidateSourceIds,
                            deniedIds),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                contentResult = new AiSummaryContentResult(
                    Available: false,
                    AllowModelDetail: itemAllowsModelDetail,
                    AllowGeneratedContent: itemAllowsGenerated,
                    CompletionStateOverride: AiSummaryCompletionState.Unavailable,
                    RedactionState: "unavailable");
            }

            HashSet<string> suppressedSources = new(deniedIds, StringComparer.Ordinal);
            if (contentResult.SuppressedSourceIds is { Count: > 0 })
            {
                foreach (string suppressed in contentResult.SuppressedSourceIds.Where(static id => !string.IsNullOrWhiteSpace(id)))
                {
                    suppressedSources.Add(suppressed);
                }
            }

            IReadOnlyList<ProjectConversationAiSourceFragment> rawFragments = item.ResolveEffectiveSourceFragments(candidateSourceIds);
            foreach (ProjectConversationAiSourceFragment fragment in rawFragments)
            {
                if (IsRestrictedAiDetailState(fragment.RedactionState))
                {
                    suppressedSources.Add(fragment.SourceEvidenceId);
                }
            }

            // AC7: Omit suppressed sources completely before response assembly — no count, citation, placeholder, or error confirms them.
            string[] permittedSourceIds = candidateSourceIds
                .Where(id => !suppressedSources.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            ProjectConversationAiSourceFragment[] permittedFragments = rawFragments
                .Where(fragment => !suppressedSources.Contains(fragment.SourceEvidenceId))
                .Select(fragment => correctedContextBlocked || item.IsCorrectedContextStale == true
                    ? fragment with { FreshnessState = SourceEvidenceFreshness.Stale }
                    : fragment)
                .ToArray();

            bool anySourceSuppressed = rawFragments.Any(fragment => suppressedSources.Contains(fragment.SourceEvidenceId)) ||
                candidateSourceIds.Any(id => suppressedSources.Contains(id)) ||
                (contentResult.SuppressedSourceIds is { Count: > 0 });
            bool dependentSourceSuppressed = contentResult.DependentSourceIds is { Count: > 0 }
                ? contentResult.DependentSourceIds.Any(id => suppressedSources.Contains(id))
                : anySourceSuppressed;

            bool allowModelDetail = itemAllowsModelDetail && contentResult.AllowModelDetail;
            bool allowGeneratedContent = itemAllowsGenerated && contentResult.AllowGeneratedContent && !dependentSourceSuppressed;

            string? providerId = allowModelDetail ? ConversationWorkflowHistory.SafeToken(item.AiProviderIdentifier) : null;
            string? modelId = allowModelDetail ? ConversationWorkflowHistory.SafeToken(item.AiModelIdentifier) : null;
            string? modelVersion = allowModelDetail ? ConversationWorkflowHistory.SafeToken(item.AiModelVersion) : null;
            string generatedBy = ProjectConversationItemView.FormatGeneratedBy(providerId, modelId, modelVersion);

            AiInvocationOrigin resolvedOrigin = AiOutcomeProjectionTranslator.ResolveInvocationOrigin(
                contentResult.InvocationOriginOverride ?? item.AiInvocationOrigin,
                providerId,
                ConversationWorkflowHistory.SafeToken(item.AiFailureCode),
                a5Assessment);

            // AC7: Never count suppressed sources as "missing" — doing so would confirm the suppressed source's existence.
            bool hasMissingSources = contentResult.MissingSourceIds is { Count: > 0 } missingIds &&
                missingIds.Any(id => !string.IsNullOrWhiteSpace(id) && !suppressedSources.Contains(id));
            AiSummaryCompletionState completionState;
            if (!allowGeneratedContent)
            {
                completionState = AiSummaryCompletionState.Redacted;
            }
            else if (correctedContextBlocked || item.IsCorrectedContextStale == true)
            {
                completionState = AiSummaryCompletionState.Stale;
            }
            else if (!string.IsNullOrWhiteSpace(item.SupersededByAiOutcomeId))
            {
                completionState = AiSummaryCompletionState.Superseded;
            }
            else if (hasMissingSources)
            {
                completionState = AiSummaryCompletionState.MissingSource;
            }
            else if (contentResult.CompletionStateOverride is { } explicitState && Enum.IsDefined(explicitState))
            {
                completionState = explicitState;
            }
            else
            {
                completionState = item.ResolveDefaultCompletionState(resolvedOrigin);
            }

            string? safeSummaryText = allowGeneratedContent &&
                contentResult.Available &&
                completionState is AiSummaryCompletionState.Complete or AiSummaryCompletionState.Partial or AiSummaryCompletionState.Stale or AiSummaryCompletionState.Superseded or AiSummaryCompletionState.MissingSource
                    ? SanitizeSummaryProse(contentResult.SummaryText)
                    : null;
            string? safeSummaryLanguage = safeSummaryText is null
                ? null
                : AiOutcomeProjectionTranslator.SafeLanguageTag(contentResult.SummaryLanguage ?? item.AiSummaryLanguage);
            string effectiveRedaction = !allowGeneratedContent
                ? "redacted"
                : completionState is AiSummaryCompletionState.Unavailable or AiSummaryCompletionState.Failed
                    ? "unavailable"
                    : NormalizeAiProvenanceRedaction(contentResult.RedactionState ?? baseline?.RedactionState);

            bool contextRestricted = IsRestrictedAiDetailState(item.AiContextRedactionState) || dependentSourceSuppressed;
            bool policyRestricted = IsRestrictedAiDetailState(item.AiPolicySnapshotVisibility) ||
                string.Equals(item.AiPolicySnapshotVisibility, "unavailable", StringComparison.OrdinalIgnoreCase);
            string? safePolicyVersion = policyRestricted
                ? null
                : ConversationWorkflowHistory.SafeToken(item.AiPolicyVersion)
                    ?? (string.Equals(item.AiPolicySnapshotVisibility, "authorized", StringComparison.OrdinalIgnoreCase)
                        ? ConversationWorkflowHistory.SafeToken(item.AiPolicySnapshotId)
                        : null);
            string? safeFailureCode = ConversationWorkflowHistory.SafeToken(item.AiFailureCode);
            string? safeReasonCode = !string.IsNullOrWhiteSpace(safeFailureCode)
                ? safeFailureCode
                : ConversationWorkflowHistory.SafeToken(item.AiIndeterminateReason)
                    ?? ConversationWorkflowHistory.SafeToken(item.AiPolicyReasonCode)
                    ?? ConversationWorkflowHistory.SafeToken(item.AiExecutionOutcomeCode);

            results[item.ItemId] = new AiSummaryReadEnrichment(
                GeneratedBy: generatedBy,
                ProviderIdentifier: providerId,
                ModelIdentifier: modelId,
                ModelVersion: modelVersion,
                GeneratedAtUtc: item.AiGeneratedAtUtc ?? item.OccurredAt,
                SourceEvidenceIds: permittedSourceIds,
                SourceFragments: permittedFragments,
                ContextPackageId: contextRestricted ? null : ConversationWorkflowHistory.SafeToken(item.AiContextPackageId),
                ContextPackageVersion: contextRestricted ? null : ConversationWorkflowHistory.SafeToken(item.AiContextPackageVersion),
                PolicyVersion: safePolicyVersion,
                RedactionVersion: ConversationWorkflowHistory.SafeToken(item.AiRedactionVersion) ?? "chatbot.redaction.v1",
                RetentionVersion: ConversationWorkflowHistory.SafeToken(item.AiRetentionVersion) ?? ConversationWorkflowHistory.SafeToken(item.RetentionClass),
                CompletionState: completionState,
                InvocationOrigin: resolvedOrigin,
                OutcomeCategory: item.ResolveDefaultOutcomeCategory(),
                AuthorityStatus: ConversationWorkflowHistory.SafeToken(item.ResolveDefaultAuthorityStatus()) ?? "non-authoritative-ai",
                SafeReasonCode: safeReasonCode,
                RedactionState: effectiveRedaction,
                SummaryText: safeSummaryText,
                SummaryLanguage: safeSummaryLanguage,
                IsCommittedProjectMessage: false,
                ReplacesSourceAuthority: false,
                RemediationAction: ConversationWorkflowHistory.SafeToken(item.AiRemediationAction) ??
                    (string.Equals(safeFailureCode, Contracts.Messages.ChatBotRefusalReasonCodes.UntrustedInstructionDetected, StringComparison.Ordinal)
                        ? UntrustedInstructionGuard.LinkedRequestRemediationToken
                        : null),
                SuppressedSourceIds: suppressedSources,
                WithholdGeneratedFields: !allowGeneratedContent);
        }

        return results;
    }

    private static bool HasDenyClaim(ChatBotAuthorityPrincipal principal, string claimType)
        => principal.Context.Principal.Claims.Any(claim =>
            string.Equals(claim.Type, claimType, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(claim.Value, "true", StringComparison.OrdinalIgnoreCase));

    private static bool IsRestrictedAiDetailState(string? state)
        => string.Equals(state, "redacted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "restricted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "unauthorized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit_only", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "audit-only", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeAiProvenanceRedaction(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "metadata_only" => "metadata_only",
            "redacted" or "audit_only" or "audit-only" or "unauthorized" => "redacted",
            _ => "unavailable",
        };

    private static string? SanitizeSummaryProse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > 4000)
        {
            trimmed = trimmed[..4000];
        }

        return EmailContentSanitizer.SanitizeBody(trimmed, "text/plain");
    }

    private static string CursorScope(string tenantId, string projectId)
        => QueryCursorScope.Create()
            .Add("tenant", tenantId)
            .Add("project", projectId)
            .Add("query", ChatBotReadQueryTypes.ProjectConversation)
            .Build();
}
