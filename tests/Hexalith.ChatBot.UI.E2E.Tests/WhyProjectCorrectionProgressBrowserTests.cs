using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Exercises the conversation evidence panel and the fresh association review read in Chromium.</summary>
public sealed class WhyProjectCorrectionProgressBrowserTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string CorrectionId = AssociationId + ":correction:3";
    private const string Conversation = "/projects/project-alpha/conversation";
    private const string SuppliedLink = "https://untrusted.invalid/correction";
    private const string Panel = "[data-chatbot-why-project-panel]";

    /// <summary>A keyboard user can follow the authorized correction into local, freshly loaded S2 progress.</summary>
    [Theory]
    [InlineData("en", "View correction progress", "Items resolved · 0 of 1")]
    [InlineData("fr", "Voir la progression de la correction", "Éléments traités · 0 sur 1")]
    public async Task KeyboardOpensCurrentAssociationProgressAsync(string language, string action, string count)
    {
        FakeChatBotClient client = CreateClient(AssociationId, true, CorrectionId);
        RealRenderFixture fixture = new(() => client);
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await OpenPanelAsync(context, fixture.BaseUri, language).ConfigureAwait(true);
        ILocator panel = page.Locator(Panel);
        ILocator progress = panel.GetByText(action, new() { Exact = true });
        await Assertions.Expect(progress).ToBeVisibleAsync().ConfigureAwait(true);
        await panel.Locator("[data-chatbot-why-close='true']").FocusAsync().ConfigureAwait(true);
        bool reachedProgress = false;
        for (int tab = 0; tab < 8; tab++)
        {
            await page.Keyboard.PressAsync("Tab").ConfigureAwait(true);
            if (await progress.EvaluateAsync<bool>("el => el === document.activeElement || el.contains(document.activeElement)").ConfigureAwait(true))
            {
                reachedProgress = true;
                break;
            }
        }

        reachedProgress.ShouldBeTrue("View correction progress link should be reachable by keyboard Tab from the Why panel header.");
        await Assertions.Expect(progress).ToBeFocusedAsync().ConfigureAwait(true);
        int reads = client.AssociationReadCount;
        await page.Keyboard.PressAsync("Enter").ConfigureAwait(true);

        await Assertions.Expect(page).ToHaveURLAsync($"{fixture.BaseUri}/association-review/{AssociationId}").ConfigureAwait(true);
        await Assertions.Expect(page.Locator(".chatbot-association-correction")).ToContainTextAsync(count).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("[data-chatbot-correction-item]")).ToContainTextAsync(new string('a', 64)).ConfigureAwait(true);
        client.AssociationReadCount.ShouldBeGreaterThan(reads);
    }

    /// <summary>Without permission, a valid local identifier and a correction, S1 offers no progress navigation.</summary>
    [Theory]
    [InlineData(AssociationId, false, CorrectionId)]
    [InlineData(AssociationId, null, CorrectionId)]
    [InlineData("../other", true, CorrectionId)]
    [InlineData(AssociationId, true, null)]
    public async Task UnavailableProgressHasNoNavigationAsync(string associationId, bool? available, string? correctionId)
    {
        FakeChatBotClient client = CreateClient(associationId, available, correctionId);
        RealRenderFixture fixture = new(() => client);
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await OpenPanelAsync(context, fixture.BaseUri, "en").ConfigureAwait(true);
        ILocator panel = page.Locator(Panel);
        await Assertions.Expect(panel.Locator("[href], [role=link], [data-chatbot-correction-link]")).ToHaveCountAsync(0).ConfigureAwait(true);
        await panel.Locator("[data-chatbot-why-close='true']").FocusAsync().ConfigureAwait(true);
        await panel.Locator("[data-chatbot-why-close='true']").PressAsync("Enter").ConfigureAwait(true);
        await Assertions.Expect(panel).ToHaveCountAsync(0).ConfigureAwait(true);
        page.Url.ShouldBe(fixture.BaseUri + Conversation);
        client.AssociationReadCount.ShouldBe(1);
    }

    private static async Task<IPage> OpenPanelAsync(IBrowserContext context, string baseUri, string language)
    {
        await context.AddCookiesAsync([new Cookie { Name = ".AspNetCore.Culture", Value = $"c={language}|uic={language}", Url = baseUri }])
            .ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync(baseUri + Conversation).ConfigureAwait(true);
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid").ConfigureAwait(true);
        await page.Locator(".chatbot-approval-conversation-item fluent-button[data-chatbot-approval-evidence-freshness]")
            .PressAsync("Enter").ConfigureAwait(true);
        ILocator panel = page.Locator(Panel);
        await Assertions.Expect(panel).ToContainTextAsync("wait-for-propagation").ConfigureAwait(true);
        string markup = await panel.InnerHTMLAsync().ConfigureAwait(true);
        markup.ShouldNotContain(SuppliedLink);
        markup.ShouldNotContain(CorrectionId);
        return page;
    }

    private static FakeChatBotClient CreateClient(string associationId, bool? available, string? correctionId)
        => new()
        {
            ConfigurePendingApproval = item =>
            {
                item.AssociationId = associationId;
                item.ProjectId = "project-alpha";
            },
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = 3;
                status.MailboxAssociationContext = new()
                {
                    State = MailboxAssociationContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId,
                    NextSafeAction = MailboxAssociationContextNextAction.None,
                };
                status.Candidates = [];
                status.EvidenceRefs = [];
                status.OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
                status.CurrentProjectId = status.CorrectedProjectId = "project-alpha";
                status.PriorProjectId = "project-beta";
                status.SupersededByAssociationId = null;
                status.SupersedingCorrectionId = correctionId;
                status.SupersedingCorrectionLink = SuppliedLink;
                status.CorrectionPanelAvailable = available;
                status.LifecycleState = LifecycleState.Correcting;
                status.SafeNextAction = "wait-for-propagation";
                status.PropagationProgressNumerator = 0;
                status.PropagationProgressDenominator = 1;
                status.CorrectionProgress = new()
                {
                    SourceVersion = 3,
                    StartedAtUtc = status.DetectedAt,
                    Items =
                    [
                        new() { ItemId = new('a', 64), Kind = "association-routing", Owner = "ChatBot", SourceVersion = 2,
                            RequiredOutcome = "rebuild", State = "outstanding", Attempts = [] },
                    ],
                    Incidents = [],
                };
            },
        };
}
