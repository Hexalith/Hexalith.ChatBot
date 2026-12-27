using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Story 3.2 real-browser Kestrel + Chromium + axe-core acceptance suite for the associated-email concern of FR22
/// (AC2, AC3, AC4, AC5, AC6, AC7). Executes independently of participant, attachment, decision, approval, failure,
/// and AI-outcome fixtures (plus an explicit negative isolation test).
/// </summary>
public sealed class Story32AssociatedEmailLiveBrowserE2ETests
{
    private const string ProjectAlpha = "project-alpha";
    private const string TenantAlpha = "tenant-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "Authoritative source evidence", "Expanded", "Collapsed", "Alice Example", "Project Team (to)")]
    [InlineData("fr", "Preuve source faisant autorité", "Développé", "Réduit", "Alice Example", "Project Team (to)")]
    public async Task AssociatedEmailEntryShouldRenderSanitizedContentExpandedDisclosureKeyboardToggleAndPassAxe(
        string language,
        string expectedEvidenceTitle,
        string expectedExpanded,
        string expectedCollapsed,
        string expectedSender,
        string expectedRecipient)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                ProjectConversationReadStatus.Current,
                LifecycleState.Associated,
                [
                    EmailItem(
                        AssociationId,
                        sourceVersion: 4,
                        contentState: EmailSourceContentState.Available,
                        freshness: SourceEvidenceFreshness.Fresh,
                        senderDisplay: expectedSender,
                        recipients: [expectedRecipient, "Bob Reviewer (cc)"],
                        subject: "Q3 architecture confirmation",
                        body: "Confirmed schedule <script>window.__chatbotXssExecuted=true;</script> for Friday deployment."),
                ],
                pageSize: pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator emailArticle = page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']");
        await Assertions.Expect(emailArticle).ToHaveCountAsync(1);
        await Assertions.Expect(emailArticle).ToHaveAttributeAsync("data-chatbot-email-content-state", "available");

        // AC2: permitted email content, sender, recipients, subject, body, timezone, capture time, and no active XSS execution.
        string text = await emailArticle.InnerTextAsync();
        text.ShouldContain(expectedSender);
        text.ShouldContain(expectedRecipient);
        text.ShouldContain("Q3 architecture confirmation");
        text.ShouldContain("Confirmed schedule");
        text.ShouldContain("for Friday deployment.");
        text.ShouldContain("Europe/Paris");
        text.ShouldContain("2026-06-15 09:31:00Z");
        text.ShouldContain("Microsoft 365 mailbox");

        await Assertions.Expect(emailArticle.Locator("script")).ToHaveCountAsync(0);
        bool xssExecuted = await page.EvaluateAsync<bool>("() => Boolean(window.__chatbotXssExecuted)");
        xssExecuted.ShouldBeFalse();

        // AC4: authoritative source evidence is expanded by default with freshness badge and keyboard toggle.
        ILocator toggle = emailArticle.Locator(".chatbot-email-conversation-item__evidence-toggle");
        ILocator evidenceRegion = emailArticle.Locator("[data-chatbot-email-source-evidence='authoritative']");
        await Assertions.Expect(toggle).ToBeVisibleAsync();
        await Assertions.Expect(toggle).ToContainTextAsync(expectedEvidenceTitle);
        await Assertions.Expect(toggle).ToContainTextAsync(expectedExpanded);
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(evidenceRegion).ToBeVisibleAsync();
        await Assertions.Expect(evidenceRegion.Locator("[data-chatbot-evidence-freshness='fresh']")).ToHaveCountAsync(1);

        string? toggleId = await toggle.GetAttributeAsync("id");
        toggleId.ShouldNotBeNullOrWhiteSpace();

        // AC4: keyboard toggle via Enter collapses and announces state while keeping focus on the toggle button.
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(toggle).ToContainTextAsync(expectedCollapsed);
        await Assertions.Expect(evidenceRegion).ToBeHiddenAsync();
        await Assertions.Expect(emailArticle.Locator("[data-chatbot-email-disclosure-status='collapsed']")).ToHaveCountAsync(1);
        (await page.EvaluateAsync<string?>("() => document.activeElement?.id")).ShouldBe(toggleId);

