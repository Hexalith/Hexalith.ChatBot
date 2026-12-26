using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client;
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
/// Live Kestrel + Chromium + axe-core acceptance suite for Story 2.10/2.11 correction propagation on the real
/// S2 Association Review surface (<c>/association-review/{AssociationId}</c>).
/// </summary>
public sealed class CorrectionPropagationContractE2ETests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ProjectAlpha = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
    private const string ProjectBeta = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
    private const string CaptureFingerprint = "a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2";
    private const string CorrectionTarget0Selector = "fluent-button[id$='correction-target-0']";
    private const string CorrectionRationaleSelector = "fluent-textarea[id$='association-correction-rationale'] textarea";
    private const string CorrectionSubmitSelector = "[data-chatbot-stable-id$='association-correction-submit'] fluent-button";

    /// <summary>
    /// Verifies that submitting a correction on the live S2 surface dispatches
    /// <see cref="Commands.CorrectEmailProjectAssociation"/> with <see cref="ChatBotSurfaceOrigin.Ui"/>, blocks
    /// corrected AI context while required stores remain outstanding, and clears the block once all required
    /// stores acknowledge and complete.
    /// </summary>
    [Fact]
    public async Task CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge()
    {
        Channel<(Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin)> submissions =
            Channel.CreateUnbounded<(Commands.IChatBotCommand, ChatBotSurfaceOrigin)>();
        int phase = 0; // 0 = Associated (ready to correct), 1 = Correcting (2/4), 2 = Corrected (4/4)
        DateTimeOffset startedAt = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                int currentPhase = Volatile.Read(ref phase);
                if (currentPhase == 0)
                {
                    ConfigureReadyForCorrection(status, startedAt);
                }
                else if (currentPhase == 1)
                {
                    ConfigureCorrecting(status, startedAt);
                }
                else
                {
                    ConfigureCorrected(status, startedAt, includeIncident: false);
                }
            },
            SubmissionObserved = (command, _, origin) =>
            {
                Volatile.Write(ref phase, 1);
                submissions.Writer.TryWrite((command, origin));
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId);

        ILocator targetRadio = page.Locator(CorrectionTarget0Selector);
        await Assertions.Expect(targetRadio).ToBeVisibleAsync();
        await targetRadio.ClickAsync();
        await Assertions.Expect(targetRadio).ToHaveAttributeAsync("aria-checked", "true");

        await page.Locator(CorrectionRationaleSelector).FillAsync("Wrong project association; metadata-only repair.");
        ILocator submitButton = page.Locator(CorrectionSubmitSelector);
        await Assertions.Expect(submitButton).ToHaveAttributeAsync("aria-disabled", "false");
        await submitButton.ClickAsync();

        // Phase 1: Correcting (2 of 4 resolved), corrected context blocked until all required stores acknowledge.
        ILocator correctionSection = page.Locator(".chatbot-association-correction");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-ai-blocked='true']")).ToBeVisibleAsync();
        await Assertions.Expect(correctionSection).ToContainTextAsync("2 of 4");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-item='true']")).ToHaveCountAsync(4);

        submissions.Reader.TryRead(out (Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin) submitted).ShouldBeTrue();
        submitted.Origin.ShouldBe(ChatBotSurfaceOrigin.Ui);
        Commands.CorrectEmailProjectAssociation command = submitted.Command.ShouldBeOfType<Commands.CorrectEmailProjectAssociation>();
        command.AssociationId.ShouldBe(AssociationId);
        command.IntakeId.ShouldBe(IntakeId);
        command.PriorProjectId.ShouldBe(ProjectAlpha);
        command.TargetProjectId.ShouldBe(ProjectBeta);
        command.PredecessorAssociationId.ShouldBe(AssociationId);
        command.CorrectionRationale.ShouldBe("Wrong project association; metadata-only repair.");
        command.SourceVersion.ShouldBe(9);
        command.ExpectedRevision.ShouldBe(9);
        command.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 9));

        await AssertZeroAxeViolationsAsync(page, "CorrectionPropagation correcting (2 of 4)");

        // Phase 2: All 4 required stores acknowledge; refresh settles to Corrected and releases context block.
        Volatile.Write(ref phase, 2);
        await page.Locator("#association-refresh").ClickAsync();

        await Assertions.Expect(correctionSection).ToContainTextAsync("4 of 4");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-ai-blocked='true']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("[data-chatbot-correction-heading='true']")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("[data-chatbot-correction-history='true']")).ToContainTextAsync("2026");

        string bodyText = await page.Locator("body").InnerTextAsync();
        AssertMetadataOnly(bodyText);
        await AssertZeroAxeViolationsAsync(page, "CorrectionPropagation corrected (4 of 4)");
    }

    /// <summary>
    /// Verifies that a delayed correction surfaces the P2 incident, escalation owner/guidance, past failure
    /// attempt, and blocked context, then settles to completed on the same correction operation while preserving
    /// the P2 incident history.
    /// </summary>
    [Fact]
    public async Task CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance()
    {
        int completed = 0;
        DateTimeOffset startedAt = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                if (Volatile.Read(ref completed) == 0)
                {
                    ConfigureDelayed(status, startedAt);
                }
                else
                {
                    ConfigureCorrected(status, startedAt, includeIncident: true);
                }
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await OpenReviewAsync(context, fixture.BaseUri, AssociationId);

        string incidentId = new('f', 64);
        ILocator correctionSection = page.Locator(".chatbot-association-correction");
        ILocator historyPanel = page.Locator("[data-chatbot-correction-history='true']");

        await Assertions.Expect(page.Locator("[data-chatbot-correction-ai-blocked='true']")).ToBeVisibleAsync();
        await Assertions.Expect(correctionSection).ToContainTextAsync(OperationId);
        await Assertions.Expect(correctionSection).ToContainTextAsync("3 of 4");
        await Assertions.Expect(historyPanel).ToContainTextAsync(incidentId);
        await Assertions.Expect(page.Locator("[data-chatbot-correction-attempt='true']")).ToHaveCountAsync(1);
        await AssertZeroAxeViolationsAsync(page, "CorrectionPropagation delayed P2");

        Volatile.Write(ref completed, 1);
        await page.Locator("#association-refresh").ClickAsync();

        await Assertions.Expect(correctionSection).ToContainTextAsync(OperationId);
        await Assertions.Expect(correctionSection).ToContainTextAsync("4 of 4");
        await Assertions.Expect(page.Locator("[data-chatbot-correction-ai-blocked='true']")).ToHaveCountAsync(0);
        await Assertions.Expect(historyPanel).ToContainTextAsync(incidentId);

        string bodyText = await page.Locator("body").InnerTextAsync();
        AssertMetadataOnly(bodyText);
        await AssertZeroAxeViolationsAsync(page, "CorrectionPropagation completed after P2 delay");
    }

    /// <summary>
    /// Verifies that fail-closed correction dependencies block durable submission both via client-visible
    /// disabled reasons and via rejected server command responses without leaking restricted error payloads.
    /// </summary>
    [Fact]
    public async Task CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons()
    {
        int blockedSubmitCount = 0;
        DateTimeOffset startedAt = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

        // 1. Client-visible fail-closed dependency state disables submission and focuses validation summary.
        await using (RealRenderFixture disabledFixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                ConfigureReadyForCorrection(status, startedAt);
                status.DisabledActionReasonCodes = ["audit-unavailable", "projection-invalidation-unavailable"];
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref blockedSubmitCount),
        }))
        {
            await disabledFixture.InitializeAsync();
            disabledFixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

            await using IBrowserContext context = await disabledFixture.NewContextAsync();
            IPage page = await OpenReviewAsync(context, disabledFixture.BaseUri, AssociationId);

            await page.Locator(CorrectionTarget0Selector).ClickAsync();
            ILocator submitButton = page.Locator(CorrectionSubmitSelector);
            await Assertions.Expect(submitButton).ToHaveAttributeAsync("aria-disabled", "true");
            ILocator disabledReason = page.Locator("[data-chatbot-stable-id$='association-correction-submit'] .chatbot-governed-action__reason");
            await Assertions.Expect(disabledReason).ToHaveAttributeAsync("tabindex", "0");
            await Assertions.Expect(disabledReason).ToBeVisibleAsync();

            await submitButton.ClickAsync(new() { Force = true });
            await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync();
            Volatile.Read(ref blockedSubmitCount).ShouldBe(0);

            string bodyText = await page.Locator("body").InnerTextAsync();
            AssertMetadataOnly(bodyText);
            await AssertZeroAxeViolationsAsync(page, "CorrectionPropagation disabled fail-closed");
        }

        // 2. Server-side fail-closed refusal renders safe catalog feedback and strips restricted exception prose.
        int serverAttempts = 0;
        await using RealRenderFixture refusedFixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status => ConfigureReadyForCorrection(status, startedAt),
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref serverAttempts),
            SubmitOverride = (_, _, _) => Task.FromException<Generated.CommandSubmissionResponse>(
                new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                    "raw exception secret",
                    503,
                    "raw provider payload",
                    new Dictionary<string, IEnumerable<string>>(),
                    new Generated.ProblemDetails
                    {
                        Code = "dependency_degraded",
                        Message = "restricted server detail",
                        Retryable = true,
                        ClientAction = Generated.ProblemDetailsClientAction.RetryLater,
                    },
                    null)),
        });
        await refusedFixture.InitializeAsync();
        refusedFixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext refusedContext = await refusedFixture.NewContextAsync();
        IPage refusedPage = await OpenReviewAsync(refusedContext, refusedFixture.BaseUri, AssociationId);

        await refusedPage.Locator(CorrectionTarget0Selector).ClickAsync();
        await refusedPage.Locator(CorrectionSubmitSelector).ClickAsync();

        ILocator failureBanner = refusedPage.Locator("#association-review-failed");
        await Assertions.Expect(failureBanner).ToBeVisibleAsync();
        await Assertions.Expect(refusedPage.Locator("[data-chatbot-reconciliation-required='true']")).ToBeVisibleAsync();
        Volatile.Read(ref serverAttempts).ShouldBe(1);

        string refusedBody = await refusedPage.Locator("body").InnerTextAsync();
        refusedBody.ShouldNotContain("restricted server detail");
        refusedBody.ShouldNotContain("raw exception");
        AssertMetadataOnly(refusedBody);
        await AssertZeroAxeViolationsAsync(refusedPage, "CorrectionPropagation server refusal");
    }

    private static async Task<IPage> OpenReviewAsync(IBrowserContext context, string baseUri, string associationId)
    {
        await context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = "c=en|uic=en",
                Url = baseUri,
            },
        ]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        (await page.GotoAsync($"{baseUri}/association-review/{associationId}"))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("link[href='Hexalith.ChatBot.UI.styles.css']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Assertions.Expect(page.Locator(".chatbot-association-review__body")).ToHaveAttributeAsync("aria-busy", "false");
        return page;
    }

    private static void ConfigureReadyForCorrection(Generated.AssociationRoutingStatus status, DateTimeOffset at)
    {
        Generated.AssociationEvidenceReference sourceEvidence = new()
        {
            EvidenceReference = "association:source",
            EvidenceFingerprint = CaptureFingerprint,
            EvidenceKind = "ExplicitProjectIdentifier",
            VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
            RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
            FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
            ObservedAt = at,
        };

        status.AssociationId = AssociationId;
        status.IntakeId = IntakeId;
        status.CorrelationId = CorrelationId;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-01";
        status.LifecycleState = LifecycleState.Associated;
        status.Outcome = Generated.AssociationScoringOutcome.AutoAssociated;
        status.ThresholdBand = Generated.AssociationThresholdBand.Auto;
        status.ConfidenceScore = 0.92;
        status.SourceVersion = 9;
        status.CurrentProjectId = ProjectAlpha;
        status.DecisionEvidenceFingerprint = CaptureFingerprint;
        status.CorrectionTargetProjectIds = [ProjectBeta];
        status.Candidates = [];
        status.EvidenceRefs = [sourceEvidence];
        status.Exclusions = [];
        status.DisabledActionReasonCodes = [];
        status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = 9,
            CorrelationId = CorrelationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
    }

    private static void ConfigureCorrecting(Generated.AssociationRoutingStatus status, DateTimeOffset startedAt)
    {
        ConfigurePropagationBase(status, startedAt, sourceVersion: 10);
        status.LifecycleState = LifecycleState.Correcting;
        status.PropagationStatus = "correcting";
        status.IsCorrectedContextStale = true;
        status.PropagationProgressNumerator = 2;
        status.PropagationProgressDenominator = 4;
        status.ResponsibleOwnerRole = "operations";
        status.SafeNextAction = "wait-for-propagation";
        status.CorrectionProgress = new Generated.AssociationCorrectionProgress
        {
            SourceVersion = 10,
            StartedAtUtc = startedAt,
            Items =
            [
                Item('a', "association-routing", "success"),
                Item('b', "evidence-snapshot", "success"),
                Item('c', "operation-status", "outstanding"),
                Item('d', "ai-context-readiness", "outstanding"),
            ],
            Incidents = [],
        };
    }

    private static void ConfigureDelayed(Generated.AssociationRoutingStatus status, DateTimeOffset startedAt)
    {
        ConfigurePropagationBase(status, startedAt, sourceVersion: 10);
        status.LifecycleState = LifecycleState.CorrectionDelayed;
        status.PropagationStatus = "delayed";
        status.IsCorrectedContextStale = true;
        status.PropagationProgressNumerator = 3;
        status.PropagationProgressDenominator = 4;
        status.ResponsibleOwnerRole = "operations";
        status.SafeNextAction = "escalate-to-operations";
        Generated.AssociationCorrectionItem failedItem = Item('d', "ai-context-readiness", "failed");
        failedItem.Attempts =
        [
            new Generated.AssociationCorrectionAttempt
            {
                Revision = 9,
                StartedAtUtc = startedAt.AddMinutes(1),
                CompletedAtUtc = startedAt.AddMinutes(2),
                OldSourceVersion = 9,
                NewSourceVersion = 9,
                Outcome = "failed",
            },
        ];
        status.CorrectionProgress = new Generated.AssociationCorrectionProgress
        {
            SourceVersion = 9,
            StartedAtUtc = startedAt,
            Items =
            [
                Item('a', "association-routing", "success"),
                Item('b', "evidence-snapshot", "success"),
                Item('c', "operation-status", "success"),
                failedItem,
            ],
            Incidents =
            [
                new Generated.AssociationCorrectionIncident
                {
                    IncidentId = new string('f', 64),
                    Severity = "P2",
                    Revision = 9,
                    DelayedAtUtc = startedAt.AddMinutes(11),
                    ResponsibleOwnerRole = "operations",
                    SafeNextAction = "escalate-to-operations",
                },
            ],
        };
    }

    private static void ConfigureCorrected(
        Generated.AssociationRoutingStatus status,
        DateTimeOffset startedAt,
        bool includeIncident)
    {
        ConfigurePropagationBase(status, startedAt, sourceVersion: 11);
        status.LifecycleState = LifecycleState.Corrected;
        status.PropagationStatus = "complete";
        status.IsCorrectedContextStale = false;
        status.PropagationProgressNumerator = 4;
        status.PropagationProgressDenominator = 4;
        status.ResponsibleOwnerRole = "operations";
        status.SafeNextAction = "none";
        status.CorrectionProgress = new Generated.AssociationCorrectionProgress
        {
            SourceVersion = 10,
            StartedAtUtc = startedAt,
            CompletedAtUtc = startedAt.AddMinutes(12),
            Items =
            [
                Item('a', "association-routing", "success"),
                Item('b', "evidence-snapshot", "success"),
                Item('c', "operation-status", "success"),
                Item('d', "ai-context-readiness", "success"),
            ],
            Incidents = includeIncident
                ?
                [
                    new Generated.AssociationCorrectionIncident
                    {
                        IncidentId = new string('f', 64),
                        Severity = "P2",
                        Revision = 9,
                        DelayedAtUtc = startedAt.AddMinutes(11),
                        ResponsibleOwnerRole = "operations",
                        SafeNextAction = "escalate-to-operations",
                    },
                ]
                : [],
        };
    }

    private static void ConfigurePropagationBase(
        Generated.AssociationRoutingStatus status,
        DateTimeOffset startedAt,
        long sourceVersion)
    {
        status.AssociationId = AssociationId;
        status.IntakeId = IntakeId;
        status.OperationId = OperationId;
        status.CorrelationId = CorrelationId;
        status.SourceMailboxId = "mailbox-controlled-01";
        status.SourceConversationId = "conversation-01";
        status.SourceVersion = sourceVersion;
        status.CurrentProjectId = ProjectBeta;
        status.PriorProjectId = ProjectAlpha;
        status.CorrectedProjectId = ProjectBeta;
        status.PredecessorAssociationId = AssociationId;
        status.SupersedesAssociationId = AssociationId;
        status.SupersedingCorrectionId = $"{AssociationId}:correction:{sourceVersion}";
        status.DecisionEvidenceFingerprint = CaptureFingerprint;
        status.DetectedAt = startedAt;
        status.Candidates = [];
        status.EvidenceRefs = [];
        status.Exclusions = [];
        status.DisabledActionReasonCodes = [];
        status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
        {
            State = Generated.MailboxAssociationContextState.Current,
            SourceVersion = sourceVersion,
            CorrelationId = CorrelationId,
            NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
        };
    }

    private static Generated.AssociationCorrectionItem Item(char hexFill, string kind, string state)
        => new()
        {
            ItemId = new string(hexFill, 64),
            Kind = kind,
            Owner = "ChatBot",
            SourceVersion = 9,
            RequiredOutcome = "rebuild",
            State = state,
            Attempts = [],
        };

    private static void AssertMetadataOnly(string text)
    {
        foreach (string forbidden in new[]
        {
            "customer@example.com",
            "sender@example.test",
            "From:",
            "To:",
            "Authorization:",
            "Bearer ",
            "token=",
            "secret",
            "rawBody",
            "bodyPreview",
            "internetMessageHeaders",
            "raw provider payload",
            "raw exception",
            "stack trace",
            "raw email body",
            "raw addresses",
            "unauthorized project name",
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
