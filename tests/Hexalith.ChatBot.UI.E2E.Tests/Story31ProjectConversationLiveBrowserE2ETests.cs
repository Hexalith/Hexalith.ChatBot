using System.Net;
using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using ProjectConversationProjectionChange = Hexalith.ChatBot.Contracts.Queries.ProjectConversationProjectionChange;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Story 3.1 real-browser Kestrel + Chromium + axe-core acceptance suite for the live S1 routes
/// (<c>/</c> and <c>/projects/{projectId}/conversation</c>). Covers AC5 and AC6 with zero static HTML stubs.
/// </summary>
public sealed class Story31ProjectConversationLiveBrowserE2ETests
{
    private const string ProjectAlpha = "project-alpha";
    private const string TenantAlpha = Story31ProjectConversationTestHub.Tenant;
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "No project selected")]
    [InlineData("fr", "Aucun projet sélectionné")]
    public async Task NoSelectedProjectRouteShouldRenderSingleFrontComposerShellSafeStateAndNoFabricatedContent(
        string language,
        string expectedSafeState)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient());
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, "/", language, width: 1280, height: 900);

        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-workspace-no-project']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-workspace-context']")).ToContainTextAsync(expectedSafeState);

        string bodyText = await page.Locator("body").InnerTextAsync();
        bodyText.ShouldContain(expectedSafeState);
        bodyText.ShouldNotContain("Alpha", Case.Sensitive);
        bodyText.ShouldNotContain("Beta", Case.Sensitive);
        bodyText.ShouldNotContain("Gamma", Case.Sensitive);

        // No general user file upload, no unauthorized project switcher.
        await Assertions.Expect(page.Locator("input[type='file']")).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, $"Story 3.1 no-selected-project ({language})");

        // UX-DR10: 320 CSS px responsive check without horizontal page overflow.
        await page.SetViewportSizeAsync(320, 900);
        await Assertions.Expect(page.Locator("#project-workspace-title")).ToBeVisibleAsync();
        bool hasOverflow = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1");
        hasOverflow.ShouldBeFalse("S1 no-selected-project route must not overflow horizontally at 320 CSS px");
    }

    [Theory]
    [InlineData("en", "Empty project", "Stale projection", "Dependency degraded")]
    [InlineData("fr", "Projet vide", "Projection obsolète", "Dépendance dégradée")]
    public async Task LoadingEmptyStaleAndDegradedRoutesShouldRenderExactSafeStatesSkeletonOwnerRefreshAndPassAxe(
        string language,
        string expectedEmpty,
        string expectedStale,
        string expectedDegraded)
    {
        TaskCompletionSource<ProjectConversationResponse> coldLoadGate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        int readStage = 0;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = async (projectId, _, pageSize, _) =>
            {
                int stage = Interlocked.Increment(ref readStage);
                if (stage == 1)
                {
                    return await coldLoadGate.Task;
                }

                if (stage == 2)
                {
                    return BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Stale,
                        LifecycleState.Corrected,
                        [EmailItem("item-stale-001", 2, responsibleOwnerRole: "operations", safeNextAction: "wait-for-propagation")],
                        safeNextAction: "wait-for-propagation",
                        pageSize: pageSize);
                }

                if (stage == 3)
                {
                    return BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Degraded,
                        LifecycleState.Failed,
                        [],
                        safeNextAction: "retry-later",
                        pageSize: pageSize);
                }

                return BuildResponse(
                    projectId,
                    ProjectConversationReadStatus.Current,
                    LifecycleState.Associated,
                    [EmailItem("item-recovered-001", 3)],
                    safeNextAction: "none",
                    pageSize: pageSize);
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        await context.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = $"c={language}|uic={language}", Url = fixture.BaseUri }]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        await page.SetViewportSizeAsync(1280, 900);

        (await page.GotoAsync($"{fixture.BaseUri}/projects/{ProjectAlpha}/conversation"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");

        // 1. Loading state: aria-busy="true" on body node + layout-matched FluentSkeleton.
        ILocator bodyRegion = page.Locator(".chatbot-project-conversation__body");
        await Assertions.Expect(bodyRegion).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-loading']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-skeleton'] .fluent-skeleton.chatbot-skeleton")).ToHaveCountAsync(3);

        // 2. Release cold load -> empty authorized conversation clears aria-busy on the same node, zero fabricated items.
        coldLoadGate.SetResult(BuildResponse(
            ProjectAlpha,
            ProjectConversationReadStatus.Empty,
            LifecycleState.Proposed,
            [],
            safeNextAction: "none",
            pageSize: 25));

        await Assertions.Expect(bodyRegion).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-skeleton']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-status']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-status']")).ToHaveAttributeAsync("aria-label", expectedEmpty);
        await Assertions.Expect(page.Locator(".chatbot-conversation-stream__entry")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("input[type='file']")).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, $"Story 3.1 empty conversation ({language})");

        // 3. Stale projection state: visible localized state label, responsible owner outside catalog suppression,
        // and explicit Refresh action when server SafeNextAction is wait-for-propagation.
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-status']")).ToContainTextAsync(expectedStale);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-owner']")).ToContainTextAsync("operations");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-blocked']")).ToBeVisibleAsync();
        await AssertZeroAxeViolationsAsync(page, $"Story 3.1 stale projection ({language})");

        // 4. Activate explicit Refresh action -> transitions to Degraded dependency with enabled retry action and NO contradictory empty-project UnresolvedAssociation panel.
        ILocator staleRefreshButton = page.Locator("[data-chatbot-stable-id='project-conversation-refresh']");
        await Assertions.Expect(staleRefreshButton).ToBeVisibleAsync();
        await staleRefreshButton.ClickAsync();

        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-status']")).ToContainTextAsync(expectedDegraded);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-status']")).ToHaveAttributeAsync("data-chatbot-feedback-state", "DependencyDegraded");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-blocked']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-blocked-reason='UnresolvedAssociation']")).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, $"Story 3.1 degraded dependency ({language})");

        // 5. Activate retry on degraded dependency -> recovers cleanly to active conversation.
        ILocator blockedRefreshButton = page.Locator("[data-chatbot-stable-id='project-conversation-blocked-safe-action'] fluent-button");
        await Assertions.Expect(blockedRefreshButton).ToBeVisibleAsync();
        await blockedRefreshButton.ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-recovered-001']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-blocked']")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task AuthorizationRevocationShouldClearRenderedConversationEvidenceWithoutLeakage()
    {
        int readStage = 0;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) =>
            {
                int stage = Interlocked.Increment(ref readStage);
                if (stage == 1)
                {
                    return Task.FromResult(BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Stale,
                        LifecycleState.Corrected,
                        [EmailItem("item-confidential-001", 2, projectDisplayName: "Classified Project Alpha", safeNextAction: "retry-later")],
                        projectDisplayName: "Classified Project Alpha",
                        safeNextAction: "retry-later",
                        pageSize: pageSize));
                }

                return Task.FromException<ProjectConversationResponse>(new HexalithChatBotApiException<ProblemDetails>(
                    "denied",
                    403,
                    "denied",
                    new Dictionary<string, IEnumerable<string>>(),
                    new ProblemDetails
                    {
                        Code = "authorization_denied",
                        Message = "Access denied.",
                        Retryable = false,
                        ClientAction = ProblemDetailsClientAction.None,
                    },
                    null));
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", 1280, 900);

        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-confidential-001']")).ToBeVisibleAsync();

        // Trigger refresh after revocation: private conversation evidence must be cleared immediately.
        await page.Locator("[data-chatbot-stable-id='project-conversation-blocked-safe-action'] fluent-button").ClickAsync();

        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-workspace-unauthorized']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-confidential-001']")).ToHaveCountAsync(0);
        string contextText = await page.Locator("[data-chatbot-stable-id='project-conversation-context']").InnerTextAsync();
        contextText.ShouldNotContain("Loading", Case.Insensitive);
        string bodyText = await page.Locator("body").InnerTextAsync();
        bodyText.ShouldNotContain("Classified Project Alpha");
        await AssertZeroAxeViolationsAsync(page, "Story 3.1 revoked authorization denial");
    }

    [Fact]
    public async Task RealScrollportScrollOnFullPaginatedConversationShouldPreservePositionOnSignalRNudgeWithoutLoadingOlder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Channel<string> joinedDetailGroups = Channel.CreateUnbounded<string>();

        WebApplicationBuilder hubBuilder = WebApplication.CreateSlimBuilder();
        _ = hubBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _ = hubBuilder.Logging.SetMinimumLevel(LogLevel.Warning);
        _ = hubBuilder.Services.AddSingleton(joinedDetailGroups);
        _ = hubBuilder.Services.AddSignalR();
        WebApplication hubHost = hubBuilder.Build();
        await using var hubHostLifetime = hubHost.ConfigureAwait(true);
        _ = hubHost.MapHub<Story31ProjectConversationTestHub>(ProjectConversationProjectionChange.HubPath);
        await hubHost.StartAsync(ct);
        IHubContext<Story31ProjectConversationTestHub> hubContext =
            hubHost.Services.GetRequiredService<IHubContext<Story31ProjectConversationTestHub>>();

        int serverVersion = 1;
        await using LiveChatBotUiHost host = new(
            createClient: () => new FakeChatBotClient
            {
                ProjectConversationRead = (projectId, _, pageSize, _) =>
                {
                    int version = Volatile.Read(ref serverVersion);
                    // Full 25-item page 1 with HasMore = true: version 2 adds item-026 and rolls item-001 off page 1.
                    int start = version >= 2 ? 2 : 1;
                    ProjectConversationItem[] items = Enumerable.Range(start, 25)
                        .Reverse()
                        .Select(i => EmailItem($"item-{i:D3}", i))
                        .ToArray();
                    return Task.FromResult(BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Current,
                        LifecycleState.Associated,
                        items,
                        nextCursor: version >= 2 ? "opaque-cursor-v2" : "opaque-cursor-v1",
                        hasMore: true,
                        pageSize: pageSize));
                },
            },
            configureServices: services => services.AddSingleton(new ChatBotHubEndpoint(
                new Uri(hubHost.Urls.Single()),
                static () => Task.FromResult<string?>("fixture-token"))));
        _ = host.Server;

        using IPlaywright playwright = await Playwright.CreateAsync();
        string? chrome = RealRenderFixture.ResolveChromeExecutable();
        await using IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(chrome) ? null : chrome,
            Args = ["--no-sandbox", "--disable-dev-shm-usage"],
        });

        await using IBrowserContext context = await browser.NewContextAsync();
        IPage page = await OpenRouteAsync(context, host.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", 1280, 900);

        string joinedGroup = await joinedDetailGroups.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), ct);
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-025']")).ToBeVisibleAsync();

        // Scroll the real FrontComposer content scrollport directly without clicking "Load older messages".
        bool scrolled = await page.EvaluateAsync<bool>(
            """
            () => {
                const port = document.querySelector('.fluent-layout-item[area="content"], .fc-shell-content, .fluent-layout[global-scrollbar]');
                if (!port) { return false; }
                port.scrollTop = 600;
                return port.scrollTop > 48 && window.HexalithChatBot.isConversationScrolled(48);
            }
            """);
        scrolled.ShouldBeTrue("FrontComposer content scrollport must scroll and be detected by HexalithChatBot.isConversationScrolled");

        Volatile.Write(ref serverVersion, 2);
        await hubContext.Clients.Group(joinedGroup).SendAsync(
            ProjectConversationProjectionChange.DetailMethod,
            ProjectConversationProjectionChange.ProjectionType,
            TenantAlpha,
            null,
            new Dictionary<string, string> { ["sourceVersion"] = "26", ["correlationId"] = CorrelationId },
            ct);

        ILocator newUpdatesButton = page.Locator("[data-chatbot-stable-id='project-conversation-new-updates']");
        await Assertions.Expect(newUpdatesButton).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-026']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-001']")).ToHaveCountAsync(1);

        await newUpdatesButton.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-026']")).ToBeVisibleAsync();
        await Assertions.Expect(newUpdatesButton).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task SignalRDetailNudgeWhileReadingHistoryShouldPreservePositionAndExposeKeyboardNewUpdatesAction()
    {
        const string untrustedSignalText = "UNTRUSTED-SIGNAL-INJECTION-DO-NOT-RENDER";
        CancellationToken ct = TestContext.Current.CancellationToken;
        Channel<string> joinedDetailGroups = Channel.CreateUnbounded<string>();

        WebApplicationBuilder hubBuilder = WebApplication.CreateSlimBuilder();
        _ = hubBuilder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _ = hubBuilder.Logging.SetMinimumLevel(LogLevel.Warning);
        _ = hubBuilder.Services.AddSingleton(joinedDetailGroups);
        _ = hubBuilder.Services.AddSignalR();
        WebApplication hubHost = hubBuilder.Build();
        await using var hubHostLifetime = hubHost.ConfigureAwait(true);
        _ = hubHost.MapHub<Story31ProjectConversationTestHub>(ProjectConversationProjectionChange.HubPath);
        await hubHost.StartAsync(ct);
        IHubContext<Story31ProjectConversationTestHub> hubContext =
            hubHost.Services.GetRequiredService<IHubContext<Story31ProjectConversationTestHub>>();

        int serverVersion = 1;
        int currentPageReads = 0;

        await using LiveChatBotUiHost host = new(
            createClient: () => new FakeChatBotClient
            {
                ProjectConversationRead = (projectId, cursor, pageSize, readCt) =>
                {
                    if (!string.IsNullOrWhiteSpace(cursor))
                    {
                        return Task.FromResult(BuildResponse(
                            projectId,
                            ProjectConversationReadStatus.Current,
                            LifecycleState.Associated,
                            [EmailItem("item-older-001", 1)],
                            nextCursor: null,
                            hasMore: false,
                            pageSize: pageSize));
                    }

                    Interlocked.Increment(ref currentPageReads);
                    int version = Volatile.Read(ref serverVersion);
                    List<ProjectConversationItem> items = version >= 2
                        ? [EmailItem("item-newest-002", 3), EmailItem("item-page1-001", 2)]
                        : [EmailItem("item-page1-001", 2)];

                    return Task.FromResult(BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Current,
                        LifecycleState.Associated,
                        items,
                        nextCursor: "opaque-cursor-page-2",
                        hasMore: true,
                        pageSize: pageSize));
                },
            },
            configureServices: services => services.AddSingleton(new ChatBotHubEndpoint(
                new Uri(hubHost.Urls.Single()),
                static () => Task.FromResult<string?>("fixture-token"))));
        _ = host.Server;

        using IPlaywright playwright = await Playwright.CreateAsync();
        string? chrome = RealRenderFixture.ResolveChromeExecutable();
        await using IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(chrome) ? null : chrome,
            Args = ["--no-sandbox", "--disable-dev-shm-usage"],
        });

        await using IBrowserContext context = await browser.NewContextAsync();
        IPage page = await OpenRouteAsync(context, host.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", 1280, 900);

        // Wait for SignalR client to join the bounded project-conversation detail group.
        string joinedGroup = await joinedDetailGroups.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), ct);
        joinedGroup.ShouldBe($"{ProjectConversationProjectionChange.ProjectionType}:detail:{TenantAlpha}");

        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-page1-001']")).ToBeVisibleAsync();

        // Load older history so the user is actively reading older entries.
        await page.Locator("[data-chatbot-stable-id='project-conversation-load-older']").ClickAsync();
        ILocator olderEntry = page.Locator("[data-chatbot-conversation-item-id='item-older-001']");
        await Assertions.Expect(olderEntry).ToBeVisibleAsync();

        int readsBeforeNudge = Volatile.Read(ref currentPageReads);

        // Commit new server entry and push bounded SignalR ProjectionChangedDetail nudge (with untrusted decoy metadata).
        Volatile.Write(ref serverVersion, 2);
        await hubContext.Clients.Group(joinedGroup).SendAsync(
            ProjectConversationProjectionChange.DetailMethod,
            ProjectConversationProjectionChange.ProjectionType,
            TenantAlpha,
            null,
            new Dictionary<string, string>
            {
                ["sourceVersion"] = "3",
                ["correlationId"] = CorrelationId,
                ["decoyPayload"] = untrustedSignalText,
            },
            ct);

        // Keyboard-reachable "Show new updates" button appears; existing reading position stays intact; decoy text absent.
        ILocator newUpdatesButton = page.Locator("[data-chatbot-stable-id='project-conversation-new-updates']");
        await Assertions.Expect(newUpdatesButton).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-new-updates-banner']")).ToHaveAttributeAsync("role", "status");
        Volatile.Read(ref currentPageReads).ShouldBeGreaterThan(readsBeforeNudge, "SignalR nudge must trigger an authoritative typed re-query");
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-newest-002']")).ToHaveCountAsync(0);
        await Assertions.Expect(olderEntry).ToBeVisibleAsync();
        (await page.Locator("body").InnerTextAsync()).ShouldNotContain(untrustedSignalText);
        await AssertZeroAxeViolationsAsync(page, "Story 3.1 pending new-updates banner");

        // Activate "Show new updates" via keyboard Enter -> applies authoritative newest item and dismisses banner.
        await newUpdatesButton.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-id='item-newest-002']")).ToBeVisibleAsync();
        await Assertions.Expect(olderEntry).ToBeVisibleAsync();
        await Assertions.Expect(newUpdatesButton).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, "Story 3.1 applied updates");
    }

    private static async Task<IPage> OpenRouteAsync(
        IBrowserContext context,
        string baseUri,
        string route,
        string language,
        int width,
        int height)
    {
        await context.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = $"c={language}|uic={language}", Url = baseUri }]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        await page.SetViewportSizeAsync(width, height);
        (await page.GotoAsync(baseUri + route))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        return page;
    }

    private static async Task AssertZeroAxeViolationsAsync(IPage page, string scenario)
    {
        AxeResult result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = RunOnlyOptions.Tags("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"),
        });
        string summary = string.Join(
            Environment.NewLine,
            result.Violations.Select(v => $"{v.Id} ({v.Impact}): {v.Help} -> {string.Join(", ", v.Nodes.Select(n => string.Join(" ", n.Target)))}"));
        result.Violations.ShouldBeEmpty($"axe-core violations in scenario '{scenario}':{Environment.NewLine}{summary}");
    }

    private static ProjectConversationResponse BuildResponse(
        string projectId,
        ProjectConversationReadStatus status,
        LifecycleState conversationState,
        IReadOnlyList<ProjectConversationItem> items,
        string projectDisplayName = "Authorized Project",
        string? nextCursor = null,
        bool hasMore = false,
        string safeNextAction = "none",
        int pageSize = 25)
        => new()
        {
            ProjectId = projectId,
            ProjectDisplayName = projectDisplayName,
            TenantContext = TenantAlpha,
            Status = status,
            ConversationState = conversationState,
            Items = items.ToList(),
            Page = new ProjectConversationCursorPage
            {
                NextCursor = nextCursor,
                HasMore = hasMore,
                PageSize = pageSize,
                IsAllCoveringEmpty = items.Count == 0 && !hasMore && status == ProjectConversationReadStatus.Empty,
            },
            SourceProvenance = ProjectConversationResponseSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationResponseRedactionState.Metadata_only,
            RetentionClass = ProjectConversationResponseRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationResponseSchemaVersion.Chatbot_projectConversationResponse_v1,
            CorrelationId = CorrelationId,
            SafeNextAction = safeNextAction,
        };

    private static ProjectConversationItem EmailItem(
        string itemId,
        long sourceVersion,
        string projectDisplayName = "Authorized Project",
        string? responsibleOwnerRole = null,
        string safeNextAction = "none")
        => new()
        {
            ItemId = itemId,
            Kind = ProjectConversationItemKind.EmailDerived,
            ActorKind = ProjectConversationActorKind.Mailbox,
            ActorLabel = "Mailbox intake",
            OccurredAt = BaseTimeUtc.AddMinutes(sourceVersion),
            LifecycleState = LifecycleState.Associated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.94,
            AssociationId = $"01ARZ3NDEKTSV4RRFFQ69G5F{sourceVersion:D2}",
            SourceMailboxId = "controlled-mailbox-001",
            SourceProviderMessageId = $"graph-{itemId}",
            SourceConversationId = "conversation-001",
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationItemRedactionState.Metadata_only,
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            SourceVersion = sourceVersion,
            CorrelationId = CorrelationId,
            ProjectId = ProjectAlpha,
            ProjectDisplayName = projectDisplayName,
            ResponsibleOwnerRole = responsibleOwnerRole,
            SafeNextAction = safeNextAction,
        };
}
