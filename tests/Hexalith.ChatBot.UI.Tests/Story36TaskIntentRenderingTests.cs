using System.Globalization;
using System.Net;

using Hexalith.ChatBot.UI.Components.Governed;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 3.6 UI component rendering and off-surface redaction parity tests covering AC4, AC5, AC6, and AC7 in EN and FR.
/// </summary>
public sealed class Story36TaskIntentRenderingTests
{
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 12, 31, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en-US", "informational", "informational", "Informational", "Review intent evidence")]
    [InlineData("en-US", "actionable", "request-information", "Request information", "Review intent evidence")]
    [InlineData("en-US", "actionable", "request-action", "Request action", "Review intent evidence")]
    [InlineData("en-US", "actionable", "request-decision", "Request decision", "Review intent evidence")]
    [InlineData("fr-FR", "informational", "informational", "Informatif", "Examiner les preuves d’intention")]
    [InlineData("fr-FR", "actionable", "request-information", "Demander des informations", "Examiner les preuves d’intention")]
    [InlineData("fr-FR", "actionable", "request-action", "Demander une action", "Examiner les preuves d’intention")]
    [InlineData("fr-FR", "actionable", "request-decision", "Demander une décision", "Examiner les preuves d’intention")]
    public async Task BadgeShouldDistinguishInformationalAndEveryActionableKindWithoutImpliedRiskOrApproval(
        string cultureName,
        string kind,
        string category,
        string expectedCategoryLabel,
        string expectedReviewLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ProjectConversationItemClassificationModel classification = new(
            kind,
            "chatbot.task-intent-detector.m0.v1",
            0.88,
            $"task_intent_classified_{category.Replace("-", "_", StringComparison.Ordinal)}",
            ["intent:offset:001"],
            "metadata_only")
        {
            IntentCategory = category,
            EvaluationState = "classified",
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
            DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
            EvaluatedAtUtc = BaseTimeUtc,
            SafeGuidanceCode = category == "informational"
                ? "intent_guidance_informational_only"
                : "intent_guidance_actionable_governed_review",
        };
        ProjectConversationDetectedIntentModel? intent = kind == "actionable"
            ? new ProjectConversationDetectedIntentModel($"intent:{category}", category, ["intent:offset:001"], "review-intent-evidence", "task_intent_classified", "metadata_only")
            : null;

        string html = await RenderBadgeAsync(classification, intent, cultureName, wireReviewCallback: true);

        html.ShouldContain($"data-chatbot-classification=\"{kind}\"");
        html.ShouldContain($"data-chatbot-intent-category=\"{category}\"");
        html.ShouldContain(expectedCategoryLabel);
        html.ShouldContain(expectedReviewLabel);
        html.ShouldContain("data-chatbot-intent-review-trigger=\"true\"");
        html.ShouldContain("data-chatbot-classification-non-authority=\"true\"");
        html.ShouldContain("chatbot.task-intent-detector.m0.v1");

        // AC4: Never label the item low-risk, approved, executable, or completed.
        html.ShouldNotContain("low-risk", Case.Insensitive);
        html.ShouldNotContain("approved", Case.Insensitive);
        html.ShouldNotContain("executable", Case.Insensitive);
        html.ShouldNotContain("completed", Case.Insensitive);
        html.ShouldNotContain("faible risque", Case.Insensitive);
        html.ShouldNotContain("approuvé", Case.Insensitive);
        html.ShouldNotContain("exécutable", Case.Insensitive);
    }

