using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Story 3.3 real-browser Kestrel + Chromium + axe-core acceptance suite for the participant attribution concern of FR22
/// (AC1, AC2, AC3, AC4, AC5, AC6, AC7). Executes independently of email, attachment, decision, approval, failure,
/// and AI-outcome fixtures (plus an explicit negative isolation test).
/// </summary>
public sealed class Story33ParticipantAttributionLiveBrowserE2ETests
{
    private const string ProjectAlpha = "project-alpha";
    private const string TenantAlpha = "tenant-alpha";
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string PartyId = "tenant-alpha:parties:party-001";
    private static readonly string SlotIdA = new('A', 64);
    private static readonly string SlotIdB = new('C', 64);
    private static readonly string Fingerprint = new('B', 64);
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "Internal participant", "Sender", "Mailbox", "Authorized owner display", "External — no Project authority")]
    [InlineData("fr", "Participant interne", "Expéditeur", "Boîte aux lettres", "Affichage propriétaire autorisé", "Externe — sans autorité Projet")]
    public async Task ResolvedInternalAndExternalParticipantsShouldRenderAttributionOriginAndNonAuthoritativePostureAndPassAxe(
        string language,
        string expectedInternalKind,
        string expectedRole,
        string expectedOrigin,
        string expectedDisplayState,
        string expectedExternalPosture)
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                [
                    ParticipantItem(
                        $"participant:{ResolutionId}:{SlotIdA}",
                        SlotIdA,
                        ProjectConversationActorKind.InternalParticipant,
                        ProjectConversationParticipantDisplayKind.InternalParticipant,
                        ParticipantResolutionStatus.Resolved,
                        "Alice Example",
                        PartyId,
                        ProjectConversationItemParticipantSourceRole.Sender,
                        "mailbox",
                        "owner-revision-17",
                        ParticipantDisplayState.Available,
                        SourceEvidenceFreshness.Fresh,
                        ProjectConversationItemParticipantAuthorityPosture.ResolvedParty),
                    ParticipantItem(
                        $"participant:{ResolutionId}:{SlotIdB}",
                        SlotIdB,
                        ProjectConversationActorKind.ExternalParticipant,
                        ProjectConversationParticipantDisplayKind.ExternalParticipant,
                        ParticipantResolutionStatus.Resolved,
                        "External Partner",
                        "tenant-alpha:parties:ext-002",
                        ProjectConversationItemParticipantSourceRole.Recipient,
                        "mailbox",
                        "owner-revision-18",
                        ParticipantDisplayState.Available,
                        SourceEvidenceFreshness.Fresh,
                        ProjectConversationItemParticipantAuthorityPosture.NonAuthoritativeExternal,
                        unavailableReason: "non-authoritative-actor"),
                ],
                pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator cards = page.Locator("[data-chatbot-conversation-item-kind='Participant']");
        await Assertions.Expect(cards).ToHaveCountAsync(2);

        string internalText = await cards.Nth(0).InnerTextAsync();
        internalText.ShouldContain(expectedInternalKind);
        internalText.ShouldContain("Alice Example");
        internalText.ShouldContain(expectedRole);
        internalText.ShouldContain(expectedOrigin);
        internalText.ShouldContain(expectedDisplayState);
        internalText.ShouldContain("owner-revision-17");
        internalText.ShouldContain(PartyId);

        string externalText = await cards.Nth(1).InnerTextAsync();
        externalText.ShouldContain("External Partner");
        externalText.ShouldContain(expectedExternalPosture);
        await Assertions.Expect(cards.Nth(1).Locator("[data-chatbot-participant-authority-blocked='true']")).ToHaveCountAsync(1);

        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display")).ShouldBe("grid");
        await AssertZeroAxeViolationsAsync(page, $"Story 3.3 resolved participants ({language})");
    }

    [Theory]
    [InlineData("en", "Unresolved", "Actions requiring resolved authority remain unavailable", "Directory degraded")]
    [InlineData("fr", "Non résolu", "Les actions nécessitant une autorité résolue restent indisponibles", "Annuaire dégradé")]
    public async Task UnresolvedParticipantShouldExposeKeyboardAccessibleExplanationAndBlockedAuthorityActionWithoutHover(
        string language,
        string expectedStatus,
        string expectedExplanation,
        string expectedBlockedReason)
    {
        const string unverifiedParty = "UNVERIFIED-PARTY-MUST-NOT-LEAK";
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                [
                    ParticipantItem(
                        $"participant:{ResolutionId}:{SlotIdA}",
                        SlotIdA,
                        ProjectConversationActorKind.UnresolvedParticipant,
                        ProjectConversationParticipantDisplayKind.UnresolvedParticipant,
                        ParticipantResolutionStatus.Unresolved,
                        "GUESSED-IDENTITY-MUST-NOT-RENDER",
                        unverifiedParty,
                        ProjectConversationItemParticipantSourceRole.Recipient,
                        "mailbox",
                        "participant-resolution.kernel.v1@v4",
                        ParticipantDisplayState.Unavailable,
                        SourceEvidenceFreshness.Stale,
                        ProjectConversationItemParticipantAuthorityPosture.UnresolvedNoAuthority,
                        unavailableReason: "unresolved-participant",
                        blockedReason: ParticipantResolutionBlockedReason.DirectoryDegraded,
                        reviewActions: [ParticipantReviewAction.Link, ParticipantReviewAction.Reject, ParticipantReviewAction.Quarantine]),
                ],
                pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator card = page.Locator("[data-chatbot-conversation-item-kind='Participant']").First;
        await Assertions.Expect(card).ToContainTextAsync(expectedStatus);
        await Assertions.Expect(card).ToContainTextAsync(expectedExplanation);
        await Assertions.Expect(card).ToContainTextAsync(expectedBlockedReason);

        string html = await card.InnerHTMLAsync();
        html.ShouldNotContain(unverifiedParty);
        html.ShouldNotContain("GUESSED-IDENTITY-MUST-NOT-RENDER");

        // Disabled resolved-authority action is keyboard focusable, exposes aria-disabled="true" and aria-describedby.
        ILocator blockedActionButton = card.Locator("[data-chatbot-participant-authority-blocked='true'] fluent-button, [data-chatbot-participant-authority-blocked='true'] button").First;
        await Assertions.Expect(blockedActionButton).ToBeVisibleAsync();
        await Assertions.Expect(blockedActionButton).ToHaveAttributeAsync("aria-disabled", "true");
        string? describedBy = await blockedActionButton.GetAttributeAsync("aria-describedby");
        describedBy.ShouldNotBeNullOrWhiteSpace();
        foreach (string refId in describedBy.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            await Assertions.Expect(page.Locator($"[id='{refId}']")).ToHaveCountAsync(1);
        }

        await blockedActionButton.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(card.Locator("[role='status']")).ToContainTextAsync(expectedExplanation);

        await AssertZeroAxeViolationsAsync(page, $"Story 3.3 unresolved participant ({language})");
    }

    [Theory]
    [InlineData("en", ParticipantDisplayState.Stale, SourceEvidenceFreshness.Stale, ProjectConversationItemParticipantRedactionState.Metadata_only, ProjectConversationItemParticipantAuthorityPosture.StaleNoAuthority, false, "Stale participant display metadata cannot authorize")]
    [InlineData("en", ParticipantDisplayState.Redacted, SourceEvidenceFreshness.Fresh, ProjectConversationItemParticipantRedactionState.Redacted, ProjectConversationItemParticipantAuthorityPosture.RestrictedNoAuthority, true, "One or more participant details are redacted")]
    [InlineData("en", ParticipantDisplayState.Unauthorized, SourceEvidenceFreshness.Expired, ProjectConversationItemParticipantRedactionState.Unauthorized, ProjectConversationItemParticipantAuthorityPosture.RestrictedNoAuthority, true, "You are not authorized to view these participant details")]
    [InlineData("fr", ParticipantDisplayState.Stale, SourceEvidenceFreshness.Stale, ProjectConversationItemParticipantRedactionState.Metadata_only, ProjectConversationItemParticipantAuthorityPosture.StaleNoAuthority, false, "Les métadonnées d’affichage obsolètes du participant")]
    [InlineData("fr", ParticipantDisplayState.Redacted, SourceEvidenceFreshness.Fresh, ProjectConversationItemParticipantRedactionState.Redacted, ProjectConversationItemParticipantAuthorityPosture.RestrictedNoAuthority, true, "Un ou plusieurs détails du participant sont expurgés")]
    [InlineData("fr", ParticipantDisplayState.Unauthorized, SourceEvidenceFreshness.Expired, ProjectConversationItemParticipantRedactionState.Unauthorized, ProjectConversationItemParticipantAuthorityPosture.RestrictedNoAuthority, true, "Vous n’êtes pas autorisé à consulter les détails de ce participant")]
    public async Task StaleRedactedAndUnauthorizedParticipantsShouldSuppressIdentityInDomAndAccessibilityAttributes(
        string language,
        ParticipantDisplayState displayState,
        SourceEvidenceFreshness freshness,
        ProjectConversationItemParticipantRedactionState redactionState,
        ProjectConversationItemParticipantAuthorityPosture posture,
        bool suppressPartyId,
        string expectedSafeText)
    {
        const string secretName = "SECRET-PARTICIPANT-DISPLAY-NAME";
        const string secretParty = "tenant-alpha:parties:secret-party-777";
        const string secretEvidence = "mailbox-slot:SECRET-EVIDENCE-777";

        ICollection<ParticipantFieldRedactions>? redactions = suppressPartyId
            ? [ParticipantFieldRedactions.DisplayLabel, ParticipantFieldRedactions.PartyId, ParticipantFieldRedactions.SourceRole, ParticipantFieldRedactions.EvidenceReference, ParticipantFieldRedactions.EvidenceFingerprint]
            : null;

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                [
                    ParticipantItem(
                        $"participant:{ResolutionId}:{SlotIdA}",
                        SlotIdA,
                        displayState == ParticipantDisplayState.Unauthorized
                            ? ProjectConversationActorKind.RestrictedParticipant
                            : ProjectConversationActorKind.InternalParticipant,
                        displayState == ParticipantDisplayState.Unauthorized
                            ? ProjectConversationParticipantDisplayKind.RestrictedParticipant
                            : ProjectConversationParticipantDisplayKind.InternalParticipant,
                        ParticipantResolutionStatus.Resolved,
                        secretName,
                        secretParty,
                        suppressPartyId ? ProjectConversationItemParticipantSourceRole.Redacted : ProjectConversationItemParticipantSourceRole.Sender,
                        "mailbox",
                        "owner-revision-17",
                        displayState,
                        freshness,
                        posture,
                        redactionState: redactionState,
                        evidenceReference: secretEvidence,
                        fieldRedactions: redactions),
                ],
                pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", language, width: 1280, height: 900);

        ILocator card = page.Locator("[data-chatbot-conversation-item-kind='Participant']").First;
        await Assertions.Expect(card).ToContainTextAsync(expectedSafeText);

        string outerHtml = await card.EvaluateAsync<string>("el => el.outerHTML");
        outerHtml.ShouldNotContain(secretName);
        if (suppressPartyId)
        {
            outerHtml.ShouldNotContain(secretParty);
            outerHtml.ShouldNotContain(secretEvidence);
        }
        else
        {
            outerHtml.ShouldContain(secretParty);
        }

        await AssertZeroAxeViolationsAsync(page, $"Story 3.3 {displayState} participant ({language})");
    }

    [Fact]
    public async Task AllTenActorOriginClassesForcedColorsReducedMotionAnd320pxResponsiveReflowShouldPassAxe()
    {
        ProjectConversationItem[] items =
        [
            ActorRow("p-human", ProjectConversationActorKind.HumanUser, "ui", "Human contributor"),
            ActorRow("p-external", ProjectConversationActorKind.ExternalParticipant, "mailbox", "External sender"),
            ActorRow("p-mailbox", ProjectConversationActorKind.Mailbox, "mailbox", "Mailbox intake"),
            ActorRow("p-service", ProjectConversationActorKind.ServiceClient, "service", "Service integration"),
            ActorRow("p-worker", ProjectConversationActorKind.BackgroundWorker, "worker", "Ingestion worker"),
            ActorRow("p-uiapi", ProjectConversationActorKind.UiApi, "ui-api", "UI/API caller"),
            ActorRow("p-cli", ProjectConversationActorKind.Cli, "cli", "CLI operator"),
            ActorRow("p-mcp", ProjectConversationActorKind.Mcp, "mcp", "MCP tool client"),
            ActorRow("p-ai", ProjectConversationActorKind.AiActor, "ai", "AI assistant"),
            ActorRow("p-system", ProjectConversationActorKind.SystemProcess, "system", "System scheduler"),
        ];

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(projectId, items, pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 320, height: 800);
        await page.EmulateMediaAsync(new PageEmulateMediaOptions
        {
            ForcedColors = ForcedColors.Active,
            ReducedMotion = ReducedMotion.Reduce,
        });

        ILocator badges = page.Locator(".chatbot-actor-badge");
        await Assertions.Expect(badges).ToHaveCountAsync(10);

        string streamText = await page.Locator(".chatbot-conversation-stream").InnerTextAsync();
        streamText.ShouldContain("UI/API");
        streamText.ShouldContain("Mailbox");
        streamText.ShouldContain("Service client");
        streamText.ShouldContain("Worker");
        streamText.ShouldContain("CLI");
        streamText.ShouldContain("MCP");
        streamText.ShouldContain("AI actor");
        streamText.ShouldContain("System process");
        streamText.ShouldContain("External — no Project authority");
        streamText.ShouldContain("Service client — no Project authority");
        streamText.ShouldContain("AI actor — no Project authority");

        bool hasHorizontalOverflow = await page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1");
        hasHorizontalOverflow.ShouldBeFalse("320px responsive reflow must not introduce horizontal page overflow");

        await AssertZeroAxeViolationsAsync(page, "Story 3.3 all 10 actor classes forced-colors reduced-motion 320px");
    }

    [Fact]
    public async Task NonParticipantFr22ConcernsAloneShouldNotMatchParticipantConcernAssertionsOnLiveRoute()
    {
        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (projectId, _, pageSize, _) => Task.FromResult(BuildResponse(
                projectId,
                [
                    new ProjectConversationItem
                    {
                        ItemId = "email-only-live-001",
                        Kind = ProjectConversationItemKind.EmailDerived,
                        ActorKind = ProjectConversationActorKind.Mailbox,
                        ActorLabel = "Mailbox event",
                        OccurredAt = BaseTimeUtc,
                        LifecycleState = LifecycleState.Associated,
                        ThresholdBand = AssociationThresholdBand.Auto,
                        ConfidenceScore = 0.96,
                        AssociationId = ResolutionId,
                        SourceMailboxId = "controlled-mailbox-001",
                        SourceConversationId = "conv-001",
                        SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
                        RedactionState = ProjectConversationItemRedactionState.Metadata_only,
                        RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
                        SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
                        SourceVersion = 1,
                        CorrelationId = CorrelationId,
                    },
                ],
                pageSize)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenRouteAsync(context, fixture.BaseUri, $"/projects/{ProjectAlpha}/conversation", "en", width: 1280, height: 900);

        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-kind='EmailDerived']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("[data-chatbot-conversation-item-kind='Participant']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-participant-display-state]")).ToHaveCountAsync(0);
    }

    private static ProjectConversationItem ActorRow(
        string id,
        ProjectConversationActorKind actorKind,
        string origin,
        string label)
        => ParticipantItem(
            id,
            SlotIdA,
            actorKind,
            actorKind == ProjectConversationActorKind.ExternalParticipant
                ? ProjectConversationParticipantDisplayKind.ExternalParticipant
                : ProjectConversationParticipantDisplayKind.InternalParticipant,
            ParticipantResolutionStatus.Resolved,
            label,
            PartyId,
            ProjectConversationItemParticipantSourceRole.Sender,
            origin,
            "owner-revision-17",
            ParticipantDisplayState.Available,
            SourceEvidenceFreshness.Fresh,
            actorKind switch
            {
                ProjectConversationActorKind.ExternalParticipant => ProjectConversationItemParticipantAuthorityPosture.NonAuthoritativeExternal,
                ProjectConversationActorKind.ServiceClient => ProjectConversationItemParticipantAuthorityPosture.NonAuthoritativeService,
                ProjectConversationActorKind.AiActor => ProjectConversationItemParticipantAuthorityPosture.NonAuthoritativeAi,
                _ => ProjectConversationItemParticipantAuthorityPosture.ResolvedParty,
            });

    private static ProjectConversationItem ParticipantItem(
        string itemId,
        string slotId,
        ProjectConversationActorKind actorKind,
        ProjectConversationParticipantDisplayKind displayKind,
        ParticipantResolutionStatus status,
        string actorLabel,
        string? partyId,
        ProjectConversationItemParticipantSourceRole sourceRole,
        string origin,
        string resolutionVersion,
        ParticipantDisplayState displayState,
        SourceEvidenceFreshness freshness,
        ProjectConversationItemParticipantAuthorityPosture authorityPosture,
        string? unavailableReason = null,
        ParticipantResolutionBlockedReason? blockedReason = null,
        ICollection<ParticipantReviewAction>? reviewActions = null,
        ProjectConversationItemParticipantRedactionState redactionState = ProjectConversationItemParticipantRedactionState.Metadata_only,
        string? evidenceReference = null,
        ICollection<ParticipantFieldRedactions>? fieldRedactions = null)
        => new()
        {
            ItemId = itemId,
            Kind = ProjectConversationItemKind.Participant,
            ActorKind = actorKind,
            ActorLabel = actorLabel,
            OccurredAt = BaseTimeUtc,
            LifecycleState = LifecycleState.Associated,
            ThresholdBand = AssociationThresholdBand.Auto,
            ConfidenceScore = 0.96,
            AssociationId = ResolutionId,
            SourceMailboxId = "controlled-mailbox-001",
            SourceConversationId = "conv-001",
            SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
            RedactionState = redactionState switch
            {
                ProjectConversationItemParticipantRedactionState.Redacted => ProjectConversationItemRedactionState.Redacted,
                ProjectConversationItemParticipantRedactionState.Unauthorized => ProjectConversationItemRedactionState.Unauthorized,
                ProjectConversationItemParticipantRedactionState.Unavailable => ProjectConversationItemRedactionState.Unavailable,
                _ => ProjectConversationItemRedactionState.Metadata_only,
            },
            RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            SourceVersion = 3,
            CorrelationId = CorrelationId,
            ProjectId = ProjectAlpha,
            ProjectDisplayName = "Project Alpha",
            SurfaceOrigin = origin,
            SafeNextAction = status == ParticipantResolutionStatus.Unresolved ? "review-participant-evidence" : "none",
            ParticipantResolutionId = ResolutionId,
            SourceParticipantId = slotId,
            PartyId = partyId,
            ParticipantStatus = status,
            ParticipantBlockedReason = blockedReason,
            ParticipantDisplayKind = displayKind,
            ParticipantEvidenceReference = evidenceReference ?? $"mailbox-slot:{slotId}",
            ParticipantEvidenceFingerprint = Fingerprint,
            ParticipantAllowedReviewActions = reviewActions ?? [],
            ParticipantRedactionState = redactionState,
            ParticipantSourceRole = sourceRole,
            ParticipantResolutionVersion = resolutionVersion,
            ParticipantOrigin = origin,
            ParticipantDisplayState = displayState,
            ParticipantDisplayFreshness = freshness,
            ParticipantDisplayObservedAtUtc = BaseTimeUtc.AddMinutes(5),
            ParticipantAuthorityPosture = authorityPosture,
            ParticipantAuthorityUnavailableReason = unavailableReason,
            ParticipantFieldRedactions = fieldRedactions,
        };

    private static ProjectConversationResponse BuildResponse(
        string projectId,
        IReadOnlyList<ProjectConversationItem> items,
        int pageSize)
        => new()
        {
            ProjectId = projectId,
            ProjectDisplayName = "Project Alpha",
            TenantContext = TenantAlpha,
            Status = ProjectConversationReadStatus.Current,
            ConversationState = LifecycleState.Associated,
            Items = items.ToList(),
            Page = new ProjectConversationCursorPage
            {
                NextCursor = null,
                HasMore = false,
                PageSize = pageSize,
            },
            SourceProvenance = ProjectConversationResponseSourceProvenance.M365MailboxIntake,
            RedactionState = ProjectConversationResponseRedactionState.Metadata_only,
            RetentionClass = ProjectConversationResponseRetentionClass.Collaboration_input,
            SchemaVersion = ProjectConversationResponseSchemaVersion.Chatbot_projectConversationResponse_v1,
            CorrelationId = CorrelationId,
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
        if (string.Equals(language, "fr", StringComparison.OrdinalIgnoreCase))
        {
            await context.AddCookiesAsync(
            [
                new Cookie
                {
                    Name = ".AspNetCore.Culture",
                    Value = "c=fr|uic=fr",
                    Url = rootUri.ToString(),
                },
            ]);
        }

        IPage page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        _ = await page.GotoAsync(new Uri(rootUri, path).ToString(), new PageGotoOptions
        {
            WaitUntil = WaitUntilState.NetworkIdle,
        });
        await Assertions.Expect(page.Locator(".chatbot-conversation-stream")).ToBeVisibleAsync();
        return page;
    }

    private static async Task AssertZeroAxeViolationsAsync(IPage page, string contextName)
    {
        AxeResult axe = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions
            {
                Type = "tag",
                Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"],
            },
        });
        axe.Violations.ShouldBeEmpty(
            $"axe-core reported violations on {contextName}: {string.Join("; ", axe.Violations.Select(static v => $"{v.Id}: {v.Help}"))}");
    }
}
