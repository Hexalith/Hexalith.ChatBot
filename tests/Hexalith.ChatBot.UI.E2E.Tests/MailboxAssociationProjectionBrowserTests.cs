using System.Net;
using System.Threading.Channels;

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
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;
using GatewayContextAction = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextNextAction;
using GatewayContextState = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Uses the interactive Chromium DOM to verify typed association refresh on advisory invalidation.</summary>
public sealed class MailboxAssociationProjectionBrowserTests
{
    /// <summary>Exercises the real confirmation form and re-reads on either side of a review round.</summary>
    [Fact]
    public async Task HumanReviewShouldDeferThenResumeOnANewRevisionWithoutOfferingWorkerActions()
    {
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        int revision = 1;
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = Volatile.Read(ref revision);
                status.LifecycleState = status.SourceVersion == 2 ? LifecycleState.Deferred : LifecycleState.NeedsReview;
                status.CanResume = status.SourceVersion == 2;
                status.DecisionEvidenceFingerprint = $"capture-{status.SourceVersion}";
            },
            SubmissionObserved = (command, _, _) =>
            {
                _ = Interlocked.Increment(ref revision);
                _ = submissions.Writer.TryWrite(command);
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{associationId}").ConfigureAwait(true);
        ILocator Action(string code) => page.Locator($"[data-chatbot-stable-id$='association-action-{code}'] fluent-button");
        ILocator submit = page.Locator("[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button");
        await Assertions.Expect(Action("defer")).ToBeVisibleAsync().ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");
        await Assertions.Expect(Action("mark-needs-review")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("skip")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("annotate")).ToHaveCountAsync(0).ConfigureAwait(true);

        await Action("defer").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        await page.Locator("#association-decision-reason input").FillAsync("needs-information").ConfigureAwait(true);
        await page.Locator("#association-decision-owner input").FillAsync("reviewer").ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        await page.Locator("#association-decision-revisit input").FillAsync("2099-12-24 13:15").ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("choose-candidate")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("reject-all")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("defer")).ToHaveCountAsync(0).ConfigureAwait(true);
        submissions.Reader.TryRead(out Commands.IChatBotCommand? first).ShouldBeTrue();
        var deferred = first.ShouldBeOfType<Commands.DeferEmailProjectAssociation>();
        deferred.OwnerId.ShouldBe("reviewer");
        deferred.Reason.ShouldBe("needs-information");
        deferred.RevisitAt.ShouldBe(new DateTimeOffset(2099, 12, 24, 13, 15, 0, TimeSpan.Zero));
        deferred.ExpectedRevision.ShouldBe(1);