        // Keyboard toggle via Space (without re-focusing) expands back and keeps focus on the toggle button.
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(toggle).ToContainTextAsync(expectedExpanded);
        await Assertions.Expect(evidenceRegion).ToBeVisibleAsync();
        await Assertions.Expect(emailArticle.Locator("[data-chatbot-email-disclosure-status='expanded']")).ToHaveCountAsync(1);
        (await page.EvaluateAsync<string?>("() => document.activeElement?.id")).ShouldBe(toggleId);

        // Verify aria-describedby resolves on the article.
        string? describedBy = await emailArticle.GetAttributeAsync("aria-describedby");
        describedBy.ShouldNotBeNullOrWhiteSpace();
        await Assertions.Expect(page.Locator($"#{describedBy}")).ToHaveCountAsync(1);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.2 associated email expanded ({language})");
    }

    [Theory]
    [InlineData("en", EmailSourceContentState.Redacted, ProjectConversationItemRedactionState.Redacted, "Source content redacted", true)]
    [InlineData("en", EmailSourceContentState.Unauthorized, ProjectConversationItemRedactionState.Unauthorized, "Source content restricted", true)]
    [InlineData("en", EmailSourceContentState.AuditOnly, ProjectConversationItemRedactionState.Audit_only, "Retained for audit only", true)]
    [InlineData("en", EmailSourceContentState.Stale, ProjectConversationItemRedactionState.Metadata_only, "Source context stale", false)]
    [InlineData("en", EmailSourceContentState.Unavailable, ProjectConversationItemRedactionState.Metadata_only, "Source content unavailable", false)]
    [InlineData("fr", EmailSourceContentState.Redacted, ProjectConversationItemRedactionState.Redacted, "Contenu source expurgé", true)]
    [InlineData("fr", EmailSourceContentState.Unauthorized, ProjectConversationItemRedactionState.Unauthorized, "Contenu source restreint", true)]
    [InlineData("fr", EmailSourceContentState.AuditOnly, ProjectConversationItemRedactionState.Audit_only, "Conservé uniquement pour l’audit", true)]
    public async Task RestrictedAssociatedEmailStatesShouldHideSuppressedContentAndIdentifiersInDomAndAccessibilityTree(
        string language,
        EmailSourceContentState contentState,
        ProjectConversationItemRedactionState redactionState,
        string expectedSafeHeadline,
        bool expectProviderIdSuppressed)
    {
        const string forbiddenSecret = "TOP-SECRET-EMAIL-CONTENT";
        const string forbiddenProviderId = "graph-secret-provider-msg-001";

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                ProjectConversationReadStatus.Current,
                LifecycleState.Associated,
                [
                    EmailItem(
                        AssociationId,
                        sourceVersion: 5,
                        contentState: contentState,
                        redactionState: redactionState,
                        freshness: SourceEvidenceFreshness.Stale,
                        senderDisplay: $"{forbiddenSecret}-sender@contoso.test",
                        recipients: [$"{forbiddenSecret}-recipient@contoso.test"],
                        subject: $"{forbiddenSecret}-subject",
                        body: $"{forbiddenSecret}-body",
                        providerMessageId: forbiddenProviderId),
                ],
                pageSize: pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator emailArticle = page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']");
        await Assertions.Expect(emailArticle).ToHaveCountAsync(1);
        await Assertions.Expect(emailArticle.Locator(".chatbot-email-conversation-item__redacted")).ToContainTextAsync(expectedSafeHeadline);

        string fullHtml = await emailArticle.InnerHTMLAsync();
        fullHtml.ShouldNotContain(forbiddenSecret);
        if (expectProviderIdSuppressed)
        {
            fullHtml.ShouldNotContain(forbiddenProviderId);
        }
        else
        {
            fullHtml.ShouldContain(forbiddenProviderId);
        }

        string? ariaLabel = await emailArticle.GetAttributeAsync("aria-label");
        ariaLabel.ShouldNotBeNullOrWhiteSpace();
        ariaLabel.ShouldNotContain(forbiddenSecret);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.2 restricted state {contentState} ({language})");
    }

    [Fact]
    public async Task MixedActorConversationAndLiveVisualModesShouldPassAttributionForcedColorsReducedMotionAndResponsiveChecks()
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                ProjectConversationReadStatus.Current,
                LifecycleState.Associated,
                [
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F01", 1, actorKind: ProjectConversationActorKind.HumanUser, actorLabel: "Jane Contributor", lifecycleState: LifecycleState.Associated),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F02", 2, actorKind: ProjectConversationActorKind.Mailbox, actorLabel: "Mailbox intake", lifecycleState: LifecycleState.Proposed, safeNextAction: "wait-for-projection"),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F03", 3, actorKind: ProjectConversationActorKind.BackgroundWorker, actorLabel: "Association worker", lifecycleState: LifecycleState.Correcting, safeNextAction: "wait-for-propagation"),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F04", 4, actorKind: ProjectConversationActorKind.Cli, actorLabel: "Operator CLI", lifecycleState: LifecycleState.Failed, safeNextAction: "retry-later"),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F05", 5, actorKind: ProjectConversationActorKind.Mcp, actorLabel: "MCP adapter", lifecycleState: LifecycleState.Rejected, safeNextAction: "linked-successor"),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F06", 6, actorKind: ProjectConversationActorKind.AiActor, actorLabel: "Governed AI", lifecycleState: LifecycleState.Corrected),
                    EmailItem("01ARZ3NDEKTSV4RRFFQ69G5F07", 7, actorKind: ProjectConversationActorKind.SystemDecision, actorLabel: "Association policy", lifecycleState: LifecycleState.Associated),
                ],
                pageSize: pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 1280, height: 900);

        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='HumanUser']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='MailboxEvent']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='BackgroundWorker']")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='Cli']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='Mcp']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-actor-category='AiActor']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".chatbot-email-conversation-item__decision")).ToHaveCountAsync(1);

        string bodyText = await page.Locator(".chatbot-conversation-stream").InnerTextAsync();
        bodyText.ShouldContain("Projection pending");
        bodyText.ShouldContain("Correcting");
        bodyText.ShouldContain("Degraded source state");
        bodyText.ShouldContain("Terminal state");

        // Forced-colors and reduced-motion visual checks.
        await page.EmulateMediaAsync(new PageEmulateMediaOptions
        {
            ForcedColors = ForcedColors.Active,
            ReducedMotion = ReducedMotion.Reduce,
        });
        await AssertZeroAxeViolationsAsync(page, "Story 3.2 mixed actors forced-colors reduced-motion");

        // 320 CSS px responsive reflow check with no horizontal overflow.
        await page.SetViewportSizeAsync(320, 900);
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']").First).ToBeVisibleAsync();
        bool hasOverflow = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1");
        hasOverflow.ShouldBeFalse("Story 3.2 associated email conversation must not overflow horizontally at 320 CSS px");
    }

    [Fact]
    public async Task WarmRefreshShouldPreservePriorAssociatedEmailConversationWithoutForcedScrollOrSkeletonWipe()
    {
        TaskCompletionSource<ProjectConversationResponse> refreshGate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = async (projectId, _, pageSize, _) =>
            {
                int currentCall = Interlocked.Increment(ref call);
                if (currentCall == 1)
                {
                    ProjectConversationItem[] initialItems = Enumerable.Range(1, 6)
                        .Select(index => EmailItem(
                            $"01ARZ3NDEKTSV4RRFFQ69G5F{index:D2}",
                            sourceVersion: index + 10,
                            lifecycleState: LifecycleState.Corrected,
                            contentState: EmailSourceContentState.Stale,
                            freshness: SourceEvidenceFreshness.Stale,
                            safeNextAction: "wait-for-propagation"))
                        .ToArray();
                    return BuildResponse(
                        projectId,
                        ProjectConversationReadStatus.Stale,
                        LifecycleState.Corrected,
                        initialItems,
                        pageSize: pageSize,
                        safeNextAction: "wait-for-propagation");
                }

                return await refreshGate.Task;
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 1280, height: 600);

        ILocator emailArticles = page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']");
        ILocator bodyRegion = page.Locator(".chatbot-project-conversation__body");
        ILocator refreshButton = page.Locator("[data-chatbot-stable-id='project-conversation-refresh']");

        await Assertions.Expect(emailArticles).ToHaveCountAsync(6);
        await Assertions.Expect(refreshButton).ToBeVisibleAsync();

        // Scroll the active scrollport down before triggering warm refresh.
        double scrollBefore = await page.EvaluateAsync<double>(
            """
            () => {
                const candidates = [
                    document.querySelector('.fluent-layout-item[area="content"]'),
                    document.querySelector('.fc-shell-content'),
                    document.querySelector('.fluent-layout[global-scrollbar]'),
                    document.querySelector('[role="main"]'),
                    document.querySelector('main'),
                    document.scrollingElement
                ].filter(Boolean);
                const el = candidates.find(c => c.scrollHeight > c.clientHeight + 20) || document.scrollingElement;
                el.scrollTop = 240;
                return el.scrollTop;
            }
            """);
        scrollBefore.ShouldBeGreaterThan(0);

        // Trigger warm refresh without scrolling back up (via JS click on the refresh button so Playwright does not auto-scroll).
        await refreshButton.EvaluateAsync("el => el.click()");
        await Assertions.Expect(bodyRegion).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id='project-conversation-skeleton']")).ToHaveCountAsync(0);
        await Assertions.Expect(emailArticles).ToHaveCountAsync(6);

        double scrollDuringLoad = await ReadActiveScrollTopAsync(page);
        scrollDuringLoad.ShouldBeGreaterThan(0);

        // Complete refresh with updated permitted email entries and confirm scroll was not forced back to top.
        ProjectConversationItem[] refreshedItems = Enumerable.Range(1, 6)
            .Select(index => EmailItem(
                $"01ARZ3NDEKTSV4RRFFQ69G5F{index:D2}",
                sourceVersion: index + 20,
                lifecycleState: LifecycleState.Associated,
                contentState: EmailSourceContentState.Available,
                freshness: SourceEvidenceFreshness.Fresh,
                senderDisplay: "Alice Example",
                subject: $"Refreshed agenda #{index}",
                body: "Updated timeline is ready."))
            .ToArray();
        refreshGate.SetResult(BuildResponse(
            ProjectAlpha,
            ProjectConversationReadStatus.Current,
            LifecycleState.Associated,
            refreshedItems,
            pageSize: 25));

        await Assertions.Expect(bodyRegion).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(emailArticles.First).ToContainTextAsync("Refreshed agenda #1");
        double scrollAfter = await ReadActiveScrollTopAsync(page);
        scrollAfter.ShouldBeGreaterThan(0);
        await AssertZeroAxeViolationsAsync(page, "Story 3.2 warm refresh preserved conversation");
    }

    private static Task<double> ReadActiveScrollTopAsync(IPage page)
        => page.EvaluateAsync<double>(
            """
            () => {
                const candidates = [
                    document.querySelector('.fluent-layout-item[area="content"]'),
                    document.querySelector('.fc-shell-content'),
                    document.querySelector('.fluent-layout[global-scrollbar]'),
                    document.querySelector('[role="main"]'),
                    document.querySelector('main'),
                    document.scrollingElement
                ].filter(Boolean);
                const el = candidates.find(c => c.scrollHeight > c.clientHeight + 20) || document.scrollingElement;
                return el ? el.scrollTop : 0;
            }
            """);

    [Fact]
    public async Task NonEmailFr22ConcernsAloneShouldNotMatchAssociatedEmailAssertionsOnLiveRoute()
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                ProjectConversationReadStatus.Current,
                LifecycleState.Associated,
                [
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F11", ProjectConversationItemKind.Participant, ProjectConversationActorKind.InternalParticipant, 1),
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F12", ProjectConversationItemKind.Attachment, ProjectConversationActorKind.MailboxAttachment, 2),
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F13", ProjectConversationItemKind.SystemDecision, ProjectConversationActorKind.SystemDecision, 3),
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F14", ProjectConversationItemKind.ApprovalEvent, ProjectConversationActorKind.ApprovalSystem, 4),
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F15", ProjectConversationItemKind.FailureState, ProjectConversationActorKind.SystemStatus, 5),
                    NonEmailItem("01ARZ3NDEKTSV4RRFFQ69G5F16", ProjectConversationItemKind.AiOutcome, ProjectConversationActorKind.AiActor, 6),
                ],
                pageSize: pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 1280, height: 900);

        // Other 6 FR22 concerns rendered...
        await Assertions.Expect(page.Locator(".chatbot-conversation-stream__entry")).ToHaveCountAsync(6);
        // ...but zero associated-email authoritative cards exist.
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-email-source-evidence='authoritative']")).ToHaveCountAsync(0);
    }

    private static async Task<IPage> OpenRouteAsync(
        IBrowserContext context,
        string baseUri,
        string route,
        string language,
        int width,
        int height)
    {
        await context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = $"c={language}|uic={language}",
                Url = baseUri,
            },
        ]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        await page.SetViewportSizeAsync(width, height);
        (await page.GotoAsync($"{baseUri}{route}"))!.Ok.ShouldBeTrue();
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
        int pageSize = 25,
        string safeNextAction = "none")
        => new()
        {
            ProjectId = projectId,
            ProjectDisplayName = "Project Alpha",
            TenantContext = TenantAlpha,
            Status = status,
            ConversationState = conversationState,
            Items = items.ToList(),
            Page = new ProjectConversationCursorPage
            {
                NextCursor = null,
                HasMore = false,
                PageSize = pageSize,
                IsAllCoveringEmpty = items.Count == 0,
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
        ProjectConversationActorKind actorKind = ProjectConversationActorKind.Mailbox,
        string actorLabel = "Mailbox event",
        LifecycleState lifecycleState = LifecycleState.Associated,
        EmailSourceContentState contentState = EmailSourceContentState.MetadataOnly,
        ProjectConversationItemRedactionState redactionState = ProjectConversationItemRedactionState.Metadata_only,
        SourceEvidenceFreshness freshness = SourceEvidenceFreshness.Fresh,
        string? senderDisplay = null,
        IReadOnlyList<string>? recipients = null,
        string? subject = null,
        string? body = null,
        string? providerMessageId = "graph-msg-001",
        string safeNextAction = "none")
        => new()
        {
            ItemId = itemId,
            Kind = ProjectConversationItemKind.EmailDerived,
            ActorKind = actorKind,
            ActorLabel = actorLabel,
            OccurredAt = BaseTimeUtc.AddMinutes(sourceVersion),
            LifecycleState = lifecycleState,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.96,
            AssociationId = itemId,
            SourceMailboxId = "controlled-mailbox-001",
            SourceProviderMessageId = providerMessageId,
            InternetMessageId = providerMessageId is null ? null : "<email-001@contoso.test>",
            SourceConversationId = "conversation-001",
            SourceThreadId = providerMessageId is null ? null : "thread-001",
            SourceReceivedAtUtc = BaseTimeUtc,
            SourceSentAtUtc = BaseTimeUtc.AddMinutes(-1),
            SourceTimezone = "Europe/Paris",
            SourceProvenanceDisplayToken = providerMessageId is null ? null : "Microsoft 365 mailbox",
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = redactionState,
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            SourceVersion = sourceVersion,
            CorrelationId = CorrelationId,
            ProjectId = ProjectAlpha,
            ProjectDisplayName = "Project Alpha",
            SafeNextAction = safeNextAction,
            SourceIntakeId = providerMessageId is null ? null : IntakeId,
            SourceEmailVersion = 2,
            SourceCapturedAtUtc = BaseTimeUtc.AddMinutes(1),
            SourceContentState = contentState,
            SourceEvidenceFreshness = freshness,
            SourceEvidenceObservedAtUtc = BaseTimeUtc.AddMinutes(1),
            EmailSenderDisplay = senderDisplay,
            EmailRecipients = recipients?.ToList(),
            EmailSubjectContext = subject,
            EmailBodyContext = body,
            EmailContentMediaType = "text/html",
        };

    private static ProjectConversationItem NonEmailItem(
        string itemId,
        ProjectConversationItemKind kind,
        ProjectConversationActorKind actorKind,
        long sourceVersion)
        => new()
        {
            ItemId = itemId,
            Kind = kind,
            ActorKind = actorKind,
            ActorLabel = kind.ToString(),
            OccurredAt = BaseTimeUtc.AddMinutes(sourceVersion),
            LifecycleState = LifecycleState.Associated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.9,
            AssociationId = itemId,
            SourceMailboxId = "controlled-mailbox-001",
            SourceConversationId = "conversation-001",
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationItemRedactionState.Metadata_only,
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            SourceVersion = sourceVersion,
            CorrelationId = CorrelationId,
            ProjectId = ProjectAlpha,
            SafeNextAction = "none",
        };
}