    [Theory]
    [InlineData("en-US", "low-confidence", "indeterminate", "Low confidence — manual review")]
    [InlineData("en-US", "conflicting-evidence", "indeterminate", "Conflicting evidence — manual review")]
    [InlineData("en-US", "source-version-mismatch", "failure", "Source version mismatch")]
    [InlineData("en-US", "malformed-offsets", "failure", "Malformed evidence offsets")]
    [InlineData("en-US", "detector-failure", "failure", "Detector failure — manual review")]
    [InlineData("en-US", "detector-unavailable", "failure", "Detector unavailable — manual review")]
    [InlineData("en-US", "provider-unavailable", "failure", "AI provider unavailable — manual review")]
    [InlineData("fr-FR", "low-confidence", "indeterminate", "Confiance faible — revue manuelle")]
    [InlineData("fr-FR", "conflicting-evidence", "indeterminate", "Preuves contradictoires — revue manuelle")]
    [InlineData("fr-FR", "source-version-mismatch", "failure", "Décalage de version de source")]
    [InlineData("fr-FR", "malformed-offsets", "failure", "Positions de preuve invalides")]
    [InlineData("fr-FR", "detector-failure", "failure", "Erreur du détecteur — revue manuelle")]
    [InlineData("fr-FR", "detector-unavailable", "failure", "Détecteur indisponible — revue manuelle")]
    [InlineData("fr-FR", "provider-unavailable", "failure", "Fournisseur IA indisponible — revue manuelle")]
    public async Task BadgeShouldRenderTypedIndeterminateAndFailureStatesWithoutActionableAutomation(
        string cultureName,
        string evaluationState,
        string expectedPosture,
        string expectedStateText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluationState);
        ProjectConversationItemClassificationModel classification = new(
            "informational",
            "chatbot.task-intent-detector.m0.v1",
            expectedPosture == "indeterminate" ? 0.45 : 0.0,
            $"task_intent_{evaluationState.Replace("-", "_", StringComparison.Ordinal)}",
            [],
            expectedPosture == "indeterminate" ? "metadata_only" : "unavailable")
        {
            IntentCategory = null,
            EvaluationState = evaluationState,
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
            DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
            EvaluatedAtUtc = BaseTimeUtc,
        };

        string html = await RenderBadgeAsync(classification, detectedIntent: null, cultureName, wireReviewCallback: true);

