using System.Net;
using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

using Shouldly;

using Commands = Hexalith.ChatBot.Contracts.Commands;
using Generated = Hexalith.ChatBot.Client.Generated;
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Live Kestrel + Chromium + axe-core acceptance suite for Story 2.9 S2 Association Review
/// (<c>/association-review/{AssociationId}</c>). Exercises every row of the I/O matrix without static fixtures.
/// </summary>
public sealed class AssociationReviewSurfaceAcceptanceE2ETests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string ProjectAlpha = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
    private const string ProjectBeta = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
    private const string SubmitSelector = "[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button";
    private const string NoteSelector = "fluent-textarea[id$='association-decision-note'] textarea";

    /// <summary>
    /// Verifies authorized S2 load, message context, radiogroup keyboard navigation (arrows/Home/End) with
    /// aria-posinset/aria-setsize, desktop side-by-side comparison, sticky decision bar with selected safe
    /// Project description, invalid confirm linked error summary, multiline F10 rationale, and full outcome.
    /// </summary>
    [Fact]
    public async Task NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe()
    {
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        long revision = 1;
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            SubmitTaskIdOverride = "01ARZ3NDEKTSV4RRFFQ69G5FTK",
            ConfigureAssociationRead = status => ConfigureTwoCandidates(status, Volatile.Read(ref revision), observedAt),
            SubmissionObserved = (command, _, _) =>
            {
                Volatile.Write(ref revision, 2);
                submissions.Writer.TryWrite(command);
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");

        // Original message context & provenance visible.
        string bodyText = await page.Locator("body").InnerTextAsync();
        bodyText.ShouldContain("mailbox-controlled-01");
        bodyText.ShouldContain("conversation-thread-root-01");
        bodyText.ShouldContain("thread-segment-99");
        bodyText.ShouldContain("Ambiguous review band");
        bodyText.ShouldContain("association-thresholds.m0.default.v1");
        bodyText.ShouldContain("association-deterministic.kernel.m0.v1");
        bodyText.ShouldNotContain("suppressed-secret-project");
        // Restricted/redacted top-level exclusion evidence must never render as chips in source metadata DOM/ARIA.
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-state='Redacted']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-state='Unauthorized']")).ToHaveCountAsync(0);
        (await page.ContentAsync()).ShouldNotContain("suppressed-secret-project");
        (await page.ContentAsync()).ShouldNotContain("fp-suppressed-exclusion");

        // Single named radiogroup, 1 Tab stop, aria-posinset/aria-setsize, non-color selection cues.
        ILocator group = page.Locator("#association-candidates-group");
        await Assertions.Expect(group).ToHaveAttributeAsync("role", "radiogroup");
        await Assertions.Expect(page.Locator("#association-candidates-count")).ToContainTextAsync("2 authorized candidate projects available.");

        ILocator radio0 = page.Locator("#association-candidate-radio-0");
        ILocator radio1 = page.Locator("#association-candidate-radio-1");
        await Assertions.Expect(radio0).ToHaveAttributeAsync("aria-posinset", "1");
        await Assertions.Expect(radio0).ToHaveAttributeAsync("aria-setsize", "2");
        await Assertions.Expect(radio1).ToHaveAttributeAsync("aria-posinset", "2");
        await Assertions.Expect(radio1).ToHaveAttributeAsync("aria-setsize", "2");
        await Assertions.Expect(radio0).ToHaveAttributeAsync("tabindex", "0");
        await Assertions.Expect(radio1).ToHaveAttributeAsync("tabindex", "-1");

        // Invalid confirm with no candidate selected focuses linked error summary and sets aria-invalid on radiogroup ONLY.
        ILocator note = page.Locator(NoteSelector);
        await note.FillAsync("Line one\nLine two");
        ILocator choose = page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button");
        await Assertions.Expect(choose).ToHaveAttributeAsync("aria-disabled", "true");
        await choose.ClickAsync(new() { Force = true });
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(group).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("fluent-textarea[id$='association-decision-note']")).ToHaveAttributeAsync("aria-invalid", "false");
        await Assertions.Expect(note).ToHaveValueAsync("Line one\nLine two");

        // Linked fix button moves focus to candidate radio.
        await page.Locator("fluent-button[id$='association-fix-validation']").ClickAsync();
        await Assertions.Expect(radio0).ToBeFocusedAsync();

        // ArrowDown moves BOTH focus and selection without committing; End/Home work too.
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(radio1).ToBeFocusedAsync();
        await Assertions.Expect(radio1).ToHaveAttributeAsync("aria-checked", "true");
        await Assertions.Expect(radio1).ToContainTextAsync("Selected");
        await Assertions.Expect(radio0).ToContainTextAsync("Not selected");
        await Assertions.Expect(page.Locator("[data-chatbot-association-live-region]")).ToContainTextAsync("Selected candidate 2 of 2: Project Beta.");
        submissions.Reader.TryPeek(out _).ShouldBeFalse();

        // Desktop side-by-side comparison renders 2 panels with NO duplicated freshness badges (strictly 1 per ref).
        await Assertions.Expect(page.Locator("[data-chatbot-comparison-candidate]")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness]")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("[data-chatbot-association-comparison] [data-chatbot-evidence-freshness]")).ToHaveCountAsync(0);

        // Q7: Candidate radio exposes safe Project ID, consequence, reasons, and evidence via aria-describedby.
        await Assertions.Expect(radio1).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex(ProjectBeta));
        await Assertions.Expect(radio1).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("Selecting this project prepares it for confirmation without committing an association\\."));
        await Assertions.Expect(radio1).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("conversation-thread-matched"));
        await Assertions.Expect(radio1).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("mailbox:project-beta"));

        // Decision bar accessible description repeats the selected safe Project.
        ILocator summary = page.Locator("[data-chatbot-selected-project-summary]");
        await Assertions.Expect(summary).ToContainTextAsync($"Selected project for decision: Project Beta ({ProjectBeta}).");
        await Assertions.Expect(choose).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("Project Beta"));

        // Run WCAG 2.2 AA axe-core check on the active review surface.
        await AssertZeroAxeViolationsAsync(page, "NeedsReview desktop EN");

        // Unsafe cross-line note marker rejected (F10 + Q6): focuses linked error summary, keeps clean aria-description without fix button text.
        await note.FillAsync("Bearer\ncredential");
        await choose.ClickAsync();
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(note).ToHaveAttributeAsync("aria-invalid", "true");
        string? noteAriaDesc = await note.GetAttributeAsync("aria-description");
        noteAriaDesc.ShouldNotBeNullOrWhiteSpace();
        noteAriaDesc.ShouldNotContain("Focus decision note");
        await page.Locator("fluent-button[id$='association-fix-validation']").ClickAsync();
        await Assertions.Expect(note).ToBeFocusedAsync();
        submissions.Reader.TryPeek(out _).ShouldBeFalse();

        // Multiline canonical rationale submits byte-identically and displays full command/correlation/task/outcome.
        await note.FillAsync("  First line  \r\n\tSecond   line  ");
        await page.Locator(SubmitSelector).ClickAsync();
        ILocator accepted = page.Locator("#association-review-accepted");
        await Assertions.Expect(accepted).ToBeVisibleAsync();
        await Assertions.Expect(accepted).ToContainTextAsync("01ARZ3NDEKTSV4RRFFQ69G5FCM");
        await Assertions.Expect(accepted).ToContainTextAsync("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        await Assertions.Expect(accepted).ToContainTextAsync("01ARZ3NDEKTSV4RRFFQ69G5FTK");
        await Assertions.Expect(accepted).ToContainTextAsync("Proposed");

        submissions.Reader.TryRead(out Commands.IChatBotCommand? submitted).ShouldBeTrue();
        var confirm = submitted.ShouldBeOfType<Commands.AssociateEmailToProject>();
        confirm.ProjectId.ShouldBe(ProjectBeta);
        confirm.DecisionNote.ShouldBe("First line\nSecond line");
        confirm.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 1));
        confirm.ExpectedRevision.ShouldBe(1);
    }

    /// <summary>
    /// Verifies Deferred (canResume true/false) Resume-only + escalation guidance, and Revision-zero Received + Skip.
    /// </summary>
    [Fact]
    public async Task DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe()
    {
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        string mode = "DeferredIneligible";
        FakeChatBotClient? capturedClient = null;

        await using RealRenderFixture fixture = new(() =>
        {
            FakeChatBotClient client = new()
            {
                ConfigureAssociationRead = status =>
                {
                    status.SourceMailboxId = "mailbox-controlled-01";
                    status.SourceConversationId = "conversation-01";
                    status.MailboxAssociationContext = CurrentContext(status.SourceVersion, status.CorrelationId);
                    status.DecisionEvidenceFingerprint = new string('a', 64);
                    status.Candidates.Clear();
                    status.ResponsibleOwnerRole = "association-reviewer";
                    status.SafeNextAction = "review-deferred";
                    if (mode == "DeferredIneligible")
                    {
                        status.LifecycleState = LifecycleState.Deferred;
                        status.CanResume = false;
                        status.SourceVersion = 3;
                    }
                    else if (mode == "Received")
                    {
                        status.LifecycleState = LifecycleState.Received;
                        status.CanResume = false;
                        status.SourceVersion = 2;
                        status.SafeNextAction = "review-evidence";
                    }
                    else if (mode == "Skipped")
                    {
                        status.LifecycleState = LifecycleState.Skipped;
                        status.SourceVersion = 1;
                    }
                },
                SubmissionObserved = (command, _, _) =>
                {
                    submissions.Writer.TryWrite(command);
                    if (command is Commands.SkipEmailAssociation)
                    {
                        mode = "Skipped";
                    }
                },
            };
            capturedClient = client;
            return client;
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");

        // Deferred (canResume=false): Resume shown as focusable disabled-with-reason; Confirm/Reject/Defer/Mark hidden; escalation guidance shown.
        ILocator resume = page.Locator("[data-chatbot-stable-id$='association-action-resume'] fluent-button");
        await Assertions.Expect(resume).ToBeVisibleAsync();
        await Assertions.Expect(resume).ToHaveAttributeAsync("aria-disabled", "true");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-resume'] .chatbot-governed-action__reason")).ToHaveAttributeAsync("tabindex", "0");
        // Q6: Clicking disabled Resume focuses linked validation summary with awaiting-other-actor guidance.
        await resume.ClickAsync(new() { Force = true });
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToContainTextAsync("Only the assigned reviewer can resume");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-reject-all']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-defer']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-mark-needs-review']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-deferred-escalation]")).ToContainTextAsync("escalation does not change the lifecycle state");
        await AssertZeroAxeViolationsAsync(page, "Deferred ineligible");

        // Navigate to revision-zero Received with ?intakeId={IntakeId} and submit SkipEmailAssociation.
        mode = "Received";
        (await page.GotoAsync($"{fixture.BaseUri}/association-review/{AssociationId}?intakeId={IntakeId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator("#association-review-received")).ToBeVisibleAsync();
        capturedClient.ShouldNotBeNull().LastRequestedIntakeId.ShouldBe(IntakeId);
        await AssertZeroAxeViolationsAsync(page, "Received intake");

        ILocator skip = page.Locator("[data-chatbot-stable-id$='association-action-skip'] fluent-button");
        await skip.ClickAsync();
        await page.Locator("#association-decision-reason input").FillAsync("duplicate");
        await page.Locator("#association-decision-reference input").FillAsync("intake:dup-proof-01");
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToBeVisibleAsync();

        submissions.Reader.TryRead(out Commands.IChatBotCommand? command).ShouldBeTrue();
        var skipCommand = command.ShouldBeOfType<Commands.SkipEmailAssociation>();
        skipCommand.AssociationId.ShouldBe(AssociationId);
        skipCommand.IntakeId.ShouldBe(IntakeId);
        skipCommand.ExpectedRevision.ShouldBe(0);
        skipCommand.SourceVersion.ShouldBe(2);
        skipCommand.CandidateEvidenceFingerprint.ShouldBe(new string('a', 64));
        skipCommand.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 0));
        skipCommand.Reason.ShouldBe("duplicate");
        skipCommand.EvidenceReference.ShouldBe("intake:dup-proof-01");
    }

    /// <summary>
    /// Verifies in-session freshness transitions (fresh -> stale -> expired) update in place without unmounting
    /// or losing focus, disable Confirm with evidence-expired, and announce once politely.
    /// </summary>
    [Fact]
    public async Task InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string tenant = MailboxAssociationProjectionTestHub.Tenant;
        Generated.AssociationEvidenceReferenceFreshnessState freshnessA = Generated.AssociationEvidenceReferenceFreshnessState.Fresh;
        Generated.AssociationEvidenceReferenceFreshnessState freshnessB = Generated.AssociationEvidenceReferenceFreshnessState.Fresh;
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        Channel<HubCallerContext> joins = Channel.CreateUnbounded<HubCallerContext>();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _ = builder.Services.AddSingleton(joins);
        _ = builder.Services.AddSignalR();
        WebApplication hubHost = builder.Build();
        await using var hubHostLifetime = hubHost.ConfigureAwait(true);
        _ = hubHost.MapHub<MailboxAssociationProjectionTestHub>(MailboxAssociationProjectionChange.HubPath);
        await hubHost.StartAsync(cancellationToken);
        IHubContext<MailboxAssociationProjectionTestHub> hub = hubHost.Services.GetRequiredService<IHubContext<MailboxAssociationProjectionTestHub>>();

        await using LiveChatBotUiHost host = new(
            createClient: () => new FakeChatBotClient
            {
                ConfigureAssociationRead = status =>
                {
                    ConfigureTwoCandidates(status, 1, observedAt);
                    var shared = new Generated.AssociationEvidenceReference
                    {
                        EvidenceReference = "mailbox:shared-signal",
                        EvidenceFingerprint = "fp-shared",
                        EvidenceKind = "MailboxRoutingRule",
                        VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
                        RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
                        FreshnessState = freshnessA,
                        ObservedAt = observedAt,
                    };
                    var candidateA = status.Candidates.ElementAt(0);
                    var candidateB = status.Candidates.ElementAt(1);
                    candidateA.EvidenceRefs.First().FreshnessState = freshnessA;
                    candidateA.EvidenceRefs.Add(shared);
                    candidateB.EvidenceRefs.First().FreshnessState = freshnessB;
                    candidateB.EvidenceRefs.Add(shared);
                    status.EvidenceRefs = [candidateA.EvidenceRefs.First(), candidateB.EvidenceRefs.First(), shared];
                },
            },
            configureServices: services => services.AddSingleton(new ChatBotHubEndpoint(
                new Uri(hubHost.Urls.Single()), static () => Task.FromResult<string?>("fixture-token"))));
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
        IPage page = await OpenReviewAsync(context, host.BaseUri, AssociationId, "en");
        _ = await joins.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);

        // Select first candidate, keep a note, scroll to a non-zero offset, and focus its radio button.
        ILocator radio0 = page.Locator("#association-candidate-radio-0");
        await page.Locator(NoteSelector).FillAsync("Preserve note during freshness change");
        await radio0.ClickAsync();
        await Assertions.Expect(radio0).ToBeFocusedAsync();

        // Q4: 3 unique references across 2 candidates (including 1 shared) -> strictly 3 freshness badges with timestamps.
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness='fresh']")).ToHaveCountAsync(3);
        string initialFreshText = await page.Locator("[data-chatbot-evidence-freshness]").First.InnerTextAsync();
        initialFreshText.ShouldContain("2026");

        double scrollBefore = await page.EvaluateAsync<double>("() => { window.scrollBy(0, 120); return window.scrollY; }");

        // Q4: Simultaneous multi-reference transition (ref A + shared -> stale, ref B -> expired) aggregates into ONE polite announcement with zero scroll jump!
        freshnessA = Generated.AssociationEvidenceReferenceFreshnessState.Stale;
        freshnessB = Generated.AssociationEvidenceReferenceFreshnessState.Expired;
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "1" }, cancellationToken);

        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness='stale']")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness='expired']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness]")).ToHaveCountAsync(3);
        await Assertions.Expect(radio0).ToBeFocusedAsync();
        double scrollAfterStale = await page.EvaluateAsync<double>("() => window.scrollY");
        Math.Abs(scrollAfterStale - scrollBefore).ShouldBeLessThanOrEqualTo(2.0);
        ILocator liveRegion = page.Locator("[data-chatbot-association-live-region]");
        await Assertions.Expect(liveRegion).ToContainTextAsync("Stale");
        await Assertions.Expect(liveRegion).ToContainTextAsync("Expired");

        // Transition ref A + shared -> expired via background SignalR refresh: stays mounted, keeps focus, zero scroll jump, disables Confirm with evidence-expired!
        freshnessA = Generated.AssociationEvidenceReferenceFreshnessState.Expired;
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "1" }, cancellationToken);

        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness='expired']")).ToHaveCountAsync(3);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness]")).ToHaveCountAsync(3);
        string expiredText = await page.Locator("[data-chatbot-evidence-freshness='expired']").First.InnerTextAsync();
        expiredText.ShouldContain("2026");
        await Assertions.Expect(radio0).ToBeFocusedAsync();
        double scrollAfterExpired = await page.EvaluateAsync<double>("() => window.scrollY");
        Math.Abs(scrollAfterExpired - scrollBefore).ShouldBeLessThanOrEqualTo(2.0);
        await Assertions.Expect(liveRegion).ToContainTextAsync("Expired");

        // Q6: Attempting disabled Confirm with expired evidence focuses linked validation summary while preserving selection & note.
        ILocator choose = page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button");
        await Assertions.Expect(choose).ToHaveAttributeAsync("aria-disabled", "true");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] .chatbot-governed-action__reason"))
            .ToContainTextAsync("stale");
        await choose.ClickAsync(new() { Force = true });
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(radio0).ToHaveAttributeAsync("aria-checked", "true");
        await Assertions.Expect(page.Locator(NoteSelector)).ToHaveValueAsync("Preserve note during freshness change");

        await AssertZeroAxeViolationsAsync(page, "freshness-transition-expired");
    }

    /// <summary>
    /// Verifies F1 (authority denial clears review immediately), F2 (leave & re-enter same ID forces fresh read),
    /// and F7 (rapid double confirm emits strictly 1 HTTP request and 1 result) in real Kestrel + Chromium.
    /// </summary>
    [Fact]
    public async Task DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser()
    {
        int readCount = 0;
        int submitCount = 0;
        bool denyNextSubmit = false;
        TaskCompletionSource<Generated.CommandSubmissionResponse>? holdSubmit = null;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                Interlocked.Increment(ref readCount);
                ConfigureTwoCandidates(status, 1, new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
            },
            SubmissionObserved = (_, _, _) =>
            {
                Interlocked.Increment(ref submitCount);
                if (denyNextSubmit)
                {
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "forbidden", 403, "forbidden", new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails
                        {
                            Code = "authorization_denied",
                            Category = Generated.ProblemDetailsCategory.Authorization_denied,
                        }, null);
                }
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");
        int readsAfterFirstOpen = Volatile.Read(ref readCount);
        readsAfterFirstOpen.ShouldBeGreaterThanOrEqualTo(1);

        // F2: Leave route to unrelated page (/) and re-enter same ID -> clears private state and forces a fresh authorized read.
        await page.EvaluateAsync("path => Blazor.navigateTo(path, false)", "/");
        await Assertions.Expect(page.Locator("#association-candidates-group")).ToHaveCountAsync(0);
        await page.EvaluateAsync("path => Blazor.navigateTo(path, false)", $"/association-review/{AssociationId}");
        await Assertions.Expect(page.Locator("#association-candidates-group")).ToBeVisibleAsync();
        Volatile.Read(ref readCount).ShouldBeGreaterThan(readsAfterFirstOpen);

        // F1: 403 authority denial on submit immediately clears Review, selection, draft, and receipt.
        denyNextSubmit = true;
        await page.Locator("#association-candidate-radio-0").ClickAsync();
        await page.Locator(NoteSelector).FillAsync("Private note that must clear on 403");
        await page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button").ClickAsync();
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-failed")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#association-candidates-group")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(NoteSelector)).ToHaveCountAsync(0);
        (await page.ContentAsync()).ShouldNotContain("Private note that must clear on 403");

        // F7: Rapid double confirm on a fresh host emits strictly 1 HTTP submission.
        holdSubmit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int f7Submissions = 0;
        await using RealRenderFixture f7Fixture = new(() => new FakeChatBotClient
        {
            PendingSubmission = holdSubmit.Task,
            ConfigureAssociationRead = status => ConfigureTwoCandidates(status, 1, new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero)),
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref f7Submissions),
        });
        await f7Fixture.InitializeAsync();
        await using IBrowserContext f7Context = await f7Fixture.NewContextAsync();
        IPage f7Page = await OpenReviewAsync(f7Context, f7Fixture.BaseUri, AssociationId, "en");
        await f7Page.Locator("#association-candidate-radio-0").ClickAsync();
        await f7Page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button").ClickAsync();
        ILocator confirmButton = f7Page.Locator(SubmitSelector);
        await confirmButton.ClickAsync();
        await confirmButton.ClickAsync(new() { Force = true });
        holdSubmit.SetResult(new Generated.CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FTK",
            LifecycleState = LifecycleState.Proposed,
            AcceptedAt = DateTimeOffset.UtcNow,
        });
        await Assertions.Expect(f7Page.Locator("#association-review-accepted")).ToBeVisibleAsync();
        Volatile.Read(ref f7Submissions).ShouldBe(1);
    }

    /// <summary>
    /// Verifies responsive layouts (phone 320px/400% zoom, tablet 768px, desktop 1280px), visual modes
    /// (light, dark, forced-colors, reduced-motion), and EN/FR parity with zero axe-core WCAG 2.2 AA violations.
    /// </summary>
    [Theory]
    [InlineData("en", 1280, 900, ColorScheme.Light, ForcedColors.None, ReducedMotion.NoPreference)]
    [InlineData("fr", 1280, 900, ColorScheme.Dark, ForcedColors.None, ReducedMotion.NoPreference)]
    [InlineData("en", 768, 1024, ColorScheme.Light, ForcedColors.Active, ReducedMotion.Reduce)]
    [InlineData("fr", 320, 640, ColorScheme.Light, ForcedColors.None, ReducedMotion.Reduce)]
    public async Task ResponsiveVisualModesAndBilingualParityPassAxeAndReflow(
        string culture,
        int width,
        int height,
        ColorScheme colorScheme,
        ForcedColors forcedColors,
        ReducedMotion reducedMotion)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status => ConfigureTwoCandidates(status, 1, new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            ColorScheme = colorScheme,
            ForcedColors = forcedColors,
            ReducedMotion = reducedMotion,
        });
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, culture);

        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", culture);
        if (culture == "fr")
        {
            await Assertions.Expect(page.Locator("#association-candidates-count")).ToContainTextAsync("2 projets candidats autorisés disponibles.");
            await Assertions.Expect(page.Locator("body")).ToContainTextAsync("Bande de revue ambiguë");
        }
        else
        {
            await Assertions.Expect(page.Locator("#association-candidates-count")).ToContainTextAsync("2 authorized candidate projects available.");
            await Assertions.Expect(page.Locator("body")).ToContainTextAsync("Ambiguous review band");
        }

        // Verify no page-level horizontal overflow even at 320 CSS pixels (400% zoom equivalent).
        bool overflows = await page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1");
        overflows.ShouldBeFalse($"Page overflowed horizontally at {width}x{height} ({culture}).");

        await AssertZeroAxeViolationsAsync(page, $"{culture}-{width}x{height}-{colorScheme}-{forcedColors}");
    }

    /// <summary>
    /// Verifies empty-candidate, degraded, quarantined/policy-blocked, and terminal states render safe catalog copy
    /// with zero raw exception text or existence leaks and pass axe-core WCAG 2.2 AA.
    /// </summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("degraded")]
    [InlineData("quarantined")]
    [InlineData("terminal")]
    public async Task EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe(string scenario)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.SourceMailboxId = "mailbox-controlled-01";
                status.SourceConversationId = "conversation-01";
                status.DecisionEvidenceFingerprint = new string('d', 64);
                status.MailboxAssociationContext = CurrentContext(1, status.CorrelationId);
                status.Candidates.Clear();
                switch (scenario)
                {
                    case "empty":
                        status.LifecycleState = LifecycleState.NeedsReview;
                        status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
                        status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
                        status.ReasonCodes = [Generated.AssociationReasonCode.NoAuthorizedCandidate];
                        break;
                    case "degraded":
                        status.LifecycleState = LifecycleState.NeedsReview;
                        status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
                        status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
                        status.ReasonCodes = [Generated.AssociationReasonCode.AuthorizationEvidenceUnavailable];
                        status.DisabledActionReasonCodes = ["projection-pending"];
                        break;
                    case "quarantined":
                        status.LifecycleState = LifecycleState.Failed;
                        status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
                        status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
                        status.DisabledActionReasonCodes = ["policy-blocked", "terminal-state"];
                        status.ResponsibleOwnerRole = "operations";
                        status.SafeNextAction = "contact-operator";
                        break;
                    case "terminal":
                        status.LifecycleState = LifecycleState.Associated;
                        status.ThresholdBand = Generated.AssociationThresholdBand.Auto;
                        status.Outcome = Generated.AssociationScoringOutcome.AutoAssociated;
                        status.DisabledActionReasonCodes = ["already-decided", "terminal-state"];
                        break;
                }
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");

        string bodyText = await page.Locator("body").InnerTextAsync();
        bodyText.ShouldNotContain("Exception");
        bodyText.ShouldNotContain("suppressed");
        if (scenario == "empty")
        {
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id='association-review-empty']")).ToBeVisibleAsync();
        }
        else if (scenario == "degraded")
        {
            await Assertions.Expect(page.Locator("#association-refresh")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button"))
                .ToHaveAttributeAsync("aria-disabled", "true");
        }
        else
        {
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate']")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-reject-all']")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-defer']")).ToHaveCountAsync(0);
        }

        await AssertZeroAxeViolationsAsync(page, $"state-{scenario}");
    }

    /// <summary>
    /// Verifies Q1 (visible F4 reconciliation-required guidance in DOM), Q10 axe-core on loading, unauthorized/redacted,
    /// conflict reload, Reject all, Defer, and eligible Resume (<c>canResume: true</c>).
    /// </summary>
    [Fact]
    public async Task LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe()
    {
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        // 1. Loading state (cold load with aria-busy="true") + axe-core.
        TaskCompletionSource<Generated.AssociationRoutingStatus> loadingGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (RealRenderFixture loadingFixture = new(() => new FakeChatBotClient
        {
            AssociationReadAsync = (_, _, _) => loadingGate.Task,
        }))
        {
            await loadingFixture.InitializeAsync();
            loadingFixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
            await using IBrowserContext ctx = await loadingFixture.NewContextAsync();
            await ctx.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = "c=en|uic=en", Url = loadingFixture.BaseUri }]);
            IPage loadingPage = await ctx.NewPageAsync();
            loadingPage.SetDefaultTimeout(10_000);
            (await loadingPage.GotoAsync($"{loadingFixture.BaseUri}/association-review/{AssociationId}"))!.Ok.ShouldBeTrue();
            await Assertions.Expect(loadingPage.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
            await Assertions.Expect(loadingPage.Locator("#association-review-loading")).ToBeVisibleAsync();
            await Assertions.Expect(loadingPage.Locator(".chatbot-association-review__body")).ToHaveAttributeAsync("aria-busy", "true");
            await AssertZeroAxeViolationsAsync(loadingPage, "loading-cold");
            loadingGate.TrySetCanceled(TestContext.Current.CancellationToken);
        }

        // 2. Unauthorized / redacted load (403) + zero private leakage + axe-core.
        await using (RealRenderFixture unauthorizedFixture = new(() => new FakeChatBotClient
        {
            AssociationReadAsync = (_, _, _) => Task.FromException<Generated.AssociationRoutingStatus>(
                new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                    "forbidden", 403, "forbidden", new Dictionary<string, IEnumerable<string>>(),
                    new Generated.ProblemDetails
                    {
                        Code = "authorization_denied",
                        Category = Generated.ProblemDetailsCategory.Authorization_denied,
                    }, null)),
        }))
        {
            await unauthorizedFixture.InitializeAsync();
            unauthorizedFixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
            await using IBrowserContext ctx = await unauthorizedFixture.NewContextAsync();
            await ctx.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = "c=en|uic=en", Url = unauthorizedFixture.BaseUri }]);
            IPage deniedPage = await ctx.NewPageAsync();
            deniedPage.SetDefaultTimeout(10_000);
            (await deniedPage.GotoAsync($"{unauthorizedFixture.BaseUri}/association-review/{AssociationId}"))!.Ok.ShouldBeTrue();
            await Assertions.Expect(deniedPage.Locator("#association-review-failed")).ToBeVisibleAsync();
            await Assertions.Expect(deniedPage.Locator("#association-candidates-group")).ToHaveCountAsync(0);
            await AssertZeroAxeViolationsAsync(deniedPage, "unauthorized-redacted");
        }

        // 3. F4 Timeout/DependencyDegraded visible reconciliation guidance (Q1), Conflict reload, Defer, eligible Resume, and Reject all + axe-core.
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        string phase = "NeedsReviewTimeout";
        long revision = 1;
        await using RealRenderFixture workflowFixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                ConfigureTwoCandidates(status, Volatile.Read(ref revision), observedAt);
                if (phase == "DeferredEligible")
                {
                    status.LifecycleState = LifecycleState.Deferred;
                    status.CanResume = true;
                    status.Candidates.Clear();
                    status.ResponsibleOwnerRole = "association-reviewer";
                    status.SafeNextAction = "resume-deferred";
                }
                else if (phase == "ConflictWinner")
                {
                    status.LifecycleState = LifecycleState.Associated;
                    status.ThresholdBand = Generated.AssociationThresholdBand.Auto;
                    status.Outcome = Generated.AssociationScoringOutcome.AutoAssociated;
                    status.DisabledActionReasonCodes = ["already-decided", "terminal-state"];
                }
            },
            SubmissionObserved = (command, _, _) =>
            {
                if (phase == "NeedsReviewTimeout")
                {
                    phase = "NeedsReviewOpenAfterTimeout";
                    throw new TimeoutException("simulated dispatch timeout");
                }

                if (phase == "NeedsReviewConflict")
                {
                    phase = "ConflictWinner";
                    Volatile.Write(ref revision, 5);
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "conflict", 409, "conflict", new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails
                        {
                            Code = "idempotency_conflict_association_decision",
                            Category = Generated.ProblemDetailsCategory.Conflict,
                        }, null);
                }

                submissions.Writer.TryWrite(command);
                if (command is Commands.DeferEmailProjectAssociation)
                {
                    phase = "DeferredEligible";
                    Volatile.Write(ref revision, 2);
                }
                else if (command is Commands.ResumeEmailAssociationReview)
                {
                    phase = "NeedsReviewReject";
                    Volatile.Write(ref revision, 3);
                }
                else if (command is Commands.RejectEmailProjectAssociation)
                {
                    phase = "NeedsReviewConflict";
                    Volatile.Write(ref revision, 4);
                }
            },
        });
        await workflowFixture.InitializeAsync();
        workflowFixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        await using IBrowserContext workflowCtx = await workflowFixture.NewContextAsync();
        IPage page = await OpenReviewAsync(workflowCtx, workflowFixture.BaseUri, AssociationId, "en");

        // Q1 + F4: Timeout locks active round and renders visible AssociationReviewReconciliationRequired in DOM; Refresh restores draft.
        await page.Locator(NoteSelector).FillAsync("Keep draft across timeout");
        await page.Locator("[data-chatbot-stable-id$='association-action-defer'] fluent-button").ClickAsync();
        await page.Locator("#association-decision-reason input").FillAsync("needs-review");
        await page.Locator("#association-decision-owner input").FillAsync("reviewer-1");
        await page.Locator("#association-decision-revisit input").FillAsync("2099-12-24 13:15");
        await page.Locator(SubmitSelector).ClickAsync();

        ILocator reconciliation = page.Locator("[data-chatbot-reconciliation-required]");
        await Assertions.Expect(reconciliation).ToBeVisibleAsync();
        await Assertions.Expect(reconciliation).ToContainTextAsync("The submission outcome is uncertain. Refresh to check the authoritative state before taking another action.");
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-defer']")).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, "reconciliation-required");

        // Refresh recovers open round with draft preserved -> submit Defer + axe-core.
        await page.Locator("#association-refresh").ClickAsync();
        await Assertions.Expect(page.Locator(NoteSelector)).ToHaveValueAsync("Keep draft across timeout");
        await page.Locator("[data-chatbot-stable-id$='association-action-defer'] fluent-button").ClickAsync();
        await AssertZeroAxeViolationsAsync(page, "defer-confirmation");
        await page.Locator(SubmitSelector).ClickAsync();

        // Eligible Deferred (canResume: true) -> Resume enabled + axe-core -> confirm & submit Resume.
        ILocator resume = page.Locator("[data-chatbot-stable-id$='association-action-resume'] fluent-button");
        await Assertions.Expect(resume).ToBeVisibleAsync();
        await Assertions.Expect(resume).Not.ToHaveAttributeAsync("aria-disabled", "true");
        await AssertZeroAxeViolationsAsync(page, "deferred-eligible-resume");
        await resume.ClickAsync();
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-candidates-group")).ToBeVisibleAsync();

        // Reject all + axe-core.
        await page.Locator("[data-chatbot-stable-id$='association-action-reject-all'] fluent-button").ClickAsync();
        await page.Locator("#association-decision-reason input").FillAsync("no-matching-project");
        await AssertZeroAxeViolationsAsync(page, "reject-all-confirmation");
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToBeVisibleAsync();

        // Conflict (409 idempotency_conflict_association_decision) -> reloads authoritative winner + axe-core.
        await page.Locator("#association-candidate-radio-0").ClickAsync();
        await page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button").ClickAsync();
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-refreshed")).ToBeVisibleAsync();
        await AssertZeroAxeViolationsAsync(page, "conflict-reloaded-winner");
    }

    /// <summary>Checks the authorized source and small M1 score contributions on an automatic association.</summary>
    /// <param name="language">The language used for the interactive review.</param>
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task AutomaticAssociationShowsSourceEvidenceAndSmallLearnedContributionsAsync(string language)
    {
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                ConfigureTwoCandidates(status, 2, observedAt);
                Generated.AssociationCandidate source = status.Candidates.First();
                status.Candidates = [source];
                status.EvidenceRefs = source.EvidenceRefs;
                status.Exclusions = [];
                status.CurrentProjectId = ProjectAlpha;
                status.CorrectionTargetProjectIds = [ProjectBeta];
                status.LifecycleState = LifecycleState.Associated;
                status.Outcome = Generated.AssociationScoringOutcome.AutoAssociated;
                status.ThresholdBand = Generated.AssociationThresholdBand.Auto;
                status.ConfidenceScore = source.ConfidenceScore = 0.980401;
                status.KernelVersion = "association-learned.kernel.m1.v1";
                status.ReasonCodes = [Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched, Generated.AssociationReasonCode.CorrectionLearnedSignalApplied];
                status.NextActionReasonCodes = [];
                Generated.AssociationLearnedSignalProvenance learned = new()
                {
                    DatasetVersion = "association-learned.dataset.m1.v1",
                    SourceAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
                    SourceCorrectionId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ:correction:3",
                    TargetProjectId = ProjectAlpha,
                    PolicySnapshotVersion = "policy-m1-v1",
                    AuthorizationEvidenceRef = "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB1",
                    FeatureKind = "conversation-thread-correction",
                    FeatureKey = "thread-001",
                    WeightClass = "bounded-m1-candidate",
                    RawWeight = 0.20,
                    AppliedContribution = 0.000401,
                    CalibrationRunReference = "eval-run-m1-2026-12",
                    RedactionState = Generated.AssociationLearnedSignalProvenanceRedactionState.Metadata_only,
                    ReasonCode = Generated.AssociationReasonCode.CorrectionLearnedSignalApplied,
                    RecordedAtUtc = observedAt.AddDays(-1),
                    ExpiresAtUtc = observedAt.AddDays(1),
                };
                status.LearnedSignalEvaluations = [learned];
                source.ConfidenceInputs =
                [
                    new Generated.AssociationConfidenceInput
                    {
                        SignalClass = Generated.AssociationSignalClass.Correction,
                        ReasonCode = learned.ReasonCode,
                        Weight = learned.AppliedContribution,
                        EvidenceReference = $"correction-learned:{learned.SourceCorrectionId}",
                        EvidenceFingerprint = "fp-learned",
                        LearnedProvenance = learned,
                    },
                ];
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, language);
        await Assertions.Expect(page.Locator("[data-chatbot-review-learned-signals]")).ToContainTextAsync("0.000401");
        await AssertSourceEvidenceAsync(page, language);
        await Assertions.Expect(page.Locator("[data-chatbot-candidate-learned-provenance]")).ToContainTextAsync("0.000401");
        await AssertZeroAxeViolationsAsync(page, $"Automatic-Associated-{language}");
    }

    /// <summary>
    /// Story 2.10 live Kestrel + Chromium + axe-core WCAG 2.2 AA acceptance test for S2 correction entry
    /// in both English and French: non-modal inline correction, invalid target &amp; unsafe rationale focus/aria-invalid,
    /// eligible correction commit entering <c>Correcting</c> with predecessor/successor &amp; AI containment notice
    /// without claiming completion, 409 conflict reload, F4 timeout reconciliation lock, and 403 data clearing.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe(string language)
    {
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        string phase = "associated";
        long revision = 2;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            SubmitTaskIdOverride = "01ARZ3NDEKTSV4RRFFQ69G5FTK",
            ConfigureAssociationRead = status =>
            {
                ConfigureTwoCandidates(status, Volatile.Read(ref revision), observedAt);
                status.Candidates = phase == "correcting" ? [] : [status.Candidates.First()];
                status.EvidenceRefs = phase == "correcting" ? [] : status.Candidates.First().EvidenceRefs;
                status.Exclusions = [];
                status.CurrentProjectId = phase == "correcting" ? ProjectBeta : ProjectAlpha;
                status.CorrectionTargetProjectIds = phase is "correcting" or "ineligible" ? null : ["project-gamma", ProjectBeta];
                status.PriorProjectId = phase == "correcting" ? ProjectAlpha : null;
                status.CorrectedProjectId = phase == "correcting" ? ProjectBeta : null;
                status.PredecessorAssociationId = phase == "correcting" ? AssociationId : null;
                status.SupersedesAssociationId = phase == "correcting" ? AssociationId : null;
                status.SupersedingCorrectionId = phase == "correcting" ? $"{AssociationId}:correction:3" : null;
                status.LifecycleState = phase == "correcting" ? LifecycleState.Correcting : LifecycleState.Associated;
                status.DownstreamImpactStatus = phase == "correcting" ? "correcting" : null;
                status.PropagationStatus = phase == "correcting" ? "correcting" : null;
                status.IsCorrectedContextStale = phase == "correcting";
                status.SafeNextAction = phase == "correcting" ? "wait-for-propagation" : "none";
            },
            SubmissionObserved = (command, _, _) =>
            {
                submissions.Writer.TryWrite(command);
                if (phase == "timeout")
                {
                    phase = "associated";
                    throw new TimeoutException("Simulated Story 2.10 correction timeout.");
                }

                if (phase == "conflict")
                {
                    phase = "correcting";
                    Volatile.Write(ref revision, 3);
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "Conflict",
                        (int)HttpStatusCode.Conflict,
                        "{}",
                        new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails
                        {
                            Code = language == "en" ? "association_stale_evidence" : "idempotency_conflict_correction",
                            Category = Generated.ProblemDetailsCategory.Conflict,
                        },
                        null);
                }

                if (phase == "forbidden")
                {
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "Forbidden",
                        (int)HttpStatusCode.Forbidden,
                        "{}",
                        new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails
                        {
                            Code = "authorization_denied",
                            Category = Generated.ProblemDetailsCategory.Authorization_denied,
                        },
                        null);
                }

                phase = "correcting";
                Volatile.Write(ref revision, 3);
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, language);

        // Non-modal inline correction surface (never an open modal or dialog).
        await Assertions.Expect(page.Locator("dialog[open], [role='dialog']:visible")).ToHaveCountAsync(0);
        ILocator group = page.Locator("[id$='correction-targets']");
        ILocator radio0 = page.Locator("[id$='correction-target-0']");
        ILocator radio1 = page.Locator("[id$='correction-target-1']");
        ILocator rationale = page.Locator("fluent-textarea[id$='association-correction-rationale'] textarea");
        ILocator submitCorrection = page.Locator("[data-chatbot-stable-id$='association-correction-submit'] fluent-button");

        await AssertSourceEvidenceAsync(page, language);
        await AssertZeroAxeViolationsAsync(page, $"Story210-Associated-{language}");

        // Invalid correction with no target selected: disabled attempt focuses summary and marks radiogroup invalid ONLY.
        await rationale.FillAsync("Safe metadata rationale");
        await Assertions.Expect(submitCorrection).ToHaveAttributeAsync("aria-disabled", "true");
        await submitCorrection.ClickAsync(new() { Force = true });
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(group).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(group).ToHaveAttributeAsync("aria-describedby", "association-review-validation-summary");
        await Assertions.Expect(page.Locator("#association-review-validation-summary")).ToBeVisibleAsync();
        await page.Locator("[id$='association-fix-validation']").ClickAsync();
        await Assertions.Expect(radio0).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("fluent-textarea[id$='association-correction-rationale']")).ToHaveAttributeAsync("aria-invalid", "false");
        await Assertions.Expect(rationale).ToHaveValueAsync("Safe metadata rationale");

        // Select alternate target via keyboard (ArrowDown to Project Beta) and test unsafe rationale validation.
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(radio1).ToHaveAttributeAsync("aria-checked", "true");
        await AssertSourceEvidenceAsync(page, language);
        (await group.GetAttributeAsync("aria-describedby")).ShouldBeNull();
        await rationale.FillAsync("Bearer\nsecret-token");
        await submitCorrection.ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        await Assertions.Expect(rationale).ToHaveAttributeAsync("aria-invalid", "true");
        submissions.Reader.TryPeek(out _).ShouldBeFalse();

        // F4 timeout locks the round with reconciliation guidance and preserves draft on Refresh.
        await rationale.FillAsync("Correcting to Project Beta from safe metadata.");
        phase = "timeout";
        await submitCorrection.ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-reconciliation-required]")).ToBeVisibleAsync();
        submissions.Reader.TryRead(out Commands.IChatBotCommand? timedOutCmd).ShouldBeTrue();
        timedOutCmd.ShouldBeOfType<Commands.CorrectEmailProjectAssociation>();
        await AssertZeroAxeViolationsAsync(page, $"Story210-Timeout-{language}");

        await page.Locator("#association-refresh").ClickAsync();
        await Assertions.Expect(rationale).ToHaveValueAsync("Correcting to Project Beta from safe metadata.");
        await Assertions.Expect(submitCorrection).ToHaveAttributeAsync("aria-disabled", "true");
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
        phase = "correcting";
        Volatile.Write(ref revision, 3);
        await page.Locator("#association-refresh").ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-correction-ai-blocked]")).ToBeVisibleAsync();
        submissions.Reader.TryPeek(out _).ShouldBeFalse();

        // Eligible commit -> sends DecisionSlotId & ExpectedRevision, reloads into Correcting with predecessor/successor & AI block.
        phase = "associated";
        Volatile.Write(ref revision, 2);
        await page.ReloadAsync();
        await radio1.ClickAsync();
        await rationale.FillAsync("Correcting to Project Beta from safe metadata.");
        await submitCorrection.ClickAsync();
        ILocator body = page.Locator("body");
        await Assertions.Expect(body).ToContainTextAsync($"{AssociationId}:correction:3");
        await Assertions.Expect(body).ToContainTextAsync(AssociationId);
        await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-correction-submit']")).ToHaveCountAsync(0);
        submissions.Reader.TryRead(out Commands.IChatBotCommand? committedCmd).ShouldBeTrue();
        var correction = committedCmd.ShouldBeOfType<Commands.CorrectEmailProjectAssociation>();
        correction.CandidateEvidenceFingerprint.ShouldBe(new string('c', 64));
        correction.PriorProjectId.ShouldBe(ProjectAlpha);
        correction.TargetProjectId.ShouldBe(ProjectBeta);
        correction.ExpectedRevision.ShouldBe(2);
        correction.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 2));
        await AssertZeroAxeViolationsAsync(page, $"Story210-Correcting-{language}");

        // 409 conflict reloads authoritative state.
        phase = "associated";
        Volatile.Write(ref revision, 2);
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("[id$='correction-targets']")).ToBeVisibleAsync();
        await radio1.ClickAsync();
        await rationale.FillAsync("Competing correction");
        phase = "conflict";
        await submitCorrection.ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-refreshed")).ToBeVisibleAsync();
        submissions.Reader.TryRead(out _).ShouldBeTrue();
        await AssertZeroAxeViolationsAsync(page, $"Story210-Conflict-{language}");

        // 403 authorization denial clears sensitive draft/candidate state.
        phase = "associated";
        Volatile.Write(ref revision, 2);
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("[id$='correction-targets']")).ToBeVisibleAsync();
        await radio1.ClickAsync();
        await rationale.FillAsync("Will be cleared on 403");
        phase = "forbidden";
        await submitCorrection.ClickAsync();
        await Assertions.Expect(page.Locator("[id$='correction-targets']")).ToHaveCountAsync(0);
        submissions.Reader.TryRead(out _).ShouldBeTrue();
        (await page.ContentAsync()).ShouldNotContain("Will be cleared on 403");
        (await page.ContentAsync()).ShouldNotContain("mailbox:project-alpha");
        await AssertZeroAxeViolationsAsync(page, $"Story210-Forbidden-{language}");

        phase = "ineligible";
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#association-review-status")).ToBeVisibleAsync();
        await Assertions.Expect(group).ToHaveCountAsync(0);
        await Assertions.Expect(submitCorrection).ToHaveCountAsync(0);
        await AssertZeroAxeViolationsAsync(page, $"Story210-Ineligible-{language}");
    }

    /// <summary>Exercises the authorized owner history across delay, retry and late completion on the live S2 route.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync(string language)
    {
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        string incident = new('d', 64);
        bool french = language == "fr";
        DateTimeOffset start = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        long revision = 6;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                long head = Volatile.Read(ref revision);
                bool complete = head == 10;
                ConfigureTwoCandidates(status, head, start);
                status.Candidates = [];
                status.EvidenceRefs = [];
                status.Exclusions = [];
                status.CorrelationId = correlation;
                status.OperationId = operation;
                status.PriorProjectId = ProjectAlpha;
                status.CurrentProjectId = status.CorrectedProjectId = ProjectBeta;
                status.PredecessorAssociationId = AssociationId;
                status.SupersedingCorrectionId = $"{AssociationId}:correction:3";
                status.IsCorrectedContextStale = !complete;
                status.LifecycleState = complete ? LifecycleState.Corrected : head == 7 ? LifecycleState.CorrectionDelayed : LifecycleState.Correcting;
                status.DownstreamImpactStatus = status.PropagationStatus = complete ? "complete" : head == 7 ? "delayed" : "correcting";
                status.PropagationProgressNumerator = complete ? 3 : 1;
                status.PropagationProgressDenominator = 3;
                status.PropagationEstimatedCompletionAtUtc = start.AddMinutes(10);
                status.ResponsibleOwnerRole = complete ? null : "operations";
                status.SafeNextAction = complete ? null : head == 7 ? "escalate-to-operations" : "wait-for-propagation";
                status.RequiredStoreKeys = ["private-store-key"];
                status.CorrectionActorId = "private-actor-id";
                status.CorrectionProgress = new()
                {
                    SourceVersion = 3,
                    StartedAtUtc = start,
                    CompletedAtUtc = complete ? start.AddMinutes(14) : null,
                    Items =
                    [
                        new() { ItemId = new('a', 64), Kind = "association-routing", Owner = "ChatBot", SourceVersion = 2,
                            RequiredOutcome = "rebuild", State = "success", Attempts = [Attempt(5, "success", 2, 3)] },
                        new() { ItemId = new('b', 64), Kind = "conversation-record", Owner = "Conversations", SourceVersion = 30,
                            RequiredOutcome = "repair", State = complete ? "success" : "failed",
                            Attempts = complete ? [Attempt(6, "failed", 30, 30), Attempt(8, "success", 30, 31)] : [Attempt(6, "failed", 30, 30)] },
                        new() { ItemId = new('c', 64), Kind = "file-disclosure", Owner = "Folders", SourceVersion = 9,
                            RequiredOutcome = "disposition", State = complete ? "cannot-repair" : "outstanding",
                            Attempts = complete ? [Attempt(9, "cannot-repair", 9, 9)] : [] },
                    ],
                    Incidents = head < 7 ? [] :
                    [
                        new() { IncidentId = incident, Severity = "P2", Revision = 7, DelayedAtUtc = start.AddMinutes(11),
                            ResponsibleOwnerRole = "operations", SafeNextAction = "escalate-to-operations" },
                    ],
                };
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, language);
        ILocator summary = page.Locator(".chatbot-association-correction");
        ILocator items = page.Locator("[data-chatbot-correction-item]");
        ILocator history = page.Locator("[data-chatbot-correction-history]");
        ILocator refresh = page.Locator("#association-refresh");
        ILocator blocked = page.Locator("[data-chatbot-correction-ai-blocked]");
        string failed = french ? "Échec de la tentative" : "Attempt failed";
        await Assertions.Expect(summary).ToContainTextAsync(french ? "1 sur 3" : "1 of 3");
        await Assertions.Expect(summary).ToContainTextAsync(french ? "Fin estimée" : "Estimated completion");
        await Assertions.Expect(summary).ToContainTextAsync(french ? "Attendez la propagation" : "Wait for propagation");
        await Assertions.Expect(summary).ToContainTextAsync($"{AssociationId}:correction:3");
        foreach (string id in new[] { operation, correlation, ProjectAlpha, ProjectBeta })
        {
            await Assertions.Expect(summary).ToContainTextAsync(id);
        }
        await Assertions.Expect(blocked).ToBeVisibleAsync();
        await Assertions.Expect(items).ToHaveCountAsync(3);
        for (int i = 0; i < 3; i++)
        {
            await Assertions.Expect(items.Nth(i)).ToContainTextAsync(new string("abc"[i], 64));
        }
        await Assertions.Expect(items.First).ToContainTextAsync(french ? "Reconstruction confirmée" : "Rebuild confirmed");
        await Assertions.Expect(items.Nth(1)).ToContainTextAsync(failed);
        await Assertions.Expect(items.Nth(1)).ToContainTextAsync(french ? "Le responsable peut réessayer" : "The owner can retry");
        await Assertions.Expect(items.Last).ToContainTextAsync(french ? "Service de dossiers" : "Folder service");
        await Assertions.Expect(items.Last).ToContainTextAsync(french ? "En attente" : "Outstanding");
        await Assertions.Expect(history).Not.ToContainTextAsync(incident);
        await AssertZeroAxeViolationsAsync(page, $"Correction in progress {language}");

        Volatile.Write(ref revision, 7);
        await refresh.PressAsync("Enter");
        await Assertions.Expect(history).ToContainTextAsync(incident);
        await Assertions.Expect(history).ToContainTextAsync("P2");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-heading]")).ToBeFocusedAsync();
        await Assertions.Expect(summary).ToContainTextAsync(french ? "Escaladez aux opérations" : "Escalate to operations");
        await Assertions.Expect(blocked).ToBeVisibleAsync();
        await AssertZeroAxeViolationsAsync(page, $"Correction delayed {language}");

        Volatile.Write(ref revision, 10);
        await refresh.PressAsync("Enter");
        await Assertions.Expect(summary).ToContainTextAsync(french ? "3 sur 3" : "3 of 3");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-heading]")).ToBeFocusedAsync();
        await Assertions.Expect(summary).ToContainTextAsync(french ? "Correction terminée" : "Correction complete");
        await Assertions.Expect(summary).Not.ToContainTextAsync(french ? "Escaladez" : "Escalate");
        await Assertions.Expect(blocked).ToHaveCountAsync(0);
        await Assertions.Expect(items.Nth(1)).ToContainTextAsync(french ? "Réparation confirmée" : "Repair confirmed");
        await Assertions.Expect(items.Nth(1)).ToContainTextAsync(failed);
        await Assertions.Expect(items.Nth(1)).Not.ToContainTextAsync(french ? "Le responsable peut réessayer" : "The owner can retry");
        await Assertions.Expect(items.Nth(1)).ToContainTextAsync(french ? "de 30 à 31" : "from 30 to 31");
        await Assertions.Expect(items.Last).ToContainTextAsync(french ? "Réparation impossible" : "Cannot repair");
        await Assertions.Expect(history).ToContainTextAsync(incident);
        await Assertions.Expect(history).ToContainTextAsync("P2");
        foreach (string token in new[] { "private-actor-id", "private-store-key", "cannot-repair", "escalate-to-operations", "conversation-record" })
        {
            (await page.ContentAsync()).ShouldNotContain(token);
        }
        await AssertZeroAxeViolationsAsync(page, $"Correction completed late {language}");

        Generated.AssociationCorrectionAttempt Attempt(long atRevision, string outcome, long before, long after)
            => new()
            {
                Revision = atRevision,
                StartedAtUtc = start.AddMinutes(atRevision > 7 ? atRevision + 3 : atRevision - 5),
                CompletedAtUtc = start.AddMinutes(atRevision > 7 ? atRevision + 4 : atRevision - 4),
                OldSourceVersion = before,
                NewSourceVersion = after,
                Outcome = outcome,
            };
    }

    /// <summary>A new destination selection cannot relabel a completed correction and its owner responses.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task CompletedCorrectionKeepsItsDestinationWhileDraftingTheNextCorrectionAsync(string language)
    {
        const string next = "project-gamma";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
        DateTimeOffset start = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                ConfigureTwoCandidates(status, 6, start);
                status.Candidates = [];
                status.EvidenceRefs = [];
                status.Exclusions = [];
                status.LifecycleState = LifecycleState.Corrected;
                status.OperationId = operation;
                status.PriorProjectId = ProjectAlpha;
                status.CurrentProjectId = status.CorrectedProjectId = ProjectBeta;
                status.PredecessorAssociationId = AssociationId;
                status.SupersedingCorrectionId = $"{AssociationId}:correction:3";
                status.DownstreamImpactStatus = status.PropagationStatus = "complete";
                status.PropagationProgressNumerator = status.PropagationProgressDenominator = 1;
                status.CorrectionTargetProjectIds = [next];
                status.CorrectionProgress = new()
                {
                    SourceVersion = 3,
                    StartedAtUtc = start,
                    CompletedAtUtc = start.AddMinutes(2),
                    Items = [new()
                    {
                        ItemId = new string('a', 64), Kind = "association-routing", Owner = "ChatBot", SourceVersion = 2,
                        RequiredOutcome = "rebuild", State = "success",
                        Attempts = [new() { Revision = 5, StartedAtUtc = start, CompletedAtUtc = start.AddMinutes(1),
                            OldSourceVersion = 2, NewSourceVersion = 3, Outcome = "success" }],
                    }],
                };
            },
            SubmissionObserved = (_, _, _) => throw new InvalidOperationException("Draft selection cannot submit a correction."),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, language);
        ILocator summary = page.Locator(".chatbot-association-correction");
        ILocator target = summary.Locator("[id$='correction-target-0']");
        string destination = language == "fr" ? $"Projet cible {ProjectBeta}" : $"Target project {ProjectBeta}";
        await Assertions.Expect(summary).ToContainTextAsync(destination);
        await target.PressAsync("Enter");
        await Assertions.Expect(target).ToHaveAttributeAsync("aria-checked", "true");
        await Assertions.Expect(page.Locator("[data-chatbot-selected-project-summary]")).ToContainTextAsync(next);
        await Assertions.Expect(summary).ToContainTextAsync(language == "fr" ? "Correction terminée" : "Correction complete");
        await Assertions.Expect(summary).ToContainTextAsync(ProjectAlpha);
        await Assertions.Expect(summary).ToContainTextAsync(operation);
        await Assertions.Expect(page.Locator("[data-chatbot-correction-item]")).ToContainTextAsync(
            language == "fr" ? "Reconstruction confirmée" : "Rebuild confirmed");
        await Assertions.Expect(summary).ToContainTextAsync(destination);
        await AssertZeroAxeViolationsAsync(page, $"Completed correction and distinct draft {language}");
    }

    private static async Task AssertSourceEvidenceAsync(IPage page, string language)
    {
        ILocator source = page.Locator($"[data-chatbot-comparison-candidate='{ProjectAlpha}']");
        await Assertions.Expect(source).ToBeVisibleAsync();
        await Assertions.Expect(source.Locator("[data-chatbot-evidence-state='Available']")).ToContainTextAsync("mailbox:project-alpha");
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-freshness]")).ToHaveCountAsync(1);
        ILocator freshness = page.Locator("[data-chatbot-evidence-freshness='fresh']");
        await Assertions.Expect(freshness).ToBeVisibleAsync();
        await Assertions.Expect(freshness).ToContainTextAsync(language == "fr" ? "Fraîche" : "Fresh");
        await Assertions.Expect(freshness).ToContainTextAsync("2026");
        (await page.ContentAsync()).ShouldNotContain("mailbox:project-beta");
    }

    private static async Task<IPage> OpenReviewAsync(IBrowserContext context, string baseUri, string associationId, string language)
    {
        await context.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = $"c={language}|uic={language}", Url = baseUri }]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        (await page.GotoAsync($"{baseUri}/association-review/{associationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("#association-review-status")).ToBeVisibleAsync();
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

    private static void ConfigureTwoCandidates(Generated.AssociationRoutingStatus status, long revision, DateTimeOffset observedAt)
    {
        status.SourceVersion = revision;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-thread-root-01";
        status.SourceThreadId = "thread-segment-99";
        status.DetectedAt = observedAt.AddMinutes(-2);
        status.LifecycleState = LifecycleState.NeedsReview;
        status.Outcome = Generated.AssociationScoringOutcome.CandidatesGenerated;
        status.ThresholdBand = Generated.AssociationThresholdBand.Ambiguous;
        status.DecisionEvidenceFingerprint = new string('c', 64);
        status.MailboxAssociationContext = CurrentContext(revision, status.CorrelationId);
        var evidenceA = new Generated.AssociationEvidenceReference
        {
            EvidenceReference = "mailbox:project-alpha",
            EvidenceFingerprint = "fp-alpha",
            EvidenceKind = "ExplicitProjectIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = observedAt,
        };
        var evidenceB = new Generated.AssociationEvidenceReference
        {
            EvidenceReference = "mailbox:project-beta",
            EvidenceFingerprint = "fp-beta",
            EvidenceKind = "ConversationThreadIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = observedAt,
        };
        status.Candidates =
        [
            new Generated.AssociationCandidate
            {
                ProjectId = ProjectAlpha,
                DisplayName = "Project Alpha",
                ConfidenceScore = 0.82,
                Rank = 1,
                ReasonCodes = [Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                EvidenceRefs = [evidenceA],
                ConfidenceInputs = [],
                RequiredEvidenceComplete = true,
            },
            new Generated.AssociationCandidate
            {
                ProjectId = ProjectBeta,
                DisplayName = "Project Beta",
                ConfidenceScore = 0.71,
                Rank = 2,
                ReasonCodes = [Generated.AssociationReasonCode.ConversationThreadMatched],
                EvidenceRefs = [evidenceB],
                ConfidenceInputs = [],
                RequiredEvidenceComplete = true,
            },
        ];
        var redactedExclusionEvidence = new Generated.AssociationEvidenceReference
        {
            EvidenceReference = "suppressed-secret-project",
            EvidenceFingerprint = "fp-suppressed-exclusion",
            EvidenceKind = "ExplicitProjectIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Redacted,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Redacted,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = observedAt,
        };
        status.Exclusions =
        [
            new Generated.AssociationExclusion
            {
                ProjectId = "suppressed-secret-project",
                State = Generated.AssociationExclusionState.Unauthorized,
                ReasonCode = Generated.AssociationReasonCode.NoAuthorizedCandidate,
                EvidenceReference = "suppressed-secret-project",
                EvidenceFingerprint = "fp-suppressed-exclusion",
            },
        ];
        status.EvidenceRefs = [evidenceA, evidenceB, redactedExclusionEvidence];
    }

    private static Generated.MailboxAssociationContextStatus CurrentContext(long version, string correlationId)
        => new()
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = version,
            CorrelationId = correlationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
}
