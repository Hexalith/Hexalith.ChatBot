using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Authentication;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Queries;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Queries;

/// <summary>
/// Story 3.1 server/API/SDK/store/SignalR/telemetry acceptance coverage (AC1, AC2, AC3, AC4, AC6, AC7).
/// </summary>
public sealed class Story31ProjectConversationIsolationAndPaginationTests
{
    private const string TenantAlpha = "tenant-alpha";
    private const string TenantBeta = "tenant-beta";
    private const string ProjectAlpha = "project-alpha";
    private const string ProjectBeta = "project-beta";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TypedClientReadShouldReturnOnlyAuthorizedTenantProjectOrderedEntriesAndAuthorizeBeforeCacheOrStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingReadModelStore backingStore = new();
        ReadModelProjectConversationProjectionStore store = new(backingStore);
        await store.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-001", 1, BaseTimeUtc.AddMinutes(1), "Project Alpha"), ct);
        await store.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-002", 2, BaseTimeUtc.AddMinutes(2), "Project Alpha"), ct);
        await store.UpsertAsync(Item(TenantAlpha, ProjectBeta, "item-beta-proj", 3, BaseTimeUtc.AddMinutes(3), "Secret Beta Project"), ct);
        await store.UpsertAsync(Item(TenantBeta, ProjectAlpha, "item-beta-tenant", 4, BaseTimeUtc.AddMinutes(4), "Foreign Tenant Alpha"), ct);

        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(5) };
        using WebApplicationFactory<Program> factory = CreateAuthorizedFactory(store, clock, TenantAlpha, [ProjectAlpha]);

        HttpClient rawHttp = factory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(rawHttp));

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse response = await typedClient
            .GetProjectConversationAsync(ProjectAlpha, pageSize: 25, correlationId: CorrelationId, cancellationToken: ct);

        response.ProjectId.ShouldBe(ProjectAlpha);
        response.TenantContext.ShouldBe(TenantAlpha);
        response.Status.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationReadStatus.Current);
        response.CorrelationId.ShouldBe(CorrelationId);
        response.Items.Select(static item => item.ItemId).ShouldBe(["item-002", "item-001"]);
        foreach (Hexalith.ChatBot.Client.Generated.ProjectConversationItem item in response.Items)
        {
            item.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
            item.SourceVersion.ShouldBeGreaterThan(0);
            item.RedactionState.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemRedactionState.Metadata_only);
            item.SourceProvenance.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationItemSourceProvenance.M365MailboxIntake);
        }

        // Verify HTTP cache scoping headers (private, no-cache, Vary: Authorization) and 304 conditional ETag.
        using HttpResponseMessage firstHttp = await rawHttp.GetAsync($"/api/v1/projects/{ProjectAlpha}/conversation", ct);
        firstHttp.StatusCode.ShouldBe(HttpStatusCode.OK);
        firstHttp.Headers.CacheControl?.Private.ShouldBeTrue();
        firstHttp.Headers.CacheControl?.NoCache.ShouldBeTrue();
        firstHttp.Headers.Vary.ShouldContain("Authorization");
        string etag = firstHttp.Headers.ETag.ShouldNotBeNull().ToString();

        using HttpRequestMessage conditional = new(HttpMethod.Get, $"/api/v1/projects/{ProjectAlpha}/conversation");
        conditional.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using HttpResponseMessage notModified = await rawHttp.SendAsync(conditional, ct);
        notModified.StatusCode.ShouldBe(HttpStatusCode.NotModified);

        // An unauthorized caller replaying the exact valid ETag must still receive 403 (never 304) and zero store reads.
        int readsBeforeDenied = backingStore.ReadCount;
        using WebApplicationFactory<Program> unauthorizedFactory = CreateAuthorizedFactory(store, clock, TenantAlpha, [ProjectBeta]);
        using HttpClient unauthorizedHttp = unauthorizedFactory.CreateClient();
        using HttpRequestMessage unauthorizedConditional = new(HttpMethod.Get, $"/api/v1/projects/{ProjectAlpha}/conversation");
        unauthorizedConditional.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using HttpResponseMessage denied = await unauthorizedHttp.SendAsync(unauthorizedConditional, ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        backingStore.ReadCount.ShouldBe(readsBeforeDenied, "authorization must run before cache ETag or projection store access");
    }

    [Fact]
    public async Task PhysicalStoreKeysShouldPreventCrossTenantAndCrossProjectCollisionsForAdversarialIdentifiers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingReadModelStore backingStore = new();
        ReadModelProjectConversationProjectionStore readModelStore = new(backingStore);
        InMemoryProjectConversationProjectionStore inMemoryStore = new();

        // Adversarial pairs that previously collided on unescaped ':' or reserved 'projects'/'index' segments.
        ProjectConversationItemView[] seeded =
        [
            Item("tenant-a", "proj", "sub:item1", 1, BaseTimeUtc.AddMinutes(1), "Proj A"),
            Item("tenant-a", "proj:sub", "item1", 2, BaseTimeUtc.AddMinutes(2), "Proj Sub"),
            Item("tenant-a", "projects", "index", 3, BaseTimeUtc.AddMinutes(3), "Reserved Project Name"),
            Item("tenant:a", "proj-1", "item-1", 4, BaseTimeUtc.AddMinutes(4), "Colon Tenant"),
            Item("tenant", "a:proj-1", "item-1", 5, BaseTimeUtc.AddMinutes(5), "Split Tenant"),
            Item("tenant-a", "a%3Ab", "item-1", 6, BaseTimeUtc.AddMinutes(6), "PreEscaped Project"),
            Item("tenant-a", "a:b", "item-1", 7, BaseTimeUtc.AddMinutes(7), "Colon Project"),
        ];

        foreach (ProjectConversationItemView item in seeded)
        {
            await readModelStore.UpsertAsync(item, ct);
            await inMemoryStore.UpsertAsync(item, ct);
        }

        // Physical key injectivity proof: every seeded item occupies its own unique physical key in IReadModelStore,
        // distinct from all index keys.
        string[] itemKeys = seeded
            .Select(static item => ProjectConversationItemView.KeyFor(item.TenantId, item.ProjectId, item.ItemId))
            .ToArray();
        itemKeys.Distinct(StringComparer.Ordinal).Count().ShouldBe(seeded.Length);
        itemKeys.ShouldNotContain("tenant-a:project-conversation:projects:index");
        backingStore.SavedKeys.ShouldContain("tenant-a:project-conversation:projects:index");

        foreach (ProjectConversationItemView expected in seeded)
        {
            ProjectConversationPage readModelPage = await readModelStore.ReadPageAsync(expected.TenantId, expected.ProjectId, null, 25, ct);
            ProjectConversationPage inMemoryPage = await inMemoryStore.ReadPageAsync(expected.TenantId, expected.ProjectId, null, 25, ct);

            readModelPage.Items.ShouldHaveSingleItem().ItemId.ShouldBe(expected.ItemId);
            readModelPage.Items[0].TenantId.ShouldBe(expected.TenantId);
            readModelPage.Items[0].ProjectId.ShouldBe(expected.ProjectId);

            inMemoryPage.Items.ShouldHaveSingleItem().ItemId.ShouldBe(expected.ItemId);
            inMemoryPage.Items[0].TenantId.ShouldBe(expected.TenantId);
            inMemoryPage.Items[0].ProjectId.ShouldBe(expected.ProjectId);
        }

        // TaskIntent physical key isolation: same TaskIntentId across two tenants must not overwrite each other.
        TaskIntentRecord tenantAIntent = TaskIntent("tenant-a", "proj-1", "shared-intent-001", 1, "tenant-a-summary");
        TaskIntentRecord tenantBIntent = TaskIntent("tenant-b", "proj-1", "shared-intent-001", 2, "tenant-b-summary");
        await readModelStore.UpsertTaskIntentAsync(tenantAIntent, ct);
        await readModelStore.UpsertTaskIntentAsync(tenantBIntent, ct);
        await inMemoryStore.UpsertTaskIntentAsync(tenantAIntent, ct);
        await inMemoryStore.UpsertTaskIntentAsync(tenantBIntent, ct);

        (await readModelStore.GetTaskIntentAsync("tenant-a", "proj-1", "shared-intent-001", ct))
            .ShouldNotBeNull().DetectedIntentSummary.ShouldBe("tenant-a-summary");
        (await readModelStore.GetTaskIntentAsync("tenant-b", "proj-1", "shared-intent-001", ct))
            .ShouldNotBeNull().DetectedIntentSummary.ShouldBe("tenant-b-summary");
        (await inMemoryStore.GetTaskIntentAsync("tenant-a", "proj-1", "shared-intent-001", ct))
            .ShouldNotBeNull().DetectedIntentSummary.ShouldBe("tenant-a-summary");
        (await inMemoryStore.GetTaskIntentAsync("tenant-b", "proj-1", "shared-intent-001", ct))
            .ShouldNotBeNull().DetectedIntentSummary.ShouldBe("tenant-b-summary");
    }

    [Fact]
    public async Task SignalRDetailGroupShouldBroadcastBoundedMetadataOnlyToMatchingTenantAndRejectAdversarialOrForeignJoins()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithAppChannelToken()
            .WithWebHostBuilder(builder =>
            {
                ChatBotSignedBearerFixture.Configure(builder);
                _ = builder.UseSetting("ChatBot:ProjectionChangeNotifications:Enabled", "true");
            });

        TestServer server = factory.Server;
        await using HubConnection alphaConnection = BuildHubConnection(server, ChatBotSignedBearerFixture.CreateToken(TenantAlpha));
        await using HubConnection betaConnection = BuildHubConnection(server, ChatBotSignedBearerFixture.CreateToken(TenantBeta));

        TaskCompletionSource<(string ProjectionType, string TenantId, string? GroupScope, Dictionary<string, string> Metadata)> alphaDetail =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool betaReceived = false;

        _ = alphaConnection.On<string, string, string?, Dictionary<string, string>>(
            ProjectConversationProjectionChange.DetailMethod,
            (projectionType, tenantId, groupScope, metadata) => alphaDetail.TrySetResult((projectionType, tenantId, groupScope, metadata)));
        _ = betaConnection.On<string, string, string?, Dictionary<string, string>>(
            ProjectConversationProjectionChange.DetailMethod,
            (_, _, _, _) => betaReceived = true);

        await alphaConnection.StartAsync(ct);
        await betaConnection.StartAsync(ct);
        await alphaConnection.InvokeAsync("JoinGroup", ProjectConversationProjectionChange.ProjectionType, TenantAlpha, ct);
        await betaConnection.InvokeAsync("JoinGroup", ProjectConversationProjectionChange.ProjectionType, TenantBeta, ct);

        // Cross-tenant and adversarial group joins must fail closed.
        foreach (string rejectedTenant in new[] { TenantBeta, "tenant-alpha:other", "tenant-alpha/other", "tenant-alpha%3Aother", "", "   " })
        {
            HubException ex = await Should.ThrowAsync<HubException>(() =>
                alphaConnection.InvokeAsync("JoinGroup", ProjectConversationProjectionChange.ProjectionType, rejectedTenant, ct));
            ex.Message.ShouldContain("tenant-forbidden");
        }

        // Commit a conversation-projection item directly through the registered store and verify ONLY tenant-alpha
        // receives the bounded metadata-only ProjectionChangedDetail frame.
        IProjectConversationProjectionStore store = factory.Services.GetRequiredService<IProjectConversationProjectionStore>();
        await store.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-committed-001", 9, BaseTimeUtc, "Confidential Project Title"), ct);

        (string projectionType, string tenantId, string? groupScope, Dictionary<string, string> metadata) =
            await alphaDetail.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);

        projectionType.ShouldBe(ProjectConversationProjectionChange.ProjectionType);
        tenantId.ShouldBe(TenantAlpha);
        groupScope.ShouldBeNull();
        metadata["sourceVersion"].ShouldBe("9");
        metadata["correlationId"].ShouldBe(CorrelationId);
        metadata.Keys.Order(StringComparer.Ordinal).ShouldBe(["correlationId", "sourceVersion"]);
        string serialized = JsonSerializer.Serialize(metadata);
        serialized.ShouldNotContain("Confidential", Case.Insensitive);
        serialized.ShouldNotContain(ProjectAlpha, Case.Insensitive);
        betaReceived.ShouldBeFalse();
    }

    [Fact]
    public async Task UnauthorizedRevokedStaleMalformedAndCrossTenantRequestsShouldFailNeutrallyWithoutReadingProjection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryProjectConversationProjectionStore realStore = new();
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-secret-001", 1, BaseTimeUtc, "Classified Project Name"), ct);
        IProjectConversationProjectionStore countingStore = TrustedAuthorityBoundaryProxy.Create<IProjectConversationProjectionStore>(realStore, static _ => { });
        TrustedAuthorityBoundaryProxy proxy = (TrustedAuthorityBoundaryProxy)(object)countingStore;

        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(5) };

        // 1. Unauthorized actor (no read grant on project-alpha).
        using WebApplicationFactory<Program> unauthorizedFactory = CreateAuthorizedFactory(countingStore, clock, TenantAlpha, [ProjectBeta]);
        HttpResponseMessage unauthorizedResp = await SendWithCorrelationAsync(unauthorizedFactory.CreateClient(), $"/api/v1/projects/{ProjectAlpha}/conversation", ct);
        string baselineDenialBody = await unauthorizedResp.Content.ReadAsStringAsync(ct);

        // 2. Cross-tenant actor (tenant-beta asking for project-alpha).
        using WebApplicationFactory<Program> crossTenantFactory = CreateAuthorizedFactory(countingStore, clock, TenantBeta, [ProjectBeta]);
        HttpResponseMessage crossTenantResp = await SendWithCorrelationAsync(crossTenantFactory.CreateClient(), $"/api/v1/projects/{ProjectAlpha}/conversation", ct);
        string crossTenantBody = await crossTenantResp.Content.ReadAsStringAsync(ct);

        // 3. Malformed projectId (@-bearing UPN, path traversal, delimiter) and out-of-range pageSize (0, 101).
        using WebApplicationFactory<Program> authorizedFactory = CreateAuthorizedFactory(countingStore, clock, TenantAlpha, [ProjectAlpha]);
        HttpClient authorizedClient = authorizedFactory.CreateClient();
        HttpResponseMessage upnResp = await SendWithCorrelationAsync(authorizedClient, "/api/v1/projects/user@tenant.example/conversation", ct);
        HttpResponseMessage zeroPageResp = await SendWithCorrelationAsync(authorizedClient, $"/api/v1/projects/{ProjectAlpha}/conversation?pageSize=0", ct);
        HttpResponseMessage overPageResp = await SendWithCorrelationAsync(authorizedClient, $"/api/v1/projects/{ProjectAlpha}/conversation?pageSize=101", ct);

        // 4. Stale/revoked authority and duplicate case-variant JSON keys at the SDK query boundary.
        ServiceClientGrantProjectionCache grantCache = new(clock);
        SyntheticOwnerAuthorityProvider ownerProvider = new(clock);
        ChatBotRequestAuthorizer authorizer = new(new ChatBotAuthorityCatalog(), ownerProvider, clock, grantCache);
        IQueryCursorCodec cursorCodec = authorizedFactory.Services.GetRequiredService<IQueryCursorCodec>();
        ProjectConversationQueryHandler handler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            authorizer,
            countingStore,
            new DefaultProjectAiContextPackageAssembler(),
            cursorCodec,
            clock: clock);

        // Duplicate case-variant keys smuggling two projectIds.
        QueryResult duplicateKeysResult = await handler.ExecuteAsync(
            new QueryEnvelope(
                TenantAlpha,
                ChatBotReadQueryTypes.Domain,
                ProjectAlpha,
                ChatBotReadQueryTypes.ProjectConversation,
                Encoding.UTF8.GetBytes("""{"projectId":"project-alpha","ProjectId":"project-beta","pageSize":10}"""),
                CorrelationId,
                "actor-alpha"),
            ct);

        // Out-of-range pageSize directly on SDK query boundary.
        QueryResult sdkOverPageResult = await handler.ExecuteAsync(
            new QueryEnvelope(
                TenantAlpha,
                ChatBotReadQueryTypes.Domain,
                ProjectAlpha,
                ChatBotReadQueryTypes.ProjectConversation,
                Encoding.UTF8.GetBytes("""{"projectId":"project-alpha","pageSize":101}"""),
                CorrelationId,
                "actor-alpha"),
            ct);

        // Revoked authority via grant cache and owner denial before read.
        grantCache.InvalidateRevocation(TenantAlpha, "client-alpha", "api", string.Empty);
        ChatBotRequestAuthorizer revokedAuthorizer = new(
            new ChatBotAuthorityCatalog(),
            new DenyingOwnerAuthorityProvider("revoked"),
            clock,
            grantCache);
        ProjectConversationQueryHandler revokedHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            revokedAuthorizer,
            countingStore,
            new DefaultProjectAiContextPackageAssembler(),
            cursorCodec,
            clock: clock);
        QueryResult revokedResult = await revokedHandler.ExecuteAsync(
            new QueryEnvelope(
                TenantAlpha,
                ChatBotReadQueryTypes.Domain,
                ProjectAlpha,
                ChatBotReadQueryTypes.ProjectConversation,
                Encoding.UTF8.GetBytes("""{"projectId":"project-alpha","pageSize":10}"""),
                CorrelationId,
                "actor-alpha"),
            ct);

        // Stale owner evidence (observed timestamp older than freshness ceiling) must also fail closed before store read.
        ChatBotRequestAuthorizer staleAuthorizer = new(
            new ChatBotAuthorityCatalog(),
            new StaleOwnerAuthorityProvider(clock),
            clock,
            new ServiceClientGrantProjectionCache(clock));
        ProjectConversationQueryHandler staleHandler = new(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            staleAuthorizer,
            countingStore,
            new DefaultProjectAiContextPackageAssembler(),
            cursorCodec,
            clock: clock);
        QueryResult staleResult = await staleHandler.ExecuteAsync(
            new QueryEnvelope(
                TenantAlpha,
                ChatBotReadQueryTypes.Domain,
                ProjectAlpha,
                ChatBotReadQueryTypes.ProjectConversation,
                Encoding.UTF8.GetBytes("""{"projectId":"project-alpha","pageSize":10}"""),
                CorrelationId,
                "actor-alpha"),
            ct);

        foreach (HttpResponseMessage resp in new[] { unauthorizedResp, crossTenantResp, upnResp, zeroPageResp, overPageResp })
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            string body = await resp.Content.ReadAsStringAsync(ct);
            body.ShouldBe(baselineDenialBody, "all denial/malformed outcomes must be existence-neutral and identical");
            body.ShouldContain("\"code\":\"authorization_denied\"");
            body.ShouldNotContain("Classified", Case.Insensitive);
            body.ShouldNotContain("item-secret-001", Case.Insensitive);
            body.ShouldNotContain(ProjectAlpha, Case.Insensitive);
            body.ShouldNotContain(TenantAlpha, Case.Insensitive);
            body.ShouldNotContain("user@tenant.example", Case.Insensitive);
        }

        crossTenantBody.ShouldBe(baselineDenialBody);
        duplicateKeysResult.Success.ShouldBeFalse();
        duplicateKeysResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
        sdkOverPageResult.Success.ShouldBeFalse();
        sdkOverPageResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
        revokedResult.Success.ShouldBeFalse();
        revokedResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
        staleResult.Success.ShouldBeFalse();
        staleResult.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);

        proxy.Calls.ShouldBeEmpty("no projection data may be read when authorization or request validation fails");
    }

    [Fact]
    public async Task PaginationShouldPreserveStableOrderWithEqualTimestampsAndRejectAlteredExpiredOrCrossScopeCursors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryProjectConversationProjectionStore realStore = new();
        // Two items share the exact same UTC timestamp to prove deterministic secondary ItemId tie-breaking.
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-1", 1, BaseTimeUtc.AddMinutes(1), "Project Alpha"), ct);
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-2a", 2, BaseTimeUtc.AddMinutes(2), "Project Alpha"), ct);
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-2b", 3, BaseTimeUtc.AddMinutes(2), "Project Alpha"), ct);
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-3", 4, BaseTimeUtc.AddMinutes(3), "Project Alpha"), ct);
        await realStore.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-4", 5, BaseTimeUtc.AddMinutes(4), "Project Alpha"), ct);

        IProjectConversationProjectionStore countingStore = TrustedAuthorityBoundaryProxy.Create<IProjectConversationProjectionStore>(realStore, static _ => { });
        TrustedAuthorityBoundaryProxy proxy = (TrustedAuthorityBoundaryProxy)(object)countingStore;

        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(10) };
        using WebApplicationFactory<Program> factory = CreateAuthorizedFactory(countingStore, clock, TenantAlpha, [ProjectAlpha]);
        HttpClient rawHttp = factory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(rawHttp));

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse page1 = await typedClient.GetProjectConversationAsync(ProjectAlpha, pageSize: 2, correlationId: CorrelationId, cancellationToken: ct);
        page1.Items.Select(static item => item.ItemId).ShouldBe(["item-4", "item-3"]);
        page1.Page.HasMore.ShouldBeTrue();
        string cursor1 = page1.Page.NextCursor.ShouldNotBeNull();

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse page2 = await typedClient.GetProjectConversationAsync(ProjectAlpha, cursor: cursor1, pageSize: 2, correlationId: CorrelationId, cancellationToken: ct);
        page2.Items.Select(static item => item.ItemId).ShouldBe(["item-2b", "item-2a"]);
        page2.Page.HasMore.ShouldBeTrue();
        string cursor2 = page2.Page.NextCursor.ShouldNotBeNull();

        Hexalith.ChatBot.Client.Generated.ProjectConversationResponse page3 = await typedClient.GetProjectConversationAsync(ProjectAlpha, cursor: cursor2, pageSize: 2, correlationId: CorrelationId, cancellationToken: ct);
        page3.Items.Select(static item => item.ItemId).ShouldBe(["item-1"]);
        page3.Page.HasMore.ShouldBeFalse();
        page3.Page.NextCursor.ShouldBeNull();

        // Altered cursor must fail safely without reading the store or leaking key material.
        int callsBeforeInvalidCursors = proxy.Calls.Count;
        using HttpResponseMessage alteredResp = await SendWithCorrelationAsync(
            rawHttp,
            $"/api/v1/projects/{ProjectAlpha}/conversation?pageSize=2&cursor={Uri.EscapeDataString(cursor1 + "X")}",
            ct);
        alteredResp.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string alteredBody = await alteredResp.Content.ReadAsStringAsync(ct);
        alteredBody.ShouldNotContain("item-3", Case.Insensitive);
        alteredBody.ShouldNotContain(cursor1, Case.Sensitive);

        // Advance deterministic clock past cursor TTL -> expired cursor must fail closed without touching the store.
        clock.UtcNow += ProjectConversationCursorPosition.DefaultLifetime + TimeSpan.FromSeconds(1);
        using HttpResponseMessage expiredResp = await SendWithCorrelationAsync(
            rawHttp,
            $"/api/v1/projects/{ProjectAlpha}/conversation?pageSize=2&cursor={Uri.EscapeDataString(cursor1)}",
            ct);
        expiredResp.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string expiredBody = await expiredResp.Content.ReadAsStringAsync(ct);
        expiredBody.ShouldContain("\"code\":\"authorization_denied\"");
        expiredBody.ShouldNotContain("item-3", Case.Insensitive);
        expiredBody.ShouldNotContain(cursor1, Case.Sensitive);

        proxy.Calls.Count.ShouldBe(callsBeforeInvalidCursors, "invalid or expired cursors must fail before touching the projection store");
    }

    [Fact]
    public async Task HealthyBaselineConversationReadShouldMeetTwoSecondP95AndRecordMetadataOnlyTelemetry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        // Materialize at BaseTimeUtc + 12s, then advance the read clock by 5 hours so we prove lag records true
        // materialization delay (12s), NOT growing idle message age (18000s).
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddSeconds(12) };
        InMemoryProjectConversationProjectionStore store = new(clock: clock);
        await store.UpsertAsync(Item(TenantAlpha, ProjectAlpha, "item-001", 1, BaseTimeUtc, "Project Alpha"), ct);

        // Legacy row without a recorded ProjectedAtUtc must omit lag emission rather than fabricating lag.
        InMemoryProjectConversationProjectionStore legacyStore = new();
        await legacyStore.UpsertAsync(Item(TenantAlpha, ProjectBeta, "item-legacy-001", 1, BaseTimeUtc, "Legacy Project"), ct);

        clock.UtcNow = BaseTimeUtc.AddHours(5);
        using WebApplicationFactory<Program> factory = CreateAuthorizedFactory(store, clock, TenantAlpha, [ProjectAlpha]);
        ChatBotMetrics metrics = (ChatBotMetrics)factory.Services.GetRequiredService<IChatBotMetrics>();

        List<(string Instrument, double Value, Dictionary<string, string?> Tags)> metricRecords = [];
        using MeterListener meterListener = new();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (ReferenceEquals(instrument.Meter, metrics.Meter) &&
                instrument.Name is ChatBotMetrics.ProjectConversationReadLatencyInstrumentName or ChatBotMetrics.ProjectConversationProjectionLagInstrumentName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            Dictionary<string, string?> tagMap = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                tagMap[tag.Key] = tag.Value?.ToString();
            }

            lock (metricRecords)
            {
                metricRecords.Add((instrument.Name, value, tagMap));
            }
        });
        meterListener.Start();

        const string testCorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5F31";
        List<Activity> activities = [];
        using ActivityListener activityListener = new()
        {
            ShouldListenTo = source => source.Name == EventStoreDomainTelemetry.ActivitySourceName("chatbot"),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "chatbot.project_conversation.read" &&
                    string.Equals(activity.GetTagItem("chatbot.correlation_id")?.ToString(), testCorrelationId, StringComparison.Ordinal))
                {
                    lock (activities)
                    {
                        activities.Add(activity);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(activityListener);

        HttpClient rawHttp = factory.CreateClient();
        ChatBotClient typedClient = new(new Hexalith.ChatBot.Client.Generated.Client(rawHttp));

        const int sampleCount = 25;
        double[] durationsMs = new double[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            long start = Stopwatch.GetTimestamp();
            Hexalith.ChatBot.Client.Generated.ProjectConversationResponse response = await typedClient
                .GetProjectConversationAsync(ProjectAlpha, pageSize: 25, correlationId: testCorrelationId, cancellationToken: ct);
            durationsMs[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            response.Status.ShouldBe(Hexalith.ChatBot.Client.Generated.ProjectConversationReadStatus.Current);
        }

        Array.Sort(durationsMs);
        double p95Ms = durationsMs[(int)Math.Ceiling(sampleCount * 0.95) - 1];
        p95Ms.ShouldBeLessThan(2000.0, "healthy baseline conversation read p95 must stay below 2 seconds (NFR24)");

        var latencySamples = metricRecords.Where(static m => m.Instrument == ChatBotMetrics.ProjectConversationReadLatencyInstrumentName).ToArray();
        latencySamples.Length.ShouldBe(sampleCount);
        foreach (var sample in latencySamples)
        {
            sample.Value.ShouldBeGreaterThanOrEqualTo(0);
            sample.Tags.Keys.ShouldBe([ChatBotMetrics.TenantTagName, ChatBotMetrics.StatusTagName], ignoreOrder: true);
            sample.Tags[ChatBotMetrics.TenantTagName].ShouldBe(TenantAlpha);
            sample.Tags[ChatBotMetrics.StatusTagName].ShouldBe("current");
        }

        var lagSamples = metricRecords.Where(static m => m.Instrument == ChatBotMetrics.ProjectConversationProjectionLagInstrumentName).ToArray();
        lagSamples.Length.ShouldBe(sampleCount);
        lagSamples[0].Value.ShouldBe(12.0, 0.001);
        lagSamples[0].Tags.Keys.ShouldBe([ChatBotMetrics.TenantTagName]);
        lagSamples[0].Tags[ChatBotMetrics.TenantTagName].ShouldBe(TenantAlpha);

        activities.Count.ShouldBe(sampleCount);
        Activity span = activities[0];
        span.GetTagItem("chatbot.tenant").ShouldBe(TenantAlpha);
        span.GetTagItem("chatbot.scope").ShouldBe("tenant-project-conversation");
        span.GetTagItem("chatbot.correlation_id").ShouldBe(testCorrelationId);
        span.GetTagItem("chatbot.read.status").ShouldBe("current");
        Convert.ToDouble(span.GetTagItem("chatbot.projection.lag_s")).ShouldBe(12.0, 0.001);
        string allSpanTags = string.Join(";", span.Tags.Select(static t => $"{t.Key}={t.Value}"));
        allSpanTags.ShouldNotContain("Project Alpha", Case.Insensitive);

        // Verify legacy row without ProjectedAtUtc emits read latency but does NOT fabricate projection lag.
        using WebApplicationFactory<Program> legacyFactory = CreateAuthorizedFactory(legacyStore, clock, TenantAlpha, [ProjectBeta]);
        ChatBotMetrics legacyMetrics = (ChatBotMetrics)legacyFactory.Services.GetRequiredService<IChatBotMetrics>();
        int legacyLagSamples = 0;
        using MeterListener legacyListener = new();
        legacyListener.InstrumentPublished = (instrument, listener) =>
        {
            if (ReferenceEquals(instrument.Meter, legacyMetrics.Meter) &&
                instrument.Name == ChatBotMetrics.ProjectConversationProjectionLagInstrumentName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        legacyListener.SetMeasurementEventCallback<double>((_, _, _, _) => Interlocked.Increment(ref legacyLagSamples));
        legacyListener.Start();

        ChatBotClient legacyClient = new(new Hexalith.ChatBot.Client.Generated.Client(legacyFactory.CreateClient()));
        _ = await legacyClient.GetProjectConversationAsync(ProjectBeta, pageSize: 25, correlationId: CorrelationId, cancellationToken: ct);
        Volatile.Read(ref legacyLagSamples).ShouldBe(0);
    }

    [Fact]
    public async Task ProjectionStoresShouldPublishDetailSignalForEnrichmentWritesAndSuppressStaleRedeliveries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RecordingChangePublisher inMemoryPublisher = new();
        RecordingChangePublisher readModelPublisher = new();
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddSeconds(5) };

        IProjectConversationProjectionStore[] stores =
        [
            new InMemoryProjectConversationProjectionStore(inMemoryPublisher, clock),
            new ReadModelProjectConversationProjectionStore(new RecordingReadModelStore(), readModelPublisher, clock),
        ];
        RecordingChangePublisher[] publishers = [inMemoryPublisher, readModelPublisher];

        for (int i = 0; i < stores.Length; i++)
        {
            IProjectConversationProjectionStore store = stores[i];
            RecordingChangePublisher publisher = publishers[i];

            // Base association item (1 publish).
            ProjectConversationItemView association = Item(TenantAlpha, ProjectAlpha, "assoc-item-1", 1, BaseTimeUtc, "Project Alpha");
            await store.UpsertAsync(association, ct);
            publisher.DetailCalls.Count.ShouldBe(1);

            // 1. Source email enrichment publishes when enriching an existing item.
            await store.UpsertSourceEmailAsync(new ProjectConversationSourceEmailView(
                TenantAlpha,
                association.IntakeId,
                association.SourceMailboxId,
                "graph-enriched-1",
                "<enriched@example.test>",
                association.SourceConversationId,
                association.SourceThreadId,
                BaseTimeUtc,
                BaseTimeUtc,
                BaseTimeUtc,
                "UTC",
                "Microsoft 365 mailbox",
                AssociationCandidateView.MailboxSourceProvenance,
                "metadata_only",
                "collaboration_input",
                ProjectConversationSourceEmailView.CurrentSchemaVersion,
                2,
                CorrelationId), ct);
            publisher.DetailCalls.Count.ShouldBe(2);

            // 2. Participant resolution enrichment publishes when materializing against an existing association.
            await store.UpsertParticipantResolutionAsync(new ParticipantResolutionView(
                TenantAlpha,
                "res-001",
                association.IntakeId,
                association.SourceMailboxId,
                "participant-001",
                "party-001",
                ParticipantResolutionStatus.Resolved,
                null,
                [],
                ProjectConversationParticipantDisplayKind.InternalParticipant,
                "Member One",
                "ev-part-001",
                "fp-part-001",
                ParticipantResolutionView.CurrentSchemaVersion,
                ParticipantResolutionView.MailboxSourceProvenance,
                ParticipantResolutionView.CurrentDerivationKernelVersion,
                ParticipantResolutionView.MetadataOnlyRedactionState,
                ParticipantResolutionView.CollaborationRetentionClass,
                3,
                CorrelationId,
                BaseTimeUtc,
                BaseTimeUtc), ct);
            publisher.DetailCalls.Count.ShouldBe(3);

            // 3. Attachment references, storage outcome, and safety outcome publish when materializing attachment items.
            ProjectConversationAttachmentReferenceView attRef = new(
                TenantAlpha,
                association.IntakeId,
                "att-001",
                0,
                "spec.pdf",
                "application/pdf",
                1024,
                ProjectConversationAttachmentStatus.Captured,
                ProjectConversationAttachmentStatus.Pending,
                ProjectConversationAttachmentStatus.Pending,
                null,
                null,
                "unique",
                "none",
                "pending",
                [],
                "none",
                "captured",
                "metadata_only",
                "collaboration_input",
                4,
                CorrelationId);
            await store.UpsertAttachmentReferencesAsync(new ProjectConversationAttachmentSetView(
                TenantAlpha,
                association.IntakeId,
                [attRef],
                4,
                CorrelationId), ct);
            publisher.DetailCalls.Count.ShouldBe(4);

            await store.UpsertAttachmentStorageOutcomeAsync(new ProjectConversationAttachmentStorageOutcomeView(
                TenantAlpha,
                ProjectAlpha,
                association.AssociationId,
                association.IntakeId,
                "att-001",
                0,
                ProjectConversationAttachmentStatus.Captured,
                "folder-001",
                "file-001",
                "unique",
                "none",
                "pending",
                [],
                5,
                CorrelationId), ct);
            publisher.DetailCalls.Count.ShouldBe(5);

            await store.UpsertAttachmentSafetyOutcomeAsync(new ProjectConversationAttachmentSafetyOutcomeView(
                TenantAlpha,
                ProjectAlpha,
                association.AssociationId,
                association.IntakeId,
                "att-001",
                0,
                ProjectConversationAttachmentStatus.Captured,
                "eligible",
                [],
                "none",
                "none",
                "clean",
                6,
                CorrelationId,
                "none"), ct);
            publisher.DetailCalls.Count.ShouldBe(6);

            // 4. Task intent enrichment publishes when attaching to an existing conversation item.
            TaskIntentRecord intent = TaskIntent(TenantAlpha, ProjectAlpha, "intent-001", 7, "summary") with
            {
                SourceMessageId = association.ItemId,
            };
            await store.UpsertTaskIntentAsync(intent, ct);
            publisher.DetailCalls.Count.ShouldBe(7);

            // 5. Duplicate/stale approval, failure, and AI outcome redeliveries must NOT emit spurious signals.
            ApprovalEventView newerApproval = new(TenantAlpha, ProjectAlpha, "appr-001", ApprovalEventKind.Request, ApprovalStatus.Pending, BaseTimeUtc, 10, CorrelationId);
            await store.UpsertApprovalEventAsync(newerApproval, ct);
            int countAfterApproval = publisher.DetailCalls.Count;
            await store.UpsertApprovalEventAsync(newerApproval, ct);
            publisher.DetailCalls.Count.ShouldBe(countAfterApproval, "duplicate approval redelivery must not emit spurious signal");

            FailureStateEventView failureEvent = new(TenantAlpha, ProjectAlpha, FailureStateKind.RetryQueued, FailureStatus.Retryable, "dependency_degraded", BaseTimeUtc, 11, CorrelationId, "op-001");
            await store.UpsertFailureStateEventAsync(failureEvent, ct);
            int countAfterFailure = publisher.DetailCalls.Count;
            countAfterFailure.ShouldBe(countAfterApproval + 1);
            await store.UpsertFailureStateEventAsync(failureEvent, ct);
            publisher.DetailCalls.Count.ShouldBe(countAfterFailure, "duplicate failure redelivery must not emit spurious signal");

            AiOutcomeEventView newerAi = new(
                TenantAlpha,
                ProjectAlpha,
                AiOutcomeKind.Proposal,
                AiOutcomeStatus.Proposed,
                BaseTimeUtc,
                12,
                CorrelationId,
                "ai-actor",
                "ai",
                ProposalId: "prop-001");
            await store.UpsertAiOutcomeEventAsync(newerAi, ct);
            int countAfterAi = publisher.DetailCalls.Count;
            countAfterAi.ShouldBe(countAfterFailure + 1);

            await store.UpsertAiOutcomeEventAsync(newerAi, ct);
            publisher.DetailCalls.Count.ShouldBe(countAfterAi, "duplicate AI outcome redelivery must not publish a projection-changed signal");

            // Stale lower-version task intent and association upserts must also be ignored silently.
            await store.UpsertTaskIntentAsync(intent with { SourceVersion = 6 }, ct);
            await store.UpsertAsync(association with { SourceVersion = 0 }, ct);
            publisher.DetailCalls.Count.ShouldBe(countAfterAi);

            // Verify ProjectedAtUtc was stamped on materialized rows.
            ProjectConversationPage page = await store.ReadPageAsync(TenantAlpha, ProjectAlpha, null, 25, ct);
            page.LatestItem.ShouldNotBeNull().ProjectedAtUtc.ShouldBe(clock.UtcNow);
        }
    }

    [Fact]
    public async Task DegradedProjectionStoreShouldReturnTruthfulDegradedStateWithCorrelationAndNoStoreCacheHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IProjectConversationProjectionStore failingStore = new FailingProjectConversationProjectionStore(
            new TimeoutException("secret-redis-host:6379 timed out"));
        TrustedAuthorityClock clock = new() { UtcNow = BaseTimeUtc.AddMinutes(1) };
        using WebApplicationFactory<Program> factory = CreateAuthorizedFactory(failingStore, clock, TenantAlpha, [ProjectAlpha]);
        HttpClient rawHttp = factory.CreateClient();

        using HttpResponseMessage response = await SendWithCorrelationAsync(rawHttp, $"/api/v1/projects/{ProjectAlpha}/conversation", ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl?.Private.ShouldBeTrue();
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
        response.Headers.Vary.ShouldContain("Authorization");

        string body = await response.Content.ReadAsStringAsync(ct);
        body.ShouldNotContain("secret-redis-host", Case.Insensitive);
        body.ShouldNotContain("TimeoutException", Case.Insensitive);

        ProjectConversationResponse? payload = JsonSerializer.Deserialize<ProjectConversationResponse>(
            body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        payload.ShouldNotBeNull();
        payload.Status.ShouldBe(ProjectConversationReadStatus.Degraded);
        payload.ConversationState.ShouldBe(LifecycleState.Failed);
        payload.CorrelationId.ShouldBe(CorrelationId);
        payload.SafeNextAction.ShouldBe("retry-later");
        payload.Items.ShouldBeEmpty();
        payload.Page.IsAllCoveringEmpty.ShouldBeFalse();
    }

    private static WebApplicationFactory<Program> CreateAuthorizedFactory(
        IProjectConversationProjectionStore store,
        TrustedAuthorityClock clock,
        string tenantId,
        string[] authorizedProjects)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                RegressionAuthorityFixture.AddOwners(services);
                RegressionAuthorityFixture.AddSyntheticAdmission(services);
                services.RemoveAll<ISystemClock>();
                services.AddSingleton<ISystemClock>(clock);
                services.RemoveAll<ServiceClientGrantProjectionCache>();
                services.AddSingleton(new ServiceClientGrantProjectionCache(clock));
                services.RemoveAll<IProjectConversationProjectionStore>();
                services.AddSingleton(store);
                services.AddFixturePrincipalAuthentication()
                    .AddSingleton<IStartupFilter>(new ScopedPrincipalStartupFilter(tenantId, authorizedProjects));
            }));

    private static async Task<HttpResponseMessage> SendWithCorrelationAsync(HttpClient client, string path, CancellationToken ct)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Correlation-Id", CorrelationId);
        return await client.SendAsync(request, ct).ConfigureAwait(false);
    }

    private static HubConnection BuildHubConnection(TestServer server, string token)
        => new HubConnectionBuilder()
            .WithUrl(
                new Uri(server.BaseAddress, ChatBotProjectConversationHub.HubPath),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                    options.Transports = HttpTransportType.LongPolling;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                })
            .Build();

    private static ProjectConversationItemView Item(
        string tenantId,
        string projectId,
        string itemId,
        long sourceVersion,
        DateTimeOffset occurredAt,
        string projectDisplayName)
        => new(
            tenantId,
            projectId,
            projectDisplayName,
            itemId,
            $"intake:{itemId}",
            ProjectConversationItemKind.EmailDerived,
            ProjectConversationActorKind.Mailbox,
            "Mailbox intake",
            occurredAt,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            0.95,
            $"assoc:{itemId}",
            "mailbox-001",
            $"graph:{itemId}",
            $"<msg-{itemId}@example.test>",
            $"conv:{projectId}",
            "thread-001",
            occurredAt,
            occurredAt,
            occurredAt,
            "UTC",
            "Microsoft 365 mailbox",
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            ProjectConversationItemView.CurrentSchemaVersion,
            sourceVersion,
            CorrelationId);

    private static TaskIntentRecord TaskIntent(
        string tenantId,
        string projectId,
        string taskIntentId,
        long sourceVersion,
        string summary)
        => new(
            taskIntentId,
            tenantId,
            projectId,
            "source-message-001",
            "actor-001",
            summary,
            ProjectConversationDetectedActionKind.RequestAction,
            [],
            "detector.v1",
            0.9,
            BaseTimeUtc,
            TaskIntentState.Captured,
            "policy.v1",
            "task_intent_captured",
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            sourceVersion,
            CorrelationId);

    private sealed class ScopedPrincipalStartupFilter(string tenantId, string[] authorizedProjects) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    List<Claim> claims =
                    [
                        new("sub", "actor-alpha"),
                        new("eventstore:tenant", tenantId),
                    ];
                    foreach (string project in authorizedProjects)
                    {
                        claims.Add(new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, project));
                    }

                    context.User = RegressionAuthorityFixture.Principal(
                        new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
                        bindTenant: true);
                    await nextMiddleware().ConfigureAwait(false);
                });
                next(app);
            };
    }

    private sealed class RecordingReadModelStore : IReadModelStore
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _etags = new(StringComparer.Ordinal);
        private int _version;

        public int ReadCount { get; private set; }

        public IReadOnlyCollection<string> SavedKeys => _values.Keys;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadCount++;
            return Task.FromResult(_values.TryGetValue(key, out object? value)
                ? new ReadModelEntry<TValue>((TValue)value, _etags[key])
                : new ReadModelEntry<TValue>(null, null));
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            _values[key] = value;
            _etags[key] = $"etag-{++_version}";
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = _etags.GetValueOrDefault(key, string.Empty);
            if (!string.Equals(current, etag, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            _values[key] = value;
            _etags[key] = $"etag-{++_version}";
            return Task.FromResult(true);
        }
    }

    private sealed class DenyingOwnerAuthorityProvider(string evidenceId) : IChatBotOwnerAuthorityProvider
    {
        public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(new ChatBotOwnerAuthorityEvidence(
                request,
                evidenceId,
                Version: "v1",
                ObservedAt: BaseTimeUtc,
                RevocationCheckedAt: BaseTimeUtc,
                ExpiresAt: BaseTimeUtc.AddMinutes(5),
                IsAllowed: false,
                IsRevoked: true));
    }

    private sealed class StaleOwnerAuthorityProvider(ISystemClock clock) : IChatBotOwnerAuthorityProvider
    {
        public ValueTask<ChatBotOwnerAuthorityEvidence?> GetAuthorityAsync(ChatBotOwnerAuthorityRequest request, CancellationToken cancellationToken)
        {
            DateTimeOffset staleAt = clock.UtcNow.AddHours(-2);
            return ValueTask.FromResult<ChatBotOwnerAuthorityEvidence?>(new ChatBotOwnerAuthorityEvidence(
                request,
                "stale-evidence",
                Version: "v1",
                ObservedAt: staleAt,
                RevocationCheckedAt: staleAt,
                ExpiresAt: staleAt.AddMinutes(5),
                IsAllowed: true,
                IsRevoked: false));
        }
    }

    private sealed class FailingProjectConversationProjectionStore(Exception error) : IProjectConversationProjectionStore
    {
        public Task UpsertAsync(ProjectConversationItemView item, CancellationToken cancellationToken = default) => throw error;

        public Task<ProjectConversationSourceEmailView?> GetSourceEmailAsync(string tenantId, string intakeId, CancellationToken cancellationToken = default) => throw error;

        public Task<ProjectConversationSourceEmailView?> ReadSourceEmailAsync(string tenantId, string intakeId, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertSourceEmailAsync(ProjectConversationSourceEmailView source, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertParticipantResolutionAsync(ParticipantResolutionView participant, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertAttachmentReferencesAsync(ProjectConversationAttachmentSetView attachments, CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<ProjectConversationAttachmentStorageCandidate>> GetAttachmentStorageCandidatesAsync(string tenantId, string intakeId, CancellationToken cancellationToken = default) => throw error;

        public Task<ProjectConversationIngestionSource?> GetIngestionSourceAsync(string tenantId, string projectId, string associationId, string intakeId, CancellationToken cancellationToken = default) => throw error;

        public Task<bool> UpsertAttachmentStorageOutcomeAsync(ProjectConversationAttachmentStorageOutcomeView outcome, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertAttachmentSafetyOutcomeAsync(ProjectConversationAttachmentSafetyOutcomeView outcome, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertApprovalEventAsync(ApprovalEventView approval, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertFailureStateEventAsync(FailureStateEventView failure, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertAiOutcomeEventAsync(AiOutcomeEventView outcome, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertTaskIntentAsync(TaskIntentRecord record, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertAiActionProposalAsync(string tenantId, AiActionProposalRecord proposal, CancellationToken cancellationToken = default) => throw error;

        public Task UpsertProjectConversationMessageAsync(Hexalith.ChatBot.Server.Governance.Conversations.ProjectConversationMessageAppended message, CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<AiActionProposalRecord>> ReadAiActionProposalsForAssociationAsync(string tenantId, string associationId, long correctedSourceVersion, CancellationToken cancellationToken = default) => throw error;

        public Task<TaskIntentRecord?> GetTaskIntentAsync(string tenantId, string projectId, string taskIntentId, CancellationToken cancellationToken = default) => throw error;

        public Task<ProjectConversationPage> ReadPageAsync(string tenantId, string projectId, ProjectConversationCursorPosition? cursorPosition, int pageSize, CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<ProjectConversationItemView>> ReadAiContextPackageItemsAsync(string tenantId, string projectId, CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<string>> EnumerateTenantIdsAsync(CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<AdminQueueSummaryProjectionItem>> ReadOperationalQueueItemsAsync(string tenantId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => throw error;

        public Task<IReadOnlyList<ApprovalEventView>> ReadApprovalEventsAsync(string tenantId, CancellationToken cancellationToken = default) => throw error;
    }

    private sealed class RecordingChangePublisher : IProjectConversationChangePublisher
    {
        public List<string> LegacyCalls { get; } = [];

        public List<(string TenantId, long SourceVersion, string? CorrelationId)> DetailCalls { get; } = [];

        public Task PublishProjectConversationChangedAsync(string tenantId, CancellationToken cancellationToken = default)
        {
            LegacyCalls.Add(tenantId);
            return Task.CompletedTask;
        }

        public Task PublishProjectConversationProjectionChangedAsync(
            string tenantId,
            long sourceVersion,
            string? correlationId = null,
            CancellationToken cancellationToken = default)
        {
            DetailCalls.Add((tenantId, sourceVersion, correlationId));
            return Task.CompletedTask;
        }
    }
}