        await Action("resume").ClickAsync().ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("choose-candidate")).ToBeVisibleAsync().ConfigureAwait(true);
        submissions.Reader.TryRead(out Commands.IChatBotCommand? second).ShouldBeTrue();
        var resumed = second.ShouldBeOfType<Commands.ResumeEmailAssociationReview>();
        resumed.ExpectedRevision.ShouldBe(2);
        resumed.CandidateEvidenceFingerprint.ShouldBe("capture-2");
        resumed.DecisionSlotId.ShouldNotBe(deferred.DecisionSlotId);
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationViewsShouldUseTheTypedReadOnSignalAndReconnect(bool showWhyPanel)
    {
        const string poison = "do not render this pushed payload";
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string tenant = MailboxAssociationProjectionTestHub.Tenant;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        int sourceVersion = 1;
        Channel<HubCallerContext> joins = Channel.CreateUnbounded<HubCallerContext>();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _ = builder.Services.AddSingleton(joins);
        _ = builder.Services.AddSignalR();
        WebApplication hubHost = builder.Build();
        await using var hubHostLifetime = hubHost.ConfigureAwait(true);
        _ = hubHost.MapHub<MailboxAssociationProjectionTestHub>(MailboxAssociationProjectionChange.HubPath);
        await hubHost.StartAsync(cancellationToken).ConfigureAwait(true);
        IHubContext<MailboxAssociationProjectionTestHub> hub = hubHost.Services.GetRequiredService<IHubContext<MailboxAssociationProjectionTestHub>>();

        LiveChatBotUiHost host = new(
            createClient: () => new FakeChatBotClient
            {
                ConfigureAssociationRead = status =>
                {
                    int version = Volatile.Read(ref sourceVersion);
                    if (version == 4)
                    {
                        throw new InvalidOperationException(poison);
                    }

                    status.Candidates.Single().DisplayName = $"Typed candidate version {version}";
                    status.KernelVersion = $"typed-kernel-v{version}";
                    status.MailboxAssociationContext = new()
                    {
                        State = version == 2 ? GatewayContextState.Stale : GatewayContextState.Current,
                        SourceVersion = version,
                        CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                        NextSafeAction = version == 2 ? GatewayContextAction.RetryStatus : GatewayContextAction.None,
                    };
                },
                ConfigurePendingApproval = item =>
                {
                    item.AssociationId = associationId;
                    item.ProjectId = "project-alpha";
                },
            },
            configureServices: services => services.AddSingleton(new ChatBotHubEndpoint(
                new Uri(hubHost.Urls.Single()), static () => Task.FromResult<string?>("fixture-token"))));
        await using var hostLifetime = host.ConfigureAwait(true);
        _ = host.Server;
        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
        string? chrome = RealRenderFixture.ResolveChromeExecutable();
        IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(chrome) ? null : chrome,
            Args = ["--no-sandbox", "--disable-dev-shm-usage"],
        }).ConfigureAwait(true);
        await using var browserLifetime = browser.ConfigureAwait(true);
        IPage page = await browser.NewPageAsync().ConfigureAwait(true);
        string route = showWhyPanel ? "/projects/project-alpha/conversation" : $"/association-review/{associationId}";
        _ = await page.GotoAsync(host.BaseUri + route).ConfigureAwait(true);
        HubCallerContext firstJoin = await joins.Reader.ReadAsync(cancellationToken).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(true);
        if (showWhyPanel)
        {
            await page.Locator(".chatbot-approval-conversation-item fluent-button[data-chatbot-approval-evidence-freshness]").ClickAsync().ConfigureAwait(true);
        }

        ILocator view = page.Locator(showWhyPanel ? ".chatbot-why-project-panel" : ".chatbot-association-candidate-list");
        ILocator contextStatus = page.Locator(showWhyPanel ? "#why-project-mailbox-context" : "#association-review-mailbox-context");
        string typedVersionPrefix = showWhyPanel ? "typed-kernel-v" : "Typed candidate version ";
        await Assertions.Expect(view).ToContainTextAsync(typedVersionPrefix + "1").ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");

        Volatile.Write(ref sourceVersion, 2);
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "999", ["displayName"] = poison },
            cancellationToken).ConfigureAwait(true);
        await Assertions.Expect(contextStatus).ToContainTextAsync("Mailbox association context is out of date.").ConfigureAwait(true);
        await Assertions.Expect(contextStatus).ToContainTextAsync("Check status again").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(typedVersionPrefix + "2").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(poison).ConfigureAwait(true);

        Volatile.Write(ref sourceVersion, 3);
        firstJoin.Abort();
        HubCallerContext secondJoin = await joins.Reader.ReadAsync(cancellationToken).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(true);
        secondJoin.ConnectionId.ShouldNotBe(firstJoin.ConnectionId);
        await Assertions.Expect(view).ToContainTextAsync(typedVersionPrefix + "3").ConfigureAwait(true);

        Volatile.Write(ref sourceVersion, 4);
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "4" },
            cancellationToken).ConfigureAwait(true);
        ILocator readFailure = page.Locator(showWhyPanel ? "#why-project-unavailable" : "#association-review-failed");
        await Assertions.Expect(readFailure).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(view).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(poison).ConfigureAwait(true);
    }
}
