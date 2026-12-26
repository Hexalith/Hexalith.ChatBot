using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Contracts.Identities;

using Microsoft.Playwright;

using Shouldly;

using Commands = Hexalith.ChatBot.Contracts.Commands;
using Generated = Hexalith.ChatBot.Client.Generated;
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Live Kestrel + Chromium + axe-core acceptance suite for Story 2.13 AC5/AC8/Note 1/Note 2 recovery status
/// and linked successor reprocessing on the real Blazor UI surfaces (English and French).
/// </summary>
public sealed class Story213RecoveryStatusBrowserE2ETests
{
    private const string PredecessorAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string ReservedSuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5F99";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5F88";
    private const string OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string SuccessorOperationId = "01ARZ3NDEKTSV4RRFFQ69G5F77";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string SubmitSelector = "[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button";

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess(string culture)
    {
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        string captureFingerprint = new('d', 64);
        string expectedSlot = AssociationDecisionSlot.ForRound(PredecessorAssociationId, 0);
        int reprocessSubmitted = 0;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                bool superseded = Volatile.Read(ref reprocessSubmitted) > 0;
                status.AssociationId = PredecessorAssociationId;
                status.IntakeId = IntakeId;
                status.SourceMailboxId = "mailbox-controlled-01";
                status.SourceConversationId = "conversation-01";
                status.LifecycleState = LifecycleState.Skipped;
                status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
                status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
                status.SourceVersion = 1;
                status.DecisionEnvelopeId = DecisionEnvelopeId;
                status.DecisionSlotId = expectedSlot;
                status.DecisionEvidenceFingerprint = captureFingerprint;
                status.SuccessorAssociationId = ReservedSuccessorId;
                status.SupersededByAssociationId = superseded ? ReservedSuccessorId : null;
                status.CanReprocess = !superseded;
                status.IsTerminal = true;
                status.FailureReasonCode = Generated.ChatBotMessageCode.Association_skipped;
                status.RetryCount = 0;
                status.MaxAttempts = 4;
                status.FailureClassification = Generated.RecoveryFailureClassificationState.Skipped;
                status.OperationalState = Generated.OperationalStatusIndicator.Terminal;
                status.RetryEligible = false;
                status.RetryProfileVersion = "retry-profile.v1";
                status.SafeNextAction = "linked-successor";
                status.PriorOutcome = new Generated.PriorCommandOutcome
                {
                    OperationId = OperationId,
                    CommandId = OperationId,
                    CorrelationId = CorrelationId,
                    LifecycleState = LifecycleState.Skipped,
                    ReasonCode = Generated.ChatBotMessageCode.Association_skipped,
                    RetryEligible = false,
                };
                status.Candidates.Clear();
                status.Exclusions.Clear();
                status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
                {
                    State = Generated.MailboxAssociationContextState.Current,
                    SourceVersion = 1,
                    CorrelationId = CorrelationId,
                    NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
                };
            },
            SubmissionObserved = (command, _, _) =>
            {
                Interlocked.Increment(ref reprocessSubmitted);
                submissions.Writer.TryWrite(command);
            },
        });

        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        await context.AddCookiesAsync([new Cookie { Name = ".AspNetCore.Culture", Value = $"c={culture}|uic={culture}", Url = fixture.BaseUri }]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        (await page.GotoAsync($"{fixture.BaseUri}/association-review/{PredecessorAssociationId}"))!.Ok.ShouldBeTrue();

        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("link[href='Hexalith.ChatBot.UI.styles.css']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", culture);

        ILocator recoveryCard = page.Locator("[data-chatbot-association-recovery='true']");
        await Assertions.Expect(recoveryCard).ToBeVisibleAsync();
        await Assertions.Expect(recoveryCard).ToContainTextAsync(culture == "fr" ? "Statut de reprise et d’échec" : "Recovery & failure status");
        await Assertions.Expect(recoveryCard).ToContainTextAsync("skipped");
        await Assertions.Expect(recoveryCard).ToContainTextAsync("terminal");
        await Assertions.Expect(recoveryCard).ToContainTextAsync("association_skipped");
        await Assertions.Expect(recoveryCard).ToContainTextAsync("retry-profile.v1");
        await Assertions.Expect(recoveryCard).ToContainTextAsync("linked-successor");
        await Assertions.Expect(recoveryCard).ToContainTextAsync(ReservedSuccessorId);
        await Assertions.Expect(recoveryCard).ToContainTextAsync(OperationId);

        string fullHtml = await page.ContentAsync();
        fullHtml.ShouldNotContain("System.InvalidOperationException");
        fullHtml.ShouldNotContain("secret-unauthorized-project");

        await AssertZeroAxeViolationsAsync(page, $"Skipped recovery surface ({culture})");

        // Trigger the linked ReprocessEmailAssociation workflow from the UI.
        ILocator reprocessButton = page.Locator("[data-chatbot-stable-id$='association-action-reprocess'] fluent-button");
        await Assertions.Expect(reprocessButton).ToBeVisibleAsync();
        await reprocessButton.ClickAsync();
        await page.Locator("#association-decision-reason input").FillAsync("policy-updated");
        await page.Locator(SubmitSelector).ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToBeVisibleAsync();

        // Post-submit refresh on the same SourceVersion=1 must advance out of AwaitingProjection and keep recovery card visible while removing reprocess!
        await Assertions.Expect(recoveryCard).ToBeVisibleAsync();
        await Assertions.Expect(recoveryCard).ToContainTextAsync(ReservedSuccessorId);
        await Assertions.Expect(reprocessButton).ToHaveCountAsync(0);

        submissions.Reader.TryRead(out Commands.IChatBotCommand? submitted).ShouldBeTrue();
        Commands.ReprocessEmailAssociation reprocess = submitted.ShouldBeOfType<Commands.ReprocessEmailAssociation>();
        reprocess.PredecessorAssociationId.ShouldBe(PredecessorAssociationId);
        reprocess.SuccessorAssociationId.ShouldBe(ReservedSuccessorId);
        reprocess.IntakeId.ShouldBe(IntakeId);
        reprocess.PredecessorDecisionEnvelopeId.ShouldBe(DecisionEnvelopeId);
        reprocess.DecisionSlotId.ShouldBe(expectedSlot);
        reprocess.CandidateEvidenceFingerprint.ShouldBe(captureFingerprint);
        reprocess.Reason.ShouldBe("policy-updated");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task RescoredOnResumeBannerAndReadOnlyOperationDetailShouldRenderSafely(string culture)
    {
        int submissions = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.AssociationId = PredecessorAssociationId;
                status.IntakeId = IntakeId;
                status.LifecycleState = LifecycleState.NeedsReview;
                status.SourceVersion = 3;
                status.PredecessorAssociationId = ReservedSuccessorId;
                status.RescoredOnResume = true;
                status.FailureClassification = Generated.RecoveryFailureClassificationState.Review;
                status.OperationalState = Generated.OperationalStatusIndicator.Ready;
                status.DecisionEvidenceFingerprint = new string('e', 64);
                status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
                {
                    State = Generated.MailboxAssociationContextState.Current,
                    SourceVersion = 3,
                    CorrelationId = CorrelationId,
                    NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
                };
            },
            OperationStatusRead = (id, _) => Task.FromResult(new Generated.OperationStatus
            {
                OperationId = id,
                CommandId = id,
                CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Failed,
                ExecutionState = Generated.CommandExecutionState.Failed,
                ProjectionState = Generated.CommandProjectionState.Projected,
                CanonicalRevision = 2,
                Origin = Generated.SurfaceOrigin.Worker,
                ReasonCode = Generated.ChatBotMessageCode.Retry_exhausted,
                TerminalReason = Generated.ChatBotMessageCode.Retry_exhausted,
                RetryCount = 8,
                MaxAttempts = 9,
                RetryEligible = false,
                SuccessorOperationId = SuccessorOperationId,
                RetryProfileVersion = "retry-profile.v1",
                FailureClassification = Generated.RecoveryFailureClassificationState.Failed,
                OperationalState = Generated.OperationalStatusIndicator.Terminal,
                IsTerminal = true,
                OwnerRole = "operations-admin",
                CompletionStatus = Generated.OperationCompletionStatus.Failed,
                AuditStatus = Generated.OperationAuditStatus.Committed,
                SafeNextActions = [Generated.ChatBotMessageNextAction.Escalate],
                AcceptedAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero),
                LastUpdatedAt = new DateTimeOffset(2026, 12, 20, 10, 5, 0, TimeSpan.Zero),
            }),
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });

        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        await context.AddCookiesAsync([new Cookie { Name = ".AspNetCore.Culture", Value = $"c={culture}|uic={culture}", Url = fixture.BaseUri }]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);

        // 1. Verify F5 rescored-on-resume notice on AssociationReview.
        (await page.GotoAsync($"{fixture.BaseUri}/association-review/{PredecessorAssociationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        ILocator rescoredBanner = page.Locator("[data-chatbot-stable-id$='association-rescored-banner']");
        await Assertions.Expect(rescoredBanner).ToBeVisibleAsync();
        await Assertions.Expect(rescoredBanner).ToContainTextAsync(
            culture == "fr" ? "Les candidats ont été réévalués" : "Candidates were rescored");
        await Assertions.Expect(page.Locator("[data-chatbot-association-recovery='true']")).ToContainTextAsync(ReservedSuccessorId);
        await AssertZeroAxeViolationsAsync(page, $"Rescored on resume ({culture})");

        // 2. Verify read-only GovernedOperationDetail renders Story 2.13 metadata without breaking Story 1.10 read-only invariants.
        (await page.GotoAsync($"{fixture.BaseUri}/governed-operations/{OperationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        ILocator detail = page.Locator("section[aria-labelledby='operation-detail-title']");
        await Assertions.Expect(detail).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(detail).ToContainTextAsync(SuccessorOperationId);
        await Assertions.Expect(detail).ToContainTextAsync("retry-profile.v1");
        await Assertions.Expect(detail).ToContainTextAsync("failed");
        await Assertions.Expect(detail).ToContainTextAsync("terminal");
        await Assertions.Expect(detail).ToContainTextAsync("operations-admin");
        await Assertions.Expect(page.Locator("#operation-detail-retry-unavailable")).ToBeVisibleAsync();
        (await page.EvaluateAsync<int>("() => document.querySelectorAll('.operation-detail input, .operation-detail button').length")).ShouldBe(0);
        Volatile.Read(ref submissions).ShouldBe(0);
        await AssertZeroAxeViolationsAsync(page, $"Operation detail recovery metadata ({culture})");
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
}