        html.ShouldContain($"data-chatbot-classification-posture=\"{expectedPosture}\"");
        html.ShouldContain($"data-chatbot-classification-state=\"{evaluationState}\"");
        html.ShouldContain("data-chatbot-intent-category=\"none\"");
        html.ShouldContain(expectedStateText);
        html.ShouldNotContain("chatbot-conversation-classification__intent");
    }

    [Theory]
    [InlineData("en-US", "Intent evidence review", "Read-only evidence inspection")]
    [InlineData("fr-FR", "Revue des preuves d’intention", "Inspection des preuves en lecture seule")]
    public async Task ReadOnlyEvidenceReviewPanelShouldHighlightValidatedOffsetsAndOmitProposalControls(
        string cultureName,
        string expectedTitle,
        string expectedReadOnlyNotice)
    {
        const string sourceBody = "Team update: Please approve the Q3 budget revision before Friday.";
        int start = sourceBody.IndexOf("Please approve", StringComparison.Ordinal);
        int end = start + "Please approve".Length;
        ProjectConversationItemModel item = SampleItem(
            sourceContentState: "available",
            body: sourceBody,
            classification: new ProjectConversationItemClassificationModel(
                "actionable",
                "chatbot.task-intent-detector.m0.v1",
                0.89,
                "task_intent_classified_request_decision",
                ["intent:offset:decision:001"],
                "metadata_only")
            {
                IntentCategory = "request-decision",
                EvaluationState = "classified",
                DetectorVersion = "chatbot.task-intent-detector.m0.v1",
                DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
                EvaluatedAtUtc = BaseTimeUtc,
                SourceMessageId = "graph-msg-001",
                SourceMessageVersion = 4,
                EvidenceVersion = 4,
                SourceProvenance = "m365-mailbox-intake",
                RetentionClass = "collaboration_input",
                CorrelationId = "corr-001",
                EvidenceOffsets =
                [
                    new ProjectConversationIntentEvidenceModel("intent:offset:decision:001", start, end, "permitted", "Please approve"),
                ],
                SafeGuidanceCode = "intent_guidance_actionable_governed_review",
            });

        string html = await RenderPanelAsync(item, cultureName);

        html.ShouldContain("data-chatbot-intent-evidence-panel=\"read-only\"");
        html.ShouldContain("data-chatbot-intent-source-channel=\"authoritative\"");
        html.ShouldContain("data-chatbot-intent-derived-channel=\"derived\"");
        html.ShouldContain("data-chatbot-intent-full-source=\"permitted\"");
        html.ShouldContain("data-chatbot-intent-off-surface-redaction=\"Available\"");
        html.ShouldContain("data-chatbot-off-surface-kind=\"EvidenceCopy\"");
        html.ShouldContain("aria-label=\"");
        html.ShouldContain("aria-describedby=\"chatbot-intent-evidence-panel-email-item-001-description\"");
        html.ShouldContain("data-chatbot-intent-highlight=\"true\"");
        html.ShouldContain($"data-chatbot-intent-offset=\"{start}:{end}\"");
        html.ShouldContain(">Please approve</mark>");
        html.ShouldContain(expectedTitle);
        html.ShouldContain(expectedReadOnlyNotice);
        html.ShouldContain("chatbot.task-intent-detector.m0.v1");
        html.ShouldContain("chatbot.task-intent-detector.artifact.m0.v1");
        html.ShouldContain("<time");
        html.ShouldNotContain("Convert to AI action proposal", Case.Insensitive);
        html.ShouldNotContain("ProposeAIAction", Case.Insensitive);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public async Task RedactedItemShouldSuppressRestrictedContentAcrossDomAriaAndAllFiveOffSurfaceContracts(string cultureName)
    {
        const string restrictedCanary = "RESTRICTED-SOURCE-CANARY-8821";
        ProjectConversationItemModel item = SampleItem(
            sourceContentState: "redacted",
            body: $"Please approve {restrictedCanary} immediately.",
            redactionState: "redacted",
            classification: new ProjectConversationItemClassificationModel(
                "informational",
                "chatbot.task-intent-detector.m0.v1",
                0.0,
                "task_intent_source_redacted",
                [],
                "redacted")
            {
                IntentCategory = null,
                EvaluationState = "redacted",
                DetectorVersion = "chatbot.task-intent-detector.m0.v1",
                DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
                EvaluatedAtUtc = BaseTimeUtc,
                SourceMessageId = restrictedCanary,
                EvidenceOffsets =
                [
                    new ProjectConversationIntentEvidenceModel("intent:offset:secret", 0, 14, "redacted", restrictedCanary),
                ],
                SafeGuidanceCode = "intent_guidance_redacted_restricted",
            });

        string panelHtml = await RenderPanelAsync(item, cultureName);
        panelHtml.ShouldNotContain(restrictedCanary);
        panelHtml.ShouldContain("data-chatbot-intent-source-redacted=\"true\"");
        panelHtml.ShouldContain("data-chatbot-intent-off-surface-redaction=\"Redacted\"");
        panelHtml.ShouldContain("data-chatbot-off-surface-kind=\"EvidenceCopy\"");
        panelHtml.ShouldNotContain("data-chatbot-intent-highlight=\"true\"");

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            using ServiceProvider provider = BuildServices(cultureName);
            ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
            ChatBotCultureFormatter formatter = provider.GetRequiredService<ChatBotCultureFormatter>();
            ChatBotIntentOffSurfaceProjection projection = ChatBotIntentOffSurfaceProjection.Create(item, uiText, formatter);

            projection.IsSourcePermitted.ShouldBeFalse();
            projection.PermittedSourceText.ShouldBeNull();
            projection.ValidatedOffsets.ShouldBeEmpty();
            projection.VisibleSummaryText.ShouldNotContain(restrictedCanary);
            projection.AccessibleDescription.ShouldNotContain(restrictedCanary);

            foreach (ChatBotOffSurfaceAffordanceKind kind in Enum.GetValues<ChatBotOffSurfaceAffordanceKind>())
            {
                ChatBotOffSurfaceAffordanceContract contract = projection.BuildContract(kind, uiText, [restrictedCanary]);
                contract.IsSafeForOffSurfaceUse.ShouldBeTrue($"Off-surface {kind} must stay safe in {cultureName}.");
                contract.RedactionState.ShouldBe(ChatBotOffSurfaceRedactionState.Redacted);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public async Task EmailItemWithoutIntentReviewHandlerShouldOmitDeadReviewButtonAndBadgeShouldFollowPosture()
    {
        ProjectConversationItemClassificationModel mismatchedKindClassification = new(
            "informational",
            "chatbot.task-intent-detector.m0.v1",
            0.88,
            "task_intent_classified_request_action",
            ["intent:offset:001"],
            "metadata_only")
        {
            IntentCategory = "request-action",
            EvaluationState = "classified",
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
        };
        string badgeHtml = await RenderBadgeAsync(mismatchedKindClassification, detectedIntent: null, "en-US", wireReviewCallback: false);
        badgeHtml.ShouldContain("data-chatbot-classification-posture=\"actionable\"");
        badgeHtml.ShouldContain(">Actionable<");
        badgeHtml.ShouldContain(">actionable<");
        badgeHtml.ShouldNotContain("data-chatbot-intent-review-trigger=\"true\"");

        ProjectConversationItemModel email = SampleItem("available", "Please update the tracker.", mismatchedKindClassification);
        string emailHtml = await RenderEmailItemAsync(email, "en-US", wireIntentReviewCallback: false);
        emailHtml.ShouldNotContain("data-chatbot-intent-review-trigger=\"true\"");
    }

    [Fact]
    public async Task ProjectionShouldRejectNonPermittedDriftedAndPlaceholderOffsetsAndRespectCorrectingLifecycle()
    {
        const string sourceBody = "Please update [SUPPRESSED] and ***REDACTED*** now. Please approve budget.";
        int approveStart = sourceBody.IndexOf("Please approve", StringComparison.Ordinal);
        int suppressedStart = sourceBody.IndexOf("[SUPPRESSED]", StringComparison.Ordinal);
        int starredStart = sourceBody.IndexOf("***REDACTED***", StringComparison.Ordinal);

        ProjectConversationItemClassificationModel classification = new(
            "actionable",
            "chatbot.task-intent-detector.m0.v1",
            0.89,
            "task_intent_classified_request_decision",
            ["intent:offset:valid"],
            "metadata_only")
        {
            IntentCategory = "request-decision",
            EvaluationState = "classified",
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
            EvidenceOffsets =
            [
                new ProjectConversationIntentEvidenceModel("intent:offset:unavailable", approveStart, approveStart + 14, "unavailable", null),
                new ProjectConversationIntentEvidenceModel("intent:offset:meta", approveStart, approveStart + 14, "metadata_only", null),
                new ProjectConversationIntentEvidenceModel("intent:offset:drift", approveStart, approveStart + 14, "permitted", "Different text"),
                new ProjectConversationIntentEvidenceModel("intent:offset:suppressed", suppressedStart, suppressedStart + 12, "permitted", "[SUPPRESSED]"),
                new ProjectConversationIntentEvidenceModel("intent:offset:starred", starredStart, starredStart + 14, "permitted", "***REDACTED***"),
                new ProjectConversationIntentEvidenceModel("intent:offset:valid", approveStart, approveStart + 14, "permitted", "Please approve"),
            ],
        };

        ProjectConversationItemModel item = SampleItem("available", sourceBody, classification);
        using ServiceProvider provider = BuildServices("en-US");
        ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
        ChatBotCultureFormatter formatter = provider.GetRequiredService<ChatBotCultureFormatter>();

        ChatBotIntentOffSurfaceProjection projection = ChatBotIntentOffSurfaceProjection.Create(item, uiText, formatter);
        projection.IsSourcePermitted.ShouldBeTrue();
        ProjectConversationIntentEvidenceModel only = projection.ValidatedOffsets.ShouldHaveSingleItem();
        only.EvidenceReference.ShouldBe("intent:offset:valid");
        only.Excerpt.ShouldBe("Please approve");

        // Correcting lifecycle must suppress source availability identically to ChatBotEmailOffSurfaceProjection.
        ProjectConversationItemModel correcting = item with { LifecycleState = "Correcting" };
        ChatBotIntentOffSurfaceProjection correctingProjection = ChatBotIntentOffSurfaceProjection.Create(correcting, uiText, formatter);
        correctingProjection.IsSourcePermitted.ShouldBeFalse();
        correctingProjection.ValidatedOffsets.ShouldBeEmpty();

        // Source redacted with classification still metadata_only must display redacted in panel metadata too.
        ProjectConversationItemModel sourceRedacted = item with { SourceContentState = "redacted" };
        string redactedPanelHtml = await RenderPanelAsync(sourceRedacted, "en-US");
        redactedPanelHtml.ShouldContain("data-chatbot-intent-posture=\"redacted\"");
        redactedPanelHtml.ShouldContain(">redacted<");
        redactedPanelHtml.ShouldNotContain(">metadata_only<");
    }

    [Fact]
    public void ReducerShouldApplyClassificationSafetyDowngradeImmediatelyUnderPreserveReadingPosition()
    {
        ProjectConversationItemClassificationModel initialClassification = new(
            "actionable",
            "chatbot.task-intent-detector.m0.v1",
            0.89,
            "task_intent_classified_request_decision",
            ["intent:offset:001"],
            "metadata_only")
        {
            IntentCategory = "request-decision",
            EvaluationState = "classified",
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
        };
        ProjectConversationItemClassificationModel downgradedClassification = new(
            "informational",
            "chatbot.task-intent-detector.m0.v1",
            0.0,
            "task_intent_source_version_mismatch",
            [],
            "unavailable")
        {
            IntentCategory = null,
            EvaluationState = "source-version-mismatch",
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
        };

        ProjectConversationItemModel existingItem = SampleItem("available", "Please approve.", initialClassification);
        ProjectConversationModel existingConversation = new(
            "project-alpha",
            "Project Alpha",
            "tenant-alpha",
            "Current",
            "Associated",
            [existingItem],
            null,
            false,
            25,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation.v1",
            "corr-1",
            "none");
        ProjectConversationState initialState = new(false, existingConversation, null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>([existingItem.ItemId], StringComparer.Ordinal),
        };

        ProjectConversationItemModel newerItem = SampleItem("available", "Newer FYI.", initialClassification) with { ItemId = "email-item-002", SourceVersion = 5 };
        ProjectConversationItemModel downgradedItem = existingItem with { Classification = downgradedClassification };
        ProjectConversationModel incomingConversation = existingConversation with { Items = [newerItem, downgradedItem] };

        ProjectConversationState reduced = ProjectConversationReducers.ReduceLoaded(
            initialState,
            new ProjectConversationLoadedAction(incomingConversation, RequestedProjectId: "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        reduced.PendingUpdatesConversation.ShouldBeNull();
        reduced.PendingNewItemCount.ShouldBe(0);
        reduced.Conversation.ShouldNotBeNull();
        ProjectConversationItemModel rendered = reduced.Conversation!.Items.Single(i => i.ItemId == existingItem.ItemId);
        rendered.Classification!.EvaluationState.ShouldBe("source-version-mismatch");
    }

    private static ProjectConversationItemModel SampleItem(
        string sourceContentState,
        string? body,
        ProjectConversationItemClassificationModel classification,
        string redactionState = "metadata_only")
        => new(
            "email-item-001",
            "EmailDerived",
            "Mailbox",
            "Alice Example",
            BaseTimeUtc,
            "Associated",
            "auto",
            0.94,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "mailbox-001",
            "graph-msg-001",
            "<msg@contoso.test>",
            "conv-001",
            "thread-001",
            BaseTimeUtc,
            BaseTimeUtc.AddMinutes(-1),
            BaseTimeUtc.AddMinutes(-2),
            "UTC",
            "Microsoft 365 mailbox",
            "m365-mailbox-intake",
            redactionState,
            "collaboration_input",
            "chatbot.project-conversation-item.v1",
            4,
            "corr-001",
            "project-alpha",
            "Project Alpha",
            null,
            "none",
            null, null, null, null, null, null, null, null, [], null,
            null, null, null, null, null, null, null, null, null, null, null, null, [], null,
            null, null, null, null, null, null, null, [],
            null, null, null, null, null, null, null, null, null, null, null, null, null, [], [], [],
            null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            null, [], null, [], null, null, null, [], [], [], [], null, null, null, null, null, null, null,
            null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, null, null, null, null,
            Classification: classification)
        {
            SourceContentState = sourceContentState,
            EmailSubjectContext = "Q3 budget review",
            EmailBodyContext = body,
        };

    private static ServiceProvider BuildServices(string cultureName)
    {
        CultureInfo target = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = target;
        CultureInfo.CurrentUICulture = target;

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddFluentUIComponents();
        _ = services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        _ = services.AddSingleton<ChatBotAnnouncementDeduplicationState>();
        _ = services.AddSingleton<ChatBotCultureFormatter>();
        _ = services.AddSingleton<ChatBotUiTextLocalizer>();
        return services.BuildServiceProvider();
    }

    private static async Task<string> RenderBadgeAsync(
        ProjectConversationItemClassificationModel classification,
        ProjectConversationDetectedIntentModel? detectedIntent,
        string cultureName,
        bool wireReviewCallback)
    {
        CultureInfo prev = CultureInfo.CurrentCulture;
        CultureInfo prevUi = CultureInfo.CurrentUICulture;
        try
        {
            using ServiceProvider provider = BuildServices(cultureName);
            HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
            await using (renderer.ConfigureAwait(false))
            {
                Dictionary<string, object?> parameters = new()
                {
                    [nameof(ChatBotConversationItemClassificationBadge.ItemId)] = "email-item-001",
                    [nameof(ChatBotConversationItemClassificationBadge.Classification)] = classification,
                    [nameof(ChatBotConversationItemClassificationBadge.DetectedIntent)] = detectedIntent,
                };
                if (wireReviewCallback)
                {
                    parameters[nameof(ChatBotConversationItemClassificationBadge.OnReviewEvidenceRequested)] =
                        EventCallback.Factory.Create(new object(), static () => { });
                }

                string raw = await renderer.Dispatcher.InvokeAsync(async () =>
                {
                    HtmlRootComponent output = await renderer
                        .RenderComponentAsync<ChatBotConversationItemClassificationBadge>(ParameterView.FromDictionary(parameters))
                        .ConfigureAwait(false);
                    return output.ToHtmlString();
                }).ConfigureAwait(false);
                return WebUtility.HtmlDecode(raw);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = prev;
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    private static async Task<string> RenderPanelAsync(ProjectConversationItemModel item, string cultureName)
    {
        CultureInfo prev = CultureInfo.CurrentCulture;
        CultureInfo prevUi = CultureInfo.CurrentUICulture;
        try
        {
            using ServiceProvider provider = BuildServices(cultureName);
            HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
            await using (renderer.ConfigureAwait(false))
            {
                Dictionary<string, object?> parameters = new()
                {
                    [nameof(ChatBotIntentEvidenceReviewPanel.Item)] = item,
                };

                string raw = await renderer.Dispatcher.InvokeAsync(async () =>
                {
                    HtmlRootComponent output = await renderer
                        .RenderComponentAsync<ChatBotIntentEvidenceReviewPanel>(ParameterView.FromDictionary(parameters))
                        .ConfigureAwait(false);
                    return output.ToHtmlString();
                }).ConfigureAwait(false);
                return WebUtility.HtmlDecode(raw);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = prev;
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    private static async Task<string> RenderEmailItemAsync(
        ProjectConversationItemModel item,
        string cultureName,
        bool wireIntentReviewCallback)
    {
        CultureInfo prev = CultureInfo.CurrentCulture;
        CultureInfo prevUi = CultureInfo.CurrentUICulture;
        try
        {
            using ServiceProvider provider = BuildServices(cultureName);
            HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
            await using (renderer.ConfigureAwait(false))
            {
                Dictionary<string, object?> parameters = new()
                {
                    [nameof(ChatBotEmailConversationItem.Item)] = item,
                };
                if (wireIntentReviewCallback)
                {
                    parameters[nameof(ChatBotEmailConversationItem.OnIntentReviewRequested)] =
                        EventCallback.Factory.Create<ProjectConversationItemModel>(new object(), static _ => { });
                }

                string raw = await renderer.Dispatcher.InvokeAsync(async () =>
                {
                    HtmlRootComponent output = await renderer
                        .RenderComponentAsync<ChatBotEmailConversationItem>(ParameterView.FromDictionary(parameters))
                        .ConfigureAwait(false);
                    return output.ToHtmlString();
                }).ConfigureAwait(false);
                return WebUtility.HtmlDecode(raw);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = prev;
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    private sealed class NoOpJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }
}
