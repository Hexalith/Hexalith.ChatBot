using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Contracts.Identities;

using Microsoft.Playwright;

using Shouldly;

using ChatBotSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;
using Commands = Hexalith.ChatBot.Contracts.Commands;
using Generated = Hexalith.ChatBot.Client.Generated;
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Live Kestrel + Chromium + axe-core acceptance suite for Story 2.8 association decision recording
/// on the real S2 Association Review surface (<c>/association-review/{AssociationId}</c>).
/// </summary>
public sealed class AssociationDecisionRecordingE2ETests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string TerminalAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string ProjectAlpha = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
    private const string ProjectBeta = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
    private const string EvidenceFingerprintAlpha = "a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2";
    private const string EvidenceFingerprintBeta = "b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3";
    private const string ChooseCandidateSelector = "[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button";
    private const string RejectAllSelector = "[data-chatbot-stable-id$='association-action-reject-all'] fluent-button";
    private const string DeferSelector = "[data-chatbot-stable-id$='association-action-defer'] fluent-button";
    private const string ConfirmSubmitSelector = "[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button";
    private const string NoteSelector = "fluent-textarea[id$='association-decision-note'] textarea";

    /// <summary>
    /// Verifies that confirming an authorized candidate on the live Blazor S2 surface submits a metadata-only
    /// <see cref="Commands.AssociateEmailToProject"/> command with <see cref="ChatBotSurfaceOrigin.Ui"/> and
    /// re-queries <c>GetAssociationRoutingStatusAsync</c> after acceptance.
    /// </summary>
    [Fact]
    public async Task AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus()
    {
        Channel<(Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin)> submissions =
            Channel.CreateUnbounded<(Commands.IChatBotCommand, ChatBotSurfaceOrigin)>();
        int readCount = 0;
        int confirmed = 0;
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            SubmitTaskIdOverride = "01ARZ3NDEKTSV4RRFFQ69G5FTK",
            ConfigureAssociationRead = status =>
            {
                Interlocked.Increment(ref readCount);
                ConfigureTwoCandidates(status, Volatile.Read(ref confirmed) > 0, observedAt);
            },
            SubmissionObserved = (command, _, origin) =>
            {
                Interlocked.Increment(ref confirmed);
                submissions.Writer.TryWrite((command, origin));
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");

        ILocator radio0 = page.Locator("#association-candidate-radio-0");
        await Assertions.Expect(radio0).ToBeVisibleAsync();
        await radio0.ClickAsync();
        await Assertions.Expect(radio0).ToHaveAttributeAsync("aria-checked", "true");

        ILocator note = page.Locator(NoteSelector);
        await note.FillAsync("Reviewed against metadata-only evidence.");

        ILocator chooseCandidate = page.Locator(ChooseCandidateSelector);
        await Assertions.Expect(chooseCandidate).ToHaveAttributeAsync("aria-disabled", "false");
        await chooseCandidate.ClickAsync();

        ILocator confirmSubmit = page.Locator(ConfirmSubmitSelector);
        await Assertions.Expect(confirmSubmit).ToBeVisibleAsync();
        await confirmSubmit.ClickAsync();

        ILocator acceptedBanner = page.Locator("#association-review-accepted");
        await Assertions.Expect(acceptedBanner).ToBeVisibleAsync();
        await Assertions.Expect(acceptedBanner).ToContainTextAsync("01ARZ3NDEKTSV4RRFFQ69G5FCM");
        await Assertions.Expect(acceptedBanner).ToContainTextAsync(CorrelationId);
        await Assertions.Expect(acceptedBanner).ToContainTextAsync("01ARZ3NDEKTSV4RRFFQ69G5FTK");
        await Assertions.Expect(acceptedBanner).ToContainTextAsync("Proposed");

        submissions.Reader.TryRead(out (Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin) submitted).ShouldBeTrue();
        submitted.Origin.ShouldBe(ChatBotSurfaceOrigin.Ui);
        Commands.AssociateEmailToProject command = submitted.Command.ShouldBeOfType<Commands.AssociateEmailToProject>();
        command.AssociationId.ShouldBe(AssociationId);
        command.IntakeId.ShouldBe(IntakeId);
        command.ProjectId.ShouldBe(ProjectAlpha);
        command.DecisionNote.ShouldBe("Reviewed against metadata-only evidence.");
        command.CandidateEvidenceFingerprint.ShouldBe(EvidenceFingerprintAlpha);
        command.SourceVersion.ShouldBe(9);
        command.ExpectedRevision.ShouldBe(9);
        command.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 9));

        Volatile.Read(ref readCount).ShouldBeGreaterThanOrEqualTo(2);
        await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Associated");

        string bodyText = await page.Locator("body").InnerTextAsync();
        bodyText.ShouldContain("mailbox:intake:subject");
        AssertMetadataOnly(bodyText);
        await AssertZeroAxeViolationsAsync(page, "AssociationDecision happy path");
    }

    /// <summary>
    /// Verifies that fail-closed states (expired evidence, unavailable audit, and terminal decided items) disable
    /// durable mutation controls with focusable explanations, block command submission, and suppress restricted
    /// evidence from both rendered text and DOM markup.
    /// </summary>
    [Fact]
    public async Task AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence()
    {
        int submissionCount = 0;
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                if (string.Equals(status.AssociationId, TerminalAssociationId, StringComparison.Ordinal))
                {
                    ConfigureTerminalDecided(status, observedAt);
                    return;
                }

                ConfigureFailClosedExpiredAuditUnavailable(status, observedAt);
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissionCount),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, "en");

        // Restricted/redacted evidence and unauthorized exclusions must never appear in DOM or text.
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-state='Redacted']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-evidence-state='Unauthorized']")).ToHaveCountAsync(0);

        ILocator chooseCandidate = page.Locator(ChooseCandidateSelector);
        ILocator rejectAll = page.Locator(RejectAllSelector);
        ILocator defer = page.Locator(DeferSelector);

        await Assertions.Expect(chooseCandidate).ToHaveAttributeAsync("aria-disabled", "true");
        await Assertions.Expect(rejectAll).ToHaveAttributeAsync("aria-disabled", "true");
        await Assertions.Expect(defer).ToHaveAttributeAsync("aria-disabled", "true");

        ILocator chooseReason = page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] .chatbot-governed-action__reason");
        await Assertions.Expect(chooseReason).ToHaveAttributeAsync("tabindex", "0");
        await Assertions.Expect(chooseReason).ToBeVisibleAsync();

        // Attempting the disabled confirm action focuses the linked validation summary and emits zero writes.
        await chooseCandidate.ClickAsync(new() { Force = true });
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
        Volatile.Read(ref submissionCount).ShouldBe(0);

        string failClosedHtml = await page.ContentAsync();
        failClosedHtml.ShouldNotContain("suppressed-unauthorized-project");
        failClosedHtml.ShouldNotContain("fp-restricted-canary");
        string failClosedBody = await page.Locator("body").InnerTextAsync();
        AssertMetadataOnly(failClosedBody);
        failClosedBody.ShouldNotContain("NullReferenceException");
        failClosedBody.ShouldNotContain("System.InvalidOperationException");
        await AssertZeroAxeViolationsAsync(page, "AssociationDecision fail-closed expired/audit-unavailable");

        // Navigating to a terminal already-decided association hides all mutation buttons and emits zero writes.
        (await page.GotoAsync($"{fixture.BaseUri}/association-review/{TerminalAssociationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Rejected");
        await Assertions.Expect(chooseCandidate).ToHaveCountAsync(0);
        await Assertions.Expect(rejectAll).ToHaveCountAsync(0);
        await Assertions.Expect(defer).ToHaveCountAsync(0);
        Volatile.Read(ref submissionCount).ShouldBe(0);
        await AssertZeroAxeViolationsAsync(page, "AssociationDecision terminal rejected");
    }

    /// <summary>
    /// Verifies the live S2 association decision surface stays usable, reachable, and free of horizontal overflow
    /// across desktop, tablet, and phone viewports in English and French as well as forced-colors mode.
    /// </summary>
    [Theory]
    [InlineData(1440, 900, "en-US", "en", ForcedColors.None)]
    [InlineData(1024, 768, "en-US", "en", ForcedColors.None)]
    [InlineData(390, 844, "en-US", "en", ForcedColors.None)]
    [InlineData(1440, 900, "fr-FR", "fr", ForcedColors.None)]
    [InlineData(390, 844, "fr-FR", "fr", ForcedColors.None)]
    [InlineData(1440, 900, "en-US", "en", ForcedColors.Active)]
    public async Task AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors(
        int width,
        int height,
        string locale,
        string culture,
        ForcedColors forcedColors)
    {
        DateTimeOffset observedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status => ConfigureTwoCandidates(status, confirmed: false, observedAt),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            Locale = locale,
            ForcedColors = forcedColors,
            ReducedMotion = ReducedMotion.Reduce,
        });
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId, culture);

        ILocator candidate = page.Locator("#association-candidate-radio-0");
        await Assertions.Expect(candidate).ToBeVisibleAsync();

        foreach (string selector in new[] { ChooseCandidateSelector, RejectAllSelector, DeferSelector })
        {
            ILocator button = page.Locator(selector);
            await Assertions.Expect(button).ToBeVisibleAsync();
            LocatorBoundingBoxResult? box = await button.BoundingBoxAsync();
            box.ShouldNotBeNull();
            box.Height.ShouldBeGreaterThanOrEqualTo(24f, $"{selector} at {width}x{height} {locale}");
        }

        int scrollWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        scrollWidth.ShouldBeLessThanOrEqualTo(width + 1, $"horizontal overflow at {width}x{height} {locale}");

        string bodyText = await page.Locator("body").InnerTextAsync();
        AssertMetadataOnly(bodyText);
    }

    private static async Task<IPage> OpenReviewAsync(
        IBrowserContext context,
        string baseUri,
        string associationId,
        string culture)
    {
        await context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = $"c={culture}|uic={culture}",
                Url = baseUri,
            },
        ]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        (await page.GotoAsync($"{baseUri}/association-review/{associationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("link[href='Hexalith.ChatBot.UI.styles.css']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", culture);
        await Assertions.Expect(page.Locator(".chatbot-association-review__body")).ToHaveAttributeAsync("aria-busy", "false");
        return page;
    }

    private static void ConfigureTwoCandidates(
        Generated.AssociationRoutingStatus status,
        bool confirmed,
        DateTimeOffset observedAt)
    {
        Generated.AssociationEvidenceReference alphaEvidence = new()
        {
            EvidenceReference = "mailbox:intake:subject",
            EvidenceFingerprint = EvidenceFingerprintAlpha,
            EvidenceKind = "ExplicitProjectIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = observedAt,
        };
        Generated.AssociationEvidenceReference betaEvidence = new()
        {
            EvidenceReference = "mailbox:thread:participants",
            EvidenceFingerprint = EvidenceFingerprintBeta,
            EvidenceKind = "ConversationThread",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = observedAt,
        };

        status.AssociationId = AssociationId;
        status.IntakeId = IntakeId;
        status.CorrelationId = CorrelationId;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-thread-root-01";
        status.SourceThreadId = "thread-segment-99";
        status.LifecycleState = confirmed ? LifecycleState.Associated : LifecycleState.NeedsReview;
        status.Outcome = confirmed
            ? Generated.AssociationScoringOutcome.AutoAssociated
            : Generated.AssociationScoringOutcome.CandidatesGenerated;
        status.ThresholdBand = confirmed
            ? Generated.AssociationThresholdBand.Auto
            : Generated.AssociationThresholdBand.Ambiguous;
        status.ConfidenceScore = 0.91;
        status.SourceVersion = confirmed ? 10 : 9;
        status.CurrentProjectId = confirmed ? ProjectAlpha : null;
        status.DecisionEvidenceFingerprint = EvidenceFingerprintAlpha;
        status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = status.SourceVersion,
            CorrelationId = CorrelationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
        status.Candidates =
        [
            new Generated.AssociationCandidate
            {
                ProjectId = ProjectAlpha,
                DisplayName = "Project Alpha",
                ConfidenceScore = 0.91,
                Rank = 1,
                ReasonCodes = [Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                EvidenceRefs = [alphaEvidence],
                ConfidenceInputs = [],
                RequiredEvidenceComplete = true,
            },
            new Generated.AssociationCandidate
            {
                ProjectId = ProjectBeta,
                DisplayName = "Project Beta",
                ConfidenceScore = 0.64,
                Rank = 2,
                ReasonCodes = [Generated.AssociationReasonCode.ConversationThreadMatched],
                EvidenceRefs = [betaEvidence],
                ConfidenceInputs = [],
                RequiredEvidenceComplete = true,
            },
        ];
        status.EvidenceRefs = [alphaEvidence, betaEvidence];
        status.Exclusions = [];
        status.DisabledActionReasonCodes = [];
    }

    private static void ConfigureFailClosedExpiredAuditUnavailable(
        Generated.AssociationRoutingStatus status,
        DateTimeOffset observedAt)
    {
        Generated.AssociationEvidenceReference expiredEvidence = new()
        {
            EvidenceReference = "mailbox:intake:subject",
            EvidenceFingerprint = EvidenceFingerprintAlpha,
            EvidenceKind = "ExplicitProjectIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Expired,
            ObservedAt = observedAt.AddHours(-2),
        };
        Generated.AssociationEvidenceReference restrictedEvidence = new()
        {
            EvidenceReference = "suppressed-unauthorized-project",
            EvidenceFingerprint = "fp-restricted-canary",
            EvidenceKind = "RestrictedEvidence",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Redacted,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Redacted,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Unavailable,
            ObservedAt = observedAt,
        };

        status.AssociationId = AssociationId;
        status.IntakeId = IntakeId;
        status.CorrelationId = CorrelationId;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-thread-root-01";
        status.LifecycleState = LifecycleState.NeedsReview;
        status.Outcome = Generated.AssociationScoringOutcome.CandidatesGenerated;
        status.ThresholdBand = Generated.AssociationThresholdBand.Ambiguous;
        status.ConfidenceScore = 0.64;
        status.SourceVersion = 9;
        status.DecisionEvidenceFingerprint = EvidenceFingerprintAlpha;
        status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = 9,
            CorrelationId = CorrelationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
        status.Candidates =
        [
            new Generated.AssociationCandidate
            {
                ProjectId = ProjectAlpha,
                DisplayName = "Project Alpha",
                ConfidenceScore = 0.64,
                Rank = 1,
                ReasonCodes = [Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                EvidenceRefs = [expiredEvidence],
                ConfidenceInputs = [],
                RequiredEvidenceComplete = true,
            },
        ];
        status.EvidenceRefs = [expiredEvidence, restrictedEvidence];
        status.DisabledActionReasonCodes = ["evidence-expired", "audit-unavailable", "not-authorized"];
    }

    private static void ConfigureTerminalDecided(
        Generated.AssociationRoutingStatus status,
        DateTimeOffset observedAt)
    {
        status.AssociationId = TerminalAssociationId;
        status.IntakeId = IntakeId;
        status.CorrelationId = CorrelationId;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-thread-root-01";
        status.LifecycleState = LifecycleState.Rejected;
        status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
        status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
        status.SourceVersion = 10;
        status.IsTerminal = true;
        status.DetectedAt = observedAt;
        status.Candidates = [];
        status.EvidenceRefs = [];
        status.Exclusions = [];
        status.DisabledActionReasonCodes = ["already-decided"];
        status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = 10,
            CorrelationId = CorrelationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
    }

    private static void AssertMetadataOnly(string text)
    {
        foreach (string forbidden in new[]
        {
            "customer@example.com",
            "From:",
            "To:",
            "Authorization:",
            "Bearer ",
            "token=",
            "secret",
            "rawBody",
            "bodyPreview",
            "internetMessageHeaders",
            "/home/administrator",
            "C:\\",
        })
        {
            text.ShouldNotContain(forbidden, Case.Insensitive);
        }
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
#pragma warning restore CA2007
