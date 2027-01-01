using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Story 3.6 real-browser Kestrel + Chromium + axe-core acceptance tests covering AC4, AC5, AC6, and AC7
/// across English and French locales, keyboard focus return, screen-reader landmarks/announcements,
/// forced-colors, reduced-motion, and 320px responsive reflow.
/// </summary>
public sealed class Story36TaskIntentLiveBrowserE2ETests
{
    private const string ProjectAlpha = "project-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 12, 31, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "Informational", "Request information", "Request action", "Request decision", "Read-only intent evidence review opened", "Intent evidence review closed.")]
    [InlineData("fr", "Informatif", "Demander des informations", "Demander une action", "Demander une décision", "Revue des preuves d’intention en lecture seule ouverte", "Revue des preuves d’intention fermée.")]
    public async Task ClassifiedEntriesShouldDistinguishCategoriesAndOpenReadOnlyEvidenceReviewWithFocusReturn(
        string language,
        string expectedInfo,
        string expectedReqInfo,
        string expectedReqAction,
        string expectedReqDecision,
        string expectedOpenAnnouncement,
        string expectedCloseAnnouncement)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, size, _) => Task.FromResult(BuildClassifiedConversation(projectId, size)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        (IPage page, List<string> errors) = await OpenConversationAsync(context, fixture.BaseUri, language, 1280, 900);

        ILocator infoBadge = page.Locator("article[data-chatbot-conversation-item-id='email-info'] .chatbot-conversation-classification");
        ILocator reqInfoBadge = page.Locator("article[data-chatbot-conversation-item-id='email-req-info'] .chatbot-conversation-classification");
        ILocator reqActionBadge = page.Locator("article[data-chatbot-conversation-item-id='email-req-action'] .chatbot-conversation-classification");
        ILocator reqDecisionBadge = page.Locator("article[data-chatbot-conversation-item-id='email-req-decision'] .chatbot-conversation-classification");

        await Assertions.Expect(infoBadge).ToContainTextAsync(expectedInfo);
        await Assertions.Expect(reqInfoBadge).ToContainTextAsync(expectedReqInfo);
        await Assertions.Expect(reqActionBadge).ToContainTextAsync(expectedReqAction);
        await Assertions.Expect(reqDecisionBadge).ToContainTextAsync(expectedReqDecision);

        // AC4: badges must never label any entry low-risk, approved, executable, or completed (EN & FR).
        string decisionBadgeText = await reqDecisionBadge.InnerTextAsync();
        decisionBadgeText.ShouldNotContain("low-risk", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("approved", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("executable", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("completed", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("faible risque", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("approuvé", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("exécutable", Case.Insensitive);
        decisionBadgeText.ShouldNotContain("terminé", Case.Insensitive);

        // AC5: activate read-only evidence review via keyboard Enter and verify focus + highlighted excerpt + no proposal controls.
        ILocator trigger = reqDecisionBadge.Locator("[data-chatbot-intent-review-trigger='true']");
        await Assertions.Expect(trigger).ToBeVisibleAsync();
        string triggerId = (await trigger.GetAttributeAsync("id")).ShouldNotBeNull();
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("false");

        await trigger.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        ILocator panel = page.Locator("[data-chatbot-intent-evidence-panel='read-only']");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("true");
        (await trigger.GetAttributeAsync("aria-controls")).ShouldBe("chatbot-intent-evidence-panel-email-req-decision");

        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            "chatbot-intent-evidence-panel-email-req-decision-title");

        await Assertions.Expect(panel.Locator("[data-chatbot-intent-full-source='permitted']")).ToContainTextAsync("Please approve the Q3 budget revision before Friday.");
        await Assertions.Expect(panel.Locator("mark[data-chatbot-intent-highlight='true']")).ToHaveTextAsync("Please approve");
        await Assertions.Expect(panel).ToContainTextAsync("chatbot.task-intent-detector.m0.v1");
        await Assertions.Expect(panel.Locator("[data-chatbot-intent-readonly-notice='true']")).ToBeVisibleAsync();
        await Assertions.Expect(panel.Locator("fluent-button")).ToHaveCountAsync(1); // Only the Close button exists (strictly read-only).
        LocatorBoundingBoxResult? closeBox = await panel.Locator("[data-chatbot-intent-evidence-close='true']").BoundingBoxAsync();
        closeBox.ShouldNotBeNull();
        closeBox!.Width.ShouldBeGreaterThanOrEqualTo(24f);
        closeBox.Height.ShouldBeGreaterThanOrEqualTo(24f);

        ILocator announcement = page.Locator("[data-chatbot-intent-review-announcement='true']");
        await Assertions.Expect(announcement).ToContainTextAsync(expectedOpenAnnouncement);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.6 classified evidence review ({language})");

        // Re-activating the expanded trigger toggles the panel closed and restores focus.
        await trigger.ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("false");
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            triggerId);

        // Re-open via keyboard Enter, wait for panel focus, then Escape closes panel and returns focus.
        await trigger.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            "chatbot-intent-evidence-panel-email-req-decision-title");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(announcement).ToContainTextAsync(expectedCloseAnnouncement);
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            triggerId);
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("false");
        errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("en", "Low confidence — manual review", "AI provider unavailable — manual review", "Why this project")]
    [InlineData("fr", "Confiance faible — revue manuelle", "Fournisseur IA indisponible — revue manuelle", "Pourquoi ce projet")]
    public async Task ErrorAndIndeterminateStatesShouldFailSafeRedactRestrictedTextAndPreserveNonAiWorkflows(
        string language,
        string expectedLowConfidence,
        string expectedProviderUnavailable,
        string expectedWhyTitle)
    {
        const string restrictedCanary = "RESTRICTED-BROWSER-CANARY-7714";
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, size, _) => Task.FromResult(BuildErrorStatesConversation(projectId, size, restrictedCanary)),
            ProjectAssociationExplanationRead = (_, associationId, _) => Task.FromResult(BuildAssociationExplanation(associationId)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        (IPage page, List<string> errors) = await OpenConversationAsync(context, fixture.BaseUri, language, 1280, 900);

        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-low'] .chatbot-conversation-classification"))
            .ToContainTextAsync(expectedLowConfidence);
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-provider'] .chatbot-conversation-classification"))
            .ToContainTextAsync(expectedProviderUnavailable);
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-conflict'] [data-chatbot-classification-state='conflicting-evidence']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-mismatch'] [data-chatbot-classification-state='source-version-mismatch']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-malformed'] [data-chatbot-classification-state='malformed-offsets']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-failure'] [data-chatbot-classification-state='detector-failure']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='email-redacted'] [data-chatbot-classification-state='redacted']")).ToBeVisibleAsync();

        // Open review on redacted item and confirm zero restricted canary text appears anywhere in DOM/ARIA.
        await page.Locator("article[data-chatbot-conversation-item-id='email-redacted'] [data-chatbot-intent-review-trigger='true']").ClickAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-intent-source-redacted='true']")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            "chatbot-intent-evidence-panel-email-redacted-title");
        (await page.ContentAsync()).ShouldNotContain(restrictedCanary);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("[data-chatbot-intent-evidence-panel='read-only']")).ToHaveCountAsync(0);

        // AC6: non-AI association review ("Why this project") remains fully operational while AI provider is unavailable.
        await page.Locator("article[data-chatbot-conversation-item-id='email-provider'] fluent-button[id^='why-trigger-']").First.ClickAsync();
        ILocator whyPanel = page.Locator(".chatbot-why-project-panel");
        await Assertions.Expect(whyPanel).ToBeVisibleAsync();
        await Assertions.Expect(whyPanel).ToContainTextAsync(expectedWhyTitle);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.6 error/indeterminate states ({language})");
        errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public async Task IntentBadgeAndReadOnlyEvidenceReviewShouldPassForcedColorsReducedMotionAnd320pxReflow(string language)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, size, _) => Task.FromResult(BuildClassifiedConversation(projectId, size)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        (IPage page, List<string> errors) = await OpenConversationAsync(context, fixture.BaseUri, language, 320, 844);

        await page.Locator("article[data-chatbot-conversation-item-id='email-req-decision'] [data-chatbot-intent-review-trigger='true']").ClickAsync();
        ILocator panel = page.Locator("[data-chatbot-intent-evidence-panel='read-only']");
        await Assertions.Expect(panel).ToBeVisibleAsync();

        // Dark color scheme contrast & >= 24x24px close-target check at 320px width.
        await page.EmulateMediaAsync(new PageEmulateMediaOptions
        {
            ColorScheme = ColorScheme.Dark,
        });
        LocatorBoundingBoxResult? closeBox = await panel.Locator("[data-chatbot-intent-evidence-close='true']").BoundingBoxAsync();
        closeBox.ShouldNotBeNull();
        closeBox!.Width.ShouldBeGreaterThanOrEqualTo(24f);
        closeBox.Height.ShouldBeGreaterThanOrEqualTo(24f);
        await AssertZeroAxeViolationsAsync(page, $"Story 3.6 dark mode/320px ({language})");

        await page.EmulateMediaAsync(new PageEmulateMediaOptions
        {
            ColorScheme = ColorScheme.Light,
            ForcedColors = ForcedColors.Active,
            ReducedMotion = ReducedMotion.Reduce,
        });

        string animationName = await panel.EvaluateAsync<string>("el => getComputedStyle(el).animationName");
        animationName.ShouldBe("none");

        ILocator highlight = panel.Locator("mark[data-chatbot-intent-highlight='true']");
        await Assertions.Expect(highlight).ToBeVisibleAsync();

        bool hasOverflow = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1");
        hasOverflow.ShouldBeFalse($"320px viewport must not overflow horizontally in {language}.");

        await AssertZeroAxeViolationsAsync(page, $"Story 3.6 forced-colors/reduced-motion/320px ({language})");
        errors.ShouldBeEmpty();
    }

    private static async Task<(IPage Page, List<string> Errors)> OpenConversationAsync(
        IBrowserContext context,
        string baseUri,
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
        await page.SetViewportSizeAsync(width, height);
        List<string> errors = [];
        page.PageError += (_, error) => errors.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors.Add($"{message.Location} {message.Text}");
            }
        };

        await page.GotoAsync(
            new Uri(new Uri(baseUri), $"/projects/{ProjectAlpha}/conversation").ToString(),
            new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
        await Assertions.Expect(page.Locator(".chatbot-conversation-stream article").First).ToBeVisibleAsync();
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display")).ShouldBe("grid");
        return (page, errors);
    }

    private static async Task AssertZeroAxeViolationsAsync(IPage page, string scenario)
    {
        AxeResult axe = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] },
        });
        axe.Violations.ShouldBeEmpty($"{scenario}: {string.Join(", ", axe.Violations.Select(v => v.Id + " " + v.Help))}");
    }

    private static ProjectConversationResponse BuildClassifiedConversation(string projectId, int pageSize)
    {
        const string decisionBody = "Team update: Please approve the Q3 budget revision before Friday.";
        int start = decisionBody.IndexOf("Please approve", StringComparison.Ordinal);
        return new ProjectConversationResponse
        {
            ProjectId = projectId,
            ProjectDisplayName = "Project Alpha",
            TenantContext = "tenant-alpha",
            Status = ProjectConversationReadStatus.Current,
            ConversationState = LifecycleState.Associated,
            CorrelationId = CorrelationId,
            SafeNextAction = "none",
            Page = new ProjectConversationCursorPage { PageSize = pageSize },
            Items =
            [
                EmailRow(projectId, "email-info", 1, "FYI: sprint notes are filed.", TaskIntentCategory.Informational, ProjectConversationClassificationKind.Informational, 0.86, 0, 3, "FYI", "intent_guidance_informational_only"),
                EmailRow(projectId, "email-req-info", 2, "Could you share the milestone schedule?", TaskIntentCategory.RequestInformation, ProjectConversationClassificationKind.Actionable, 0.84, 0, 15, "Could you share", "intent_guidance_actionable_governed_review"),
                EmailRow(projectId, "email-req-action", 3, "Please update the delivery tracker.", TaskIntentCategory.RequestAction, ProjectConversationClassificationKind.Actionable, 0.85, 0, 13, "Please update", "intent_guidance_actionable_governed_review"),
                EmailRow(projectId, "email-req-decision", 4, decisionBody, TaskIntentCategory.RequestDecision, ProjectConversationClassificationKind.Actionable, 0.89, start, start + "Please approve".Length, "Please approve", "intent_guidance_actionable_governed_review"),
            ],
        };
    }

    private static ProjectConversationResponse BuildErrorStatesConversation(string projectId, int pageSize, string restrictedCanary)
        => new()
        {
            ProjectId = projectId,
            ProjectDisplayName = "Project Alpha",
            TenantContext = "tenant-alpha",
            Status = ProjectConversationReadStatus.Current,
            ConversationState = LifecycleState.Associated,
            CorrelationId = CorrelationId,
            SafeNextAction = "none",
            Page = new ProjectConversationCursorPage { PageSize = pageSize },
            Items =
            [
                ErrorEmailRow(projectId, "email-low", 1, TaskIntentEvaluationState.LowConfidence, 0.45, "intent_guidance_indeterminate_manual_review", EmailSourceContentState.Available, "Maybe check this later?"),
                ErrorEmailRow(projectId, "email-conflict", 2, TaskIntentEvaluationState.ConflictingEvidence, 0.55, "intent_guidance_indeterminate_manual_review", EmailSourceContentState.Available, "Please approve and please update."),
                ErrorEmailRow(projectId, "email-mismatch", 3, TaskIntentEvaluationState.SourceVersionMismatch, 0.0, "intent_guidance_refresh_and_inspect_source", EmailSourceContentState.Available, "Updated message body."),
                ErrorEmailRow(projectId, "email-malformed", 4, TaskIntentEvaluationState.MalformedOffsets, 0.0, "intent_guidance_refresh_and_inspect_source", EmailSourceContentState.Available, "Message body."),
                ErrorEmailRow(projectId, "email-failure", 5, TaskIntentEvaluationState.DetectorFailure, 0.0, "intent_guidance_manual_review_detector_unavailable", EmailSourceContentState.Available, "Detector failure item."),
                ErrorEmailRow(projectId, "email-provider", 6, TaskIntentEvaluationState.ProviderUnavailable, 0.0, "intent_guidance_manual_review_detector_unavailable", EmailSourceContentState.Available, "Informational email while provider is unavailable."),
                ErrorEmailRow(projectId, "email-redacted", 7, TaskIntentEvaluationState.Redacted, 0.0, "intent_guidance_redacted_restricted", EmailSourceContentState.Redacted, $"Please approve {restrictedCanary} immediately.", redacted: true, restrictedCanary: restrictedCanary),
            ],
        };

    private static ProjectConversationItem EmailRow(
        string projectId,
        string itemId,
        long version,
        string body,
        TaskIntentCategory category,
        ProjectConversationClassificationKind kind,
        double confidence,
        int start,
        int end,
        string excerpt,
        string guidance)
        => new()
        {
            ItemId = itemId,
            Kind = ProjectConversationItemKind.EmailDerived,
            ActorKind = ProjectConversationActorKind.Mailbox,
            ActorLabel = "Alice Example",
            ProjectId = projectId,
            AssociationId = AssociationId,
            SourceMailboxId = "mailbox-alpha",
            SourceConversationId = "conversation-alpha",
            OccurredAt = BaseTimeUtc.AddMinutes(-version),
            LifecycleState = LifecycleState.Associated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.94,
            CorrelationId = CorrelationId,
            SourceVersion = version,
            SourceEmailVersion = version,
            SourceContentState = EmailSourceContentState.Available,
            EmailSubjectContext = $"Subject {itemId}",
            EmailBodyContext = body,
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationItemRedactionState.Metadata_only,
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            Classification = new ProjectConversationItemClassification
            {
                Kind = kind,
                KernelVersion = "chatbot.task-intent-detector.m0.v1",
                ConfidenceScore = confidence,
                MessageCode = "task_intent_classified",
                SourceEvidenceIds = [$"intent:offset:{itemId}"],
                RedactionState = ProjectConversationItemClassificationRedactionState.Metadata_only,
                IntentCategory = category,
                EvaluationState = TaskIntentEvaluationState.Classified,
                DetectorVersion = "chatbot.task-intent-detector.m0.v1",
                DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
                EvaluatedAtUtc = BaseTimeUtc,
                SourceMessageId = $"msg-{itemId}",
                SourceMessageVersion = version,
                EvidenceVersion = version,
                SourceProvenance = "m365-mailbox-intake",
                RetentionClass = "collaboration_input",
                CorrelationId = CorrelationId,
                EvidenceOffsets =
                [
                    new ProjectConversationIntentEvidence
                    {
                        EvidenceReference = $"intent:offset:{itemId}",
                        StartOffset = start,
                        EndOffset = end,
                        RedactionState = ProjectConversationIntentEvidenceRedactionState.Permitted,
                        Excerpt = excerpt,
                    },
                ],
                SafeGuidanceCode = guidance,
            },
        };

    private static ProjectConversationItem ErrorEmailRow(
        string projectId,
        string itemId,
        long version,
        TaskIntentEvaluationState state,
        double confidence,
        string guidance,
        EmailSourceContentState contentState,
        string? body,
        bool redacted = false,
        string? restrictedCanary = null)
        => new()
        {
            ItemId = itemId,
            Kind = ProjectConversationItemKind.EmailDerived,
            ActorKind = ProjectConversationActorKind.Mailbox,
            ActorLabel = "Mailbox event",
            ProjectId = projectId,
            AssociationId = AssociationId,
            SourceMailboxId = "mailbox-alpha",
            SourceConversationId = "conversation-alpha",
            OccurredAt = BaseTimeUtc.AddMinutes(-version),
            LifecycleState = LifecycleState.Associated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.94,
            CorrelationId = CorrelationId,
            SourceVersion = version,
            SourceEmailVersion = version,
            SourceContentState = contentState,
            EmailSubjectContext = redacted && restrictedCanary is not null
                ? $"Restricted {restrictedCanary}"
                : redacted
                    ? null
                    : $"Subject {itemId}",
            EmailBodyContext = redacted && restrictedCanary is not null
                ? body
                : redacted
                    ? null
                    : body,
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = redacted ? ProjectConversationItemRedactionState.Redacted : ProjectConversationItemRedactionState.Metadata_only,
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            Classification = new ProjectConversationItemClassification
            {
                Kind = ProjectConversationClassificationKind.Informational,
                KernelVersion = "chatbot.task-intent-detector.m0.v1",
                ConfidenceScore = confidence,
                MessageCode = $"task_intent_{state}",
                SourceEvidenceIds = redacted && restrictedCanary is not null
                    ? [$"intent:offset:{restrictedCanary}"]
                    : [],
                RedactionState = redacted
                    ? ProjectConversationItemClassificationRedactionState.Redacted
                    : ProjectConversationItemClassificationRedactionState.Unavailable,
                EvaluationState = state,
                DetectorVersion = "chatbot.task-intent-detector.m0.v1",
                DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
                EvaluatedAtUtc = BaseTimeUtc,
                SourceMessageId = redacted && restrictedCanary is not null ? $"msg-{restrictedCanary}" : null,
                SourceMessageVersion = version,
                EvidenceVersion = version,
                SourceProvenance = "m365-mailbox-intake",
                RetentionClass = "collaboration_input",
                CorrelationId = CorrelationId,
                EvidenceOffsets = redacted && restrictedCanary is not null
                    ?
                    [
                        new ProjectConversationIntentEvidence
                        {
                            EvidenceReference = $"intent:offset:{restrictedCanary}",
                            StartOffset = 0,
                            EndOffset = 14,
                            RedactionState = ProjectConversationIntentEvidenceRedactionState.Redacted,
                            Excerpt = restrictedCanary,
                        },
                    ]
                    : null,
                SafeGuidanceCode = guidance,
            },
        };

    private static AssociationRoutingStatus BuildAssociationExplanation(string associationId)
        => new()
        {
            AssociationId = associationId,
            IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            SourceMailboxId = "mailbox-alpha",
            SourceConversationId = "conversation-alpha",
            LifecycleState = LifecycleState.Associated,
            Outcome = AssociationScoringOutcome.AutoAssociated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.94,
            ReasonCodes = [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            Candidates = [],
            Exclusions = [],
            ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
            EvidenceRefs =
            [
                new AssociationEvidenceReference
                {
                    EvidenceReference = "explicit:project-alpha",
                    EvidenceFingerprint = new string('a', 64),
                    EvidenceKind = "explicit-project-identifier",
                    SignalClass = AssociationEvidenceReferenceSignalClass.ExplicitProjectIdentifier,
                    MatchedValueDisplayToken = "PRJ-ALPHA",
                    VisibilityState = AssociationEvidenceReferenceVisibilityState.Available,
                    RedactionState = AssociationEvidenceReferenceRedactionState.Metadata_only,
                    FreshnessState = AssociationEvidenceReferenceFreshnessState.Fresh,
                    ObservedAt = BaseTimeUtc,
                    ConfidenceContribution = 0.94,
                },
            ],
            KernelVersion = "association-deterministic.kernel.m0.v3",
            DetectedAt = BaseTimeUtc,
            DecidedAt = BaseTimeUtc,
            DecisionActorId = "system-scorer",
            DecisionActorType = "system",
            SourceProvenance = AssociationRoutingStatusSourceProvenance.M365MailboxIntake,
            RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
            RetentionClass = AssociationRoutingStatusRetentionClass.Collaboration_input,
            SchemaVersion = "chatbot.association-routing-status.v1",
            SourceVersion = 1,
            CorrelationId = CorrelationId,
            DisabledActionReasonCodes = [],
            NextActionReasonCodes = [ChatBotMessageCode.Association_decision_accepted],
            CandidateVisibilityRule = AssociationRoutingStatusCandidateVisibilityRule.CurrentProjectOnly,
            ActiveHighThreshold = 0.90,
            RequiredEvidenceClasses = [AssociationSignalClass.ExplicitProjectIdentifier],
            EvidenceConflictFree = true,
            ExplanationAiInferenceUsed = false,
            CorrectionInfluenceParticipated = false,
            AiContextBlocked = false,
            SafeNextAction = "none",
        };
}
