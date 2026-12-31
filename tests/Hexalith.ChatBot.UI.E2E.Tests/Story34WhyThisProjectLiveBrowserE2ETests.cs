using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Story 3.4 real-browser Kestrel + Chromium + axe-core acceptance suite for "Why this project"
/// covering AC1–AC6 across English and French locales, keyboard focus management, live announcements,
/// freshness refresh, correction lineage links, redaction, forced colors, reduced motion, zoom, and 320px reflow.
/// </summary>
public sealed class Story34WhyThisProjectLiveBrowserE2ETests
{
    private const string ProjectAlpha = "project-alpha";
    private const string TenantAlpha = "tenant-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string PredecessorId = "01ARZ3NDEKTSV4RRFFQ69G5FA1";
    private const string SuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5FA2";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 20, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "Authoritative source evidence", "Explanatory derived decision and policy", "Active T_high threshold", "Why this project explanation opened", "Why this project explanation closed")]
    [InlineData("fr", "Preuves sources faisant autorité", "Explication dérivée de la décision et de la politique", "Seuil actif T_high", "Explication pourquoi ce projet ouverte", "Explication pourquoi ce projet fermée")]
    public async Task AutomaticAssociationWhyPanelShouldOpenByKeyboardFocusHeadingAnnounceAndReturnFocusOnEscape(
        string language,
        string expectedAuthoritativeHeading,
        string expectedDerivedHeading,
        string expectedTHighLabel,
        string expectedOpenAnnouncement,
        string expectedCloseAnnouncement)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildEmailConversation(projectId, pageSize)),
            ProjectAssociationExplanationRead = (_, associationId, _) => Task.FromResult(BuildAutomaticExplanation(associationId)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator trigger = page.Locator("fluent-button[id^='why-trigger-']").First;
        await Assertions.Expect(trigger).ToBeVisibleAsync();
        string triggerId = (await trigger.GetAttributeAsync("id")).ShouldNotBeNull();
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("false");

        await trigger.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        ILocator panel = page.Locator(".chatbot-why-project-panel");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("true");
        (await trigger.GetAttributeAsync("aria-controls")).ShouldBe($"chatbot-why-project-panel-{AssociationId}");

        // Focus moves to the panel heading upon open.
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            $"chatbot-why-project-panel-{AssociationId}-title");

        string panelText = await panel.InnerTextAsync();
        panelText.ShouldContain(expectedAuthoritativeHeading);
        panelText.ShouldContain(expectedDerivedHeading);
        panelText.ShouldContain(expectedTHighLabel);
        panelText.ShouldContain("PRJ-ALPHA");
        panelText.ShouldContain("association-thresholds.m0.default.v1");
        panelText.ShouldContain("association-deterministic.kernel.m0.v3");
        await Assertions.Expect(panel.Locator("[data-chatbot-why-evidence-channel='authoritative']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-why-explanation-channel='derived']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-why-auto-deterministic='true']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-learned-signals='metadata-only']")).ToHaveCountAsync(0);

        ILocator announcement = page.Locator("[data-chatbot-why-project-announcement='true']");
        await Assertions.Expect(announcement).ToContainTextAsync(expectedOpenAnnouncement);

        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display")).ShouldBe("grid");
        await AssertZeroAxeViolationsAsync(page, $"Story 3.4 auto Why panel ({language})");

        // Escape closes the panel, announces closure, and returns focus to the originating Why trigger.
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(announcement).ToContainTextAsync(expectedCloseAnnouncement);
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            triggerId);
        (await trigger.GetAttributeAsync("aria-expanded")).ShouldBe("false");
    }

    [Theory]
    [InlineData("en", "evidence-expired", "Why this project explanation refreshed")]
    [InlineData("fr", "evidence-expired", "Explication pourquoi ce projet actualisée")]
    public async Task ExpiredEvidenceShouldShowSingleFreshnessIndicatorAnnounceOnceAndRecoverOnRefresh(
        string language,
        string expectedExpiredCode,
        string expectedRefreshAnnouncement)
    {
        int readCount = 0;
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildEmailConversation(projectId, pageSize)),
            ProjectAssociationExplanationRead = (_, associationId, _) =>
            {
                int current = Interlocked.Increment(ref readCount);
                AssociationRoutingStatus status = BuildAutomaticExplanation(associationId);
                status.SourceVersion = current;
                if (current == 1)
                {
                    status.DisabledActionReasonCodes = ["evidence-expired"];
                    status.EvidenceRefs =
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
                            FreshnessState = AssociationEvidenceReferenceFreshnessState.Expired,
                            ObservedAt = BaseTimeUtc.AddMinutes(-45),
                            ExpiresAt = BaseTimeUtc.AddMinutes(-15),
                            ConfidenceContribution = 0.94,
                        },
                        new AssociationEvidenceReference
                        {
                            EvidenceReference = "routing:project-alpha",
                            EvidenceFingerprint = new string('b', 64),
                            EvidenceKind = "mailbox-routing-rule",
                            SignalClass = AssociationEvidenceReferenceSignalClass.MailboxRoutingRule,
                            MatchedValueDisplayToken = "RULE-ALPHA",
                            VisibilityState = AssociationEvidenceReferenceVisibilityState.Available,
                            RedactionState = AssociationEvidenceReferenceRedactionState.Metadata_only,
                            FreshnessState = AssociationEvidenceReferenceFreshnessState.Stale,
                            ObservedAt = BaseTimeUtc.AddMinutes(-10),
                            ConfidenceContribution = 0.65,
                        },
                    ];
                }

                return Task.FromResult(status);
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        await page.Locator("fluent-button[id^='why-trigger-']").First.ClickAsync();
        ILocator panel = page.Locator(".chatbot-why-project-panel");
        await Assertions.Expect(panel).ToBeVisibleAsync();

        // 2 references -> exactly 2 freshness chips (1 expired, 1 stale).
        await Assertions.Expect(panel.Locator("[data-chatbot-evidence-freshness]")).ToHaveCountAsync(2);
        await Assertions.Expect(panel.Locator("[data-chatbot-evidence-freshness='expired']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-evidence-freshness='stale']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-why-evidence-expired='true']")).ToContainTextAsync(expectedExpiredCode);

        ILocator announcement = page.Locator("[data-chatbot-why-project-announcement='true']");
        await Assertions.Expect(announcement).ToContainTextAsync(expectedExpiredCode);

        // Refresh recovers freshness to fresh and announces update.
        await panel.Locator("[data-chatbot-why-expired-refresh='true']").ClickAsync();
        await Assertions.Expect(panel.Locator("[data-chatbot-why-evidence-expired='true']")).ToHaveCountAsync(0);
        await Assertions.Expect(panel.Locator("[data-chatbot-evidence-freshness='fresh']")).ToHaveCountAsync(1);
        await Assertions.Expect(announcement).ToContainTextAsync(expectedRefreshAnnouncement);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.4 freshness refresh ({language})");
    }

    [Theory]
    [InlineData("en", "Preserved original decision", "AI context remains blocked", "Opened linked association explanation")]
    [InlineData("fr", "Décision initiale préservée", "Le contexte IA reste bloqué", "Explication de l’association liée")]
    public async Task CorrectedAssociationShouldShowLineageAiContextBlockRedactUnauthorizedEvidenceAndFollowCorrectionLinks(
        string language,
        string expectedOriginalTitle,
        string expectedAiBlockedText,
        string expectedLinkAnnouncement)
    {
        const string secretToken = "HIDDEN-UNAUTHORIZED-PROJECT-777";
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildEmailConversation(projectId, pageSize)),
            ProjectAssociationExplanationRead = (_, associationId, _) =>
            {
                if (string.Equals(associationId, PredecessorId, StringComparison.Ordinal))
                {
                    AssociationRoutingStatus predecessor = BuildAutomaticExplanation(PredecessorId);
                    predecessor.SupersededByAssociationId = AssociationId;
                    predecessor.SupersedingCorrectionId = "corr-99";
                    return Task.FromResult(predecessor);
                }

                AssociationRoutingStatus corrected = BuildAutomaticExplanation(AssociationId);
                corrected.LifecycleState = LifecycleState.CorrectionDelayed;
                corrected.OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
                corrected.MailboxAssociationContext = new MailboxAssociationContextStatus
                {
                    State = MailboxAssociationContextState.Current,
                    SourceVersion = 1,
                    CorrelationId = CorrelationId,
                    NextSafeAction = MailboxAssociationContextNextAction.None,
                };
                corrected.CorrectionProgress = new AssociationCorrectionProgress
                {
                    SourceVersion = 1,
                    StartedAtUtc = BaseTimeUtc.AddMinutes(-5),
                    Items =
                    [
                        new AssociationCorrectionItem
                        {
                            ItemId = new string('a', 64),
                            Kind = "association-routing",
                            Owner = "ChatBot",
                            SourceVersion = 1,
                            RequiredOutcome = "rebuild",
                            State = "success",
                            Attempts = [],
                        },
                        new AssociationCorrectionItem
                        {
                            ItemId = new string('b', 64),
                            Kind = "ai-context-readiness",
                            Owner = "ChatBot",
                            SourceVersion = 1,
                            RequiredOutcome = "rebuild",
                            State = "outstanding",
                            Attempts = [],
                        },
                    ],
                    Incidents = [],
                };
                corrected.Outcome = AssociationScoringOutcome.CandidatesGenerated;
                corrected.DecisionKind = AssociationDecisionKind.Associate;
                corrected.CorrectionKind = AssociationCorrectionKind.ProjectReassignment;
                corrected.PredecessorAssociationId = PredecessorId;
                corrected.SupersededByAssociationId = SuccessorId;
                corrected.SupersedingCorrectionId = "corr-99";
                corrected.PropagationStatus = "delayed";
                corrected.DownstreamImpactStatus = "pending";
                corrected.IsCorrectedContextStale = true;
                corrected.AiContextBlocked = true;
                corrected.RequiredStoreKeys = ["association-routing", "ai-context-readiness"];
                corrected.CompletedStoreKeys = ["association-routing"];
                corrected.FailedStoreKeys = ["ai-context-readiness"];
                corrected.PropagationProgressNumerator = 1;
                corrected.PropagationProgressDenominator = 2;
                corrected.PermittedRationaleSummary = "Confirmed reassignment to active delivery project.";
                corrected.OriginalDecisionSummary = new AssociationDecisionSummary
                {
                    Outcome = AssociationScoringOutcome.AutoAssociated,
                    ThresholdBand = AssociationThresholdBand.Auto,
                    ConfidenceScore = 0.94,
                    ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
                    KernelVersion = "association-deterministic.kernel.m0.v3",
                    DecidedAt = BaseTimeUtc.AddMinutes(-30),
                    RedactionState = AssociationDecisionSummaryRedactionState.Redacted,
                    ReasonCodes = [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                    DecisionKind = AssociationDecisionKind.Associate,
                    ActorId = "system-scorer",
                    ActorType = "system",
                };
                corrected.EvidenceRefs.Add(new AssociationEvidenceReference
                {
                    EvidenceReference = $"secret:{secretToken}",
                    EvidenceFingerprint = new string('f', 64),
                    EvidenceKind = "explicit-project-identifier",
                    SignalClass = AssociationEvidenceReferenceSignalClass.ExplicitProjectIdentifier,
                    MatchedValueDisplayToken = secretToken,
                    VisibilityState = AssociationEvidenceReferenceVisibilityState.Redacted,
                    RedactionState = AssociationEvidenceReferenceRedactionState.Redacted,
                    FreshnessState = AssociationEvidenceReferenceFreshnessState.Fresh,
                    ObservedAt = BaseTimeUtc,
                });
                return Task.FromResult(corrected);
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        await page.Locator("fluent-button[id^='why-trigger-']").First.ClickAsync();
        ILocator panel = page.Locator(".chatbot-why-project-panel");
        await Assertions.Expect(panel).ToBeVisibleAsync();

        string panelHtml = await panel.InnerHTMLAsync();
        panelHtml.ShouldNotContain(secretToken);
        string panelText = await panel.InnerTextAsync();
        panelText.ShouldContain(expectedOriginalTitle);
        panelText.ShouldContain(expectedAiBlockedText);
        panelText.ShouldContain("Confirmed reassignment to active delivery project.");
        panelText.ShouldContain("1/2: association-routing");
        await Assertions.Expect(panel.Locator("[data-chatbot-why-ai-context-blocked='true']")).ToHaveCountAsync(1);
        await Assertions.Expect(panel.Locator("[data-chatbot-why-original-decision='immutable']")).ToHaveCountAsync(1);

        // Follow predecessor link -> panel navigates to predecessor, focuses new heading, and announces navigation.
        await panel.Locator($"[data-chatbot-correction-link='association:{PredecessorId}']").ClickAsync();
        await page.WaitForFunctionAsync(
            "expectedId => document.activeElement && document.activeElement.id === expectedId",
            $"chatbot-why-project-panel-{PredecessorId}-title");

        ILocator announcement = page.Locator("[data-chatbot-why-project-announcement='true']");
        await Assertions.Expect(announcement).ToContainTextAsync(expectedLinkAnnouncement);
        await AssertZeroAxeViolationsAsync(page, $"Story 3.4 lineage & correction links ({language})");
    }

    [Fact]
    public async Task WhyPanelShouldPassForcedColorsReducedMotionZoomAnd320pxResponsiveReflow()
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildEmailConversation(projectId, pageSize)),
            ProjectAssociationExplanationRead = (_, associationId, _) => Task.FromResult(BuildAutomaticExplanation(associationId)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 320, height: 740);
        await page.EmulateMediaAsync(new PageEmulateMediaOptions
        {
            ForcedColors = ForcedColors.Active,
            ReducedMotion = ReducedMotion.Reduce,
        });

        await page.Locator("fluent-button[id^='why-trigger-']").First.ClickAsync();
        ILocator panel = page.Locator(".chatbot-why-project-panel");
        await Assertions.Expect(panel).ToBeVisibleAsync();

        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display")).ShouldBe("grid");
        int horizontalOverflow = await page.EvaluateAsync<int>("() => Math.max(0, document.documentElement.scrollWidth - window.innerWidth)");
        horizontalOverflow.ShouldBeLessThanOrEqualTo(1);
        await AssertZeroAxeViolationsAsync(page, "Story 3.4 forced-colors reduced-motion 320px reflow");

        // 200% zoom equivalent viewport (640px logical width).
        await page.SetViewportSizeAsync(640, 800);
        int zoomOverflow = await page.EvaluateAsync<int>("() => Math.max(0, document.documentElement.scrollWidth - window.innerWidth)");
        zoomOverflow.ShouldBeLessThanOrEqualTo(1);
        await AssertZeroAxeViolationsAsync(page, "Story 3.4 200% zoom reflow");
    }

    private static ProjectConversationResponse BuildEmailConversation(string projectId, int pageSize)
        => new()
        {
            ProjectId = projectId,
            ProjectDisplayName = "Project Alpha",
            TenantContext = TenantAlpha,
            ConversationState = LifecycleState.Associated,
            Status = ProjectConversationReadStatus.Current,
            SafeNextAction = "none",
            SourceProvenance = ProjectConversationResponseSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationResponseRedactionState.Metadata_only,
            RetentionClass = ProjectConversationResponseRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationResponseSchemaVersion.Chatbot_projectConversationResponse_v1,
            CorrelationId = CorrelationId,
            Page = new ProjectConversationCursorPage
            {
                NextCursor = null,
                PageSize = pageSize,
                HasMore = false,
                IsAllCoveringEmpty = false,
            },
            Items =
            [
                new ProjectConversationItem
                {
                    ItemId = $"email:{AssociationId}",
                    Kind = ProjectConversationItemKind.EmailDerived,
                    AssociationId = AssociationId,
                    ProjectId = projectId,
                    SourceMailboxId = "mailbox-001",
                    SourceConversationId = "conv-001",
                    SourceThreadId = "thread-001",
                    SourceProviderMessageId = "provider-msg-001",
                    InternetMessageId = "internet-msg-001",
                    SourceIntakeId = IntakeId,
                    SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
                    SourceProvenanceDisplayToken = "M365 Mailbox",
                    LifecycleState = LifecycleState.Associated,
                    ConfidenceScore = 0.94,
                    ThresholdBand = AssociationThresholdBand.Auto,
                    ActorKind = ProjectConversationActorKind.HumanUser,
                    ActorLabel = "Dana Contributor",
                    OccurredAt = BaseTimeUtc,
                    SourceReceivedAtUtc = BaseTimeUtc,
                    SourceCapturedAtUtc = BaseTimeUtc,
                    SourceContentState = EmailSourceContentState.Available,
                    SourceEvidenceFreshness = SourceEvidenceFreshness.Fresh,
                    EmailSubjectContext = "Q3 Milestone Deliverable",
                    EmailBodyContext = "Authoritative email content for project placement.",
                    RedactionState = ProjectConversationItemRedactionState.Metadata_only,
                    RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
                    SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
                    SourceVersion = 1,
                    CorrelationId = CorrelationId,
                },
            ],
        };

    private static AssociationRoutingStatus BuildAutomaticExplanation(string associationId)
        => new()
        {
            AssociationId = associationId,
            IntakeId = IntakeId,
            SourceMailboxId = "mailbox-001",
            SourceConversationId = "conv-001",
            SourceThreadId = "thread-001",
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

    private static async Task<IPage> OpenRouteAsync(
        IBrowserContext context,
        string baseUri,
        string path,
        string language,
        int width,
        int height)
    {
        Uri rootUri = new(baseUri);
        string culture = language == "fr" ? "fr-FR" : "en-US";
        await context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = $"c={culture}|uic={culture}",
                Url = rootUri.ToString(),
            },
        ]);
        IPage page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync(new Uri(rootUri, path).ToString(), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
        await page.WaitForSelectorAsync(".chatbot-project-conversation");
        return page;
    }

    private static async Task AssertZeroAxeViolationsAsync(IPage page, string context)
    {
        AxeResult axe = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions
            {
                Type = "tag",
                Values = ["wcag2a", "wcag2aa", "wcag21aa"],
            },
        });
        axe.Violations.ShouldBeEmpty($"{context}: {string.Join("; ", axe.Violations.Select(static v => $"{v.Id}: {v.Help}"))}");
    }
}
