using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Exercises the real participant component with a redacted quarantine posture.</summary>
public sealed class ParticipantContainmentBrowserTests
{
    [Theory]
    [InlineData(true, "Quarantined", "Recheck evidence and resume review")]
    [InlineData(false, "Unresolved", "Needs review")]
    public async Task ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty(
        bool quarantined, string status, string nextAction)
    {
        const string unverifiedParty = "unverified-party-not-for-review";
        LiveChatBotUiHost host = new(createClient: () => new FakeChatBotClient
        {
            ConfigurePendingApproval = item =>
            {
                item.Kind = ProjectConversationItemKind.Participant;
                item.ActorKind = ProjectConversationActorKind.UnresolvedParticipant;
                item.ActorLabel = string.Empty;
                item.ParticipantDisplayKind = ProjectConversationParticipantDisplayKind.UnresolvedParticipant;
                item.ParticipantStatus = quarantined ? ParticipantResolutionStatus.Quarantined : ParticipantResolutionStatus.Unresolved;
                item.ParticipantBlockedReason = quarantined
                    ? ParticipantResolutionBlockedReason.AmbiguousMatch : ParticipantResolutionBlockedReason.DirectoryDegraded;
                item.ParticipantAllowedReviewActions = quarantined ? [ParticipantReviewAction.Resume] : [ParticipantReviewAction.Link];
                item.SafeNextAction = quarantined ? "recheck-participant-evidence" : "review-participant-evidence";
                item.ParticipantResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
                item.SourceParticipantId = new string('A', 64);
                item.PartyId = unverifiedParty;
            },
        });
        await using var lifetime = host.ConfigureAwait(true);
        _ = host.Server;
        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
        IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            ExecutablePath = RealRenderFixture.ResolveChromeExecutable(),
            Args = ["--no-sandbox", "--disable-dev-shm-usage"],
        }).ConfigureAwait(true);
        await using var browserLifetime = browser.ConfigureAwait(true);
        IPage page = await browser.NewPageAsync().ConfigureAwait(true);
        _ = await page.GotoAsync(host.BaseUri + "/projects/project-alpha/conversation").ConfigureAwait(true);

        ILocator card = page.Locator(".chatbot-participant-conversation-item").First;
        await Assertions.Expect(card).ToContainTextAsync(status).ConfigureAwait(true);
        await Assertions.Expect(card).ToContainTextAsync(nextAction).ConfigureAwait(true);
        if (!quarantined) { await Assertions.Expect(card).ToContainTextAsync("Directory degraded").ConfigureAwait(true); }
        await Assertions.Expect(card).Not.ToContainTextAsync(unverifiedParty).ConfigureAwait(true);
        await Assertions.Expect(card).Not.ToContainTextAsync("Create pending participant").ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");
    }
}
