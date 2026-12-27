using System.Globalization;
using System.Net;
using System.Reflection;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.UI.Components.Governed;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 3.2 independent UI rendering and off-surface parity tests for the associated-email concern of FR22
/// (AC2, AC3, AC4, AC5, AC6, AC7). Executes without participant, attachment, decision, approval, failure, or AI fixtures.
/// </summary>
public sealed class Story32AssociatedEmailRenderingTests
{
    private static readonly DateTimeOffset ReceivedAtUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CapturedAtUtc = new(2026, 6, 15, 9, 31, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en", "Authoritative source evidence", "Expanded", "Sender", "Recipients", "Subject")]
    [InlineData("fr", "Preuve source faisant autorité", "Développé", "Expéditeur", "Destinataires", "Objet")]
    public async Task EmailItemShouldRenderPermittedContentExpandedSourceEvidenceFreshnessAndSelectiveMonospace(
        string language,
        string expectedEvidenceHeading,
        string expectedExpandedText,
        string expectedSenderLabel,
        string expectedRecipientsLabel,
        string expectedSubjectLabel)
    {
        ProjectConversationItemModel email = EmailItem(
            contentState: "available",
            freshness: "fresh",
            senderDisplay: "Alice Example",
            recipients: ["Project Team (to)", "Bob Reviewer (cc)"],
            subject: "Q3 architecture confirmation",
            body: "Confirmed schedule for Friday deployment.");

        string html = await RenderComponentAsync<ChatBotEmailConversationItem>(
            language,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotEmailConversationItem.Item)] = email,
                [nameof(ChatBotEmailConversationItem.IdScope)] = "story32",
            });

        html.ShouldContain("data-chatbot-conversation-item-kind=\"EmailDerived\"");
        html.ShouldContain("data-chatbot-email-content-state=\"available\"");
        html.ShouldContain("data-chatbot-email-source-evidence=\"authoritative\"");
        html.ShouldContain("aria-expanded=\"true\"");
        html.ShouldContain("aria-controls=\"email-evidence-region-01ARZ3NDEKTSV4RRFFQ69G5FAV-story32\"");
        html.ShouldContain("id=\"email-evidence-region-01ARZ3NDEKTSV4RRFFQ69G5FAV-story32\"");
        html.ShouldContain("data-chatbot-evidence-freshness=\"fresh\"");
        html.ShouldContain(expectedEvidenceHeading);
        html.ShouldContain(expectedExpandedText);
        html.ShouldContain(expectedSenderLabel);
        html.ShouldContain("Alice Example");
        html.ShouldContain(expectedRecipientsLabel);
        html.ShouldContain("Project Team (to), Bob Reviewer (cc)");
        html.ShouldContain(expectedSubjectLabel);
        html.ShouldContain("Q3 architecture confirmation");
        html.ShouldContain("Confirmed schedule for Friday deployment.");
        html.ShouldContain("Europe/Paris");
        html.ShouldContain("2026-06-15 09:31:00Z");
        html.ShouldContain("<code class=\"chatbot-code\">01ARZ3NDEKTSV4RRFFQ69G5FAV</code>");
        html.ShouldNotContain("<code class=\"chatbot-code\">Microsoft 365 mailbox</code>");
        html.ShouldNotContain("<code class=\"chatbot-code\">Alice Example</code>");
        html.ShouldNotContain("<code class=\"chatbot-code\">Q3 architecture confirmation</code>");

        // Accessible description must be visually hidden so available email body is not duplicated visibly.
        html.ShouldContain("id=\"email-description-01ARZ3NDEKTSV4RRFFQ69G5FAV-story32\" class=\"chatbot-visually-hidden\"");

        // Disclosure live region must stay mounted prior to the first toggle so screen readers announce changes reliably.
        html.ShouldContain("role=\"status\" aria-live=\"polite\" aria-atomic=\"true\"");
    }

    [Theory]
    [InlineData("en", "redacted", "redacted", "Source content redacted", true)]
    [InlineData("en", "unauthorized", "unauthorized", "Source content restricted", true)]
    [InlineData("en", "audit-only", "audit_only", "Retained for audit only", true)]
    [InlineData("en", "stale", "metadata_only", "Source context stale", false)]
    [InlineData("en", "unavailable", "metadata_only", "Source content unavailable", false)]
    [InlineData("fr", "redacted", "redacted", "Contenu source expurgé", true)]
    [InlineData("fr", "unauthorized", "unauthorized", "Contenu source restreint", true)]
    [InlineData("fr", "audit-only", "audit_only", "Conservé uniquement pour l’audit", true)]
    [InlineData("fr", "stale", "metadata_only", "Contexte source obsolète", false)]
    [InlineData("fr", "unavailable", "metadata_only", "Contenu source indisponible", false)]
    public async Task RestrictedEmailStatesShouldApplyIdenticalRedactionAcrossVisibleMarkupAccessibilityAndOffSurfaceContracts(
        string language,
        string contentState,
        string redactionState,
        string expectedHeadline,
        bool expectProviderIdSuppressed)
    {
        const string restrictedBody = "CONFIDENTIAL-BODY-MARKER";
        const string restrictedSubject = "CONFIDENTIAL-SUBJECT-MARKER";
        const string restrictedSender = "confidential-sender@contoso.test";
        const string restrictedProviderId = "graph-secret-provider-id";

        ProjectConversationItemModel email = EmailItem(
            contentState: contentState,
            redactionState: redactionState,
            freshness: "stale",
            senderDisplay: restrictedSender,
            recipients: ["confidential-recipient@contoso.test"],
            subject: restrictedSubject,
            body: restrictedBody,
            providerMessageId: restrictedProviderId);

        string html = await RenderComponentAsync<ChatBotEmailConversationItem>(
            language,
            new Dictionary<string, object?>
            {
                [nameof(ChatBotEmailConversationItem.Item)] = email,
                [nameof(ChatBotEmailConversationItem.IdScope)] = "restricted",
            });

        html.ShouldContain($"data-chatbot-email-content-state=\"{contentState}\"");
        html.ShouldContain(expectedHeadline);
        html.ShouldNotContain(restrictedBody);
        html.ShouldNotContain(restrictedSubject);
        html.ShouldNotContain(restrictedSender);
        html.ShouldNotContain("confidential-recipient@contoso.test");

        if (expectProviderIdSuppressed)
        {
            html.ShouldNotContain(restrictedProviderId);
        }
        else
        {
            html.ShouldContain(restrictedProviderId);
        }

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(language);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            ServiceProvider provider = CreateProvider();
            await using var providerLifetime = provider.ConfigureAwait(false);
            ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
            ChatBotEmailOffSurfaceProjection projection = ChatBotEmailOffSurfaceProjection.Create(email, uiText);

            string[] restrictedMarkers = [restrictedBody, restrictedSubject, restrictedSender, "confidential-recipient@contoso.test"];
            ChatBotOffSurfaceAffordanceKind[] kinds =
            [
                ChatBotOffSurfaceAffordanceKind.CopyToClipboard,
                ChatBotOffSurfaceAffordanceKind.DownloadTranscript,
                ChatBotOffSurfaceAffordanceKind.Export,
                ChatBotOffSurfaceAffordanceKind.ReadAloud,
                ChatBotOffSurfaceAffordanceKind.EvidenceCopy,
            ];

            foreach (ChatBotOffSurfaceAffordanceKind kind in kinds)
            {
                ChatBotOffSurfaceAffordanceContract contract = projection.BuildContract(kind, restrictedMarkers);
                contract.IsSafeForOffSurfaceUse.ShouldBeTrue($"{language}/{contentState}/{kind}");
                contract.ContainsRestrictedSourceText.ShouldBeFalse();
                contract.OffSurfaceText.ShouldBe(projection.VisibleSummaryText);
                contract.AccessibleDescription.ShouldBe(projection.VisibleSummaryText);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public async Task MixedActorConversationShouldAttributeEveryActorClassAndPreventSystemDecisionsFromResemblingHumanChat()
    {
        ProjectConversationItemModel[] items =
        [
            EmailItem(itemId: "item-human", actorKind: "HumanUser", actorLabel: "Jane Contributor", contentState: "metadata-only"),
            EmailItem(itemId: "item-external", actorKind: "Mailbox", actorLabel: "External sender", contentState: "metadata-only", isExternalSender: true),
            EmailItem(itemId: "item-mailbox", actorKind: "Mailbox", actorLabel: "Mailbox intake", contentState: "metadata-only"),
            EmailItem(itemId: "item-worker", actorKind: "BackgroundWorker", actorLabel: "Association worker", contentState: "metadata-only"),
            EmailItem(itemId: "item-cli", actorKind: "Cli", actorLabel: "Operator CLI", contentState: "metadata-only"),
            EmailItem(itemId: "item-mcp", actorKind: "Mcp", actorLabel: "MCP adapter", contentState: "metadata-only"),
            EmailItem(itemId: "item-ai", actorKind: "AiActor", actorLabel: "Governed AI", contentState: "metadata-only"),
            EmailItem(itemId: "item-system", actorKind: "SystemDecision", actorLabel: "Association policy", contentState: "metadata-only", decisionLabel: "Auto-associated"),
        ];

        string html = await RenderComponentAsync<ChatBotConversationStream>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotConversationStream.Items)] = items,
                [nameof(ChatBotConversationStream.IdScope)] = "mixed",
            });

        html.ShouldContain("data-chatbot-actor-category=\"HumanUser\"");
        html.ShouldContain("data-chatbot-actor-category=\"ExternalParty\"");
        html.ShouldContain("data-chatbot-actor-category=\"MailboxEvent\"");
        html.ShouldContain("data-chatbot-actor-category=\"BackgroundWorker\"");
        html.ShouldContain("data-chatbot-actor-category=\"Cli\"");
        html.ShouldContain("data-chatbot-actor-category=\"Mcp\"");
        html.ShouldContain("data-chatbot-actor-category=\"AiActor\"");
        html.ShouldContain("chatbot-email-conversation-item__decision");
    }

    [Theory]
    [InlineData("Proposed", "wait-for-projection", "Projection pending")]
    [InlineData("Correcting", "wait-for-propagation", "Correcting")]
    [InlineData("Failed", "retry-later", "Degraded source state")]
    [InlineData("Rejected", "linked-successor", "Terminal state")]
    public async Task EmailItemShouldConveyLiveEntryStatesWithVisibleTextAndSafeNextAction(
        string lifecycleState,
        string safeNextAction,
        string expectedStateText)
    {
        ProjectConversationItemModel email = EmailItem(
            lifecycleState: lifecycleState,
            safeNextAction: safeNextAction,
            contentState: "metadata-only");

        string html = await RenderComponentAsync<ChatBotEmailConversationItem>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotEmailConversationItem.Item)] = email,
                [nameof(ChatBotEmailConversationItem.IdScope)] = "state",
            });

        html.ShouldContain($"data-chatbot-email-lifecycle-state=\"{lifecycleState}\"");
        html.ShouldContain(expectedStateText);
        html.ShouldContain(safeNextAction);
    }

    [Fact]
    public async Task NonEmailFr22ConcernsAloneShouldNotSatisfyAssociatedEmailAssertions()
    {
        ProjectConversationItemModel baseItem = EmailItem(contentState: "metadata-only");
        ProjectConversationItemModel[] nonEmailItems =
        [
            baseItem with { ItemId = "item-part", Kind = "Participant", ParticipantDisplayKind = "InternalParticipant", ParticipantStatus = "Resolved" },
            baseItem with { ItemId = "item-att", Kind = "Attachment", AttachmentDisplayName = "spec.pdf", AttachmentCaptureStatus = "Captured" },
            baseItem with { ItemId = "item-dec", Kind = "SystemDecision", DecisionKind = "Associate" },
            baseItem with { ItemId = "item-app", Kind = "ApprovalEvent", ApprovalStatus = "pending" },
            baseItem with { ItemId = "item-fail", Kind = "FailureState", FailureStatus = "retryable" },
            baseItem with { ItemId = "item-ai", Kind = "AiOutcome", AiOutcomeStatus = "Proposed" },
        ];

        string html = await RenderComponentAsync<ChatBotConversationStream>(
            "en",
            new Dictionary<string, object?>
            {
                [nameof(ChatBotConversationStream.Items)] = nonEmailItems,
                [nameof(ChatBotConversationStream.IdScope)] = "negative",
            });

        html.ShouldNotContain("data-chatbot-conversation-item-kind=\"EmailDerived\"");
        html.ShouldNotContain("data-chatbot-email-source-evidence=\"authoritative\"");
    }

    [Fact]
    public async Task MetadataOnlyOffSurfaceProjectionShouldNotLeakEmailSenderDisplayIntoAccessibleName()
    {
        ProjectConversationItemModel metadataOnly = EmailItem(
            contentState: "metadata-only",
            senderDisplay: "should-not-appear@contoso.test");

        ServiceProvider provider = CreateProvider();
        await using var providerLifetime = provider.ConfigureAwait(false);
        ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
        ChatBotEmailOffSurfaceProjection projection = ChatBotEmailOffSurfaceProjection.Create(metadataOnly, uiText);

        projection.AccessibleName.ShouldNotContain("should-not-appear@contoso.test");
        projection.VisibleSummaryText.ShouldNotContain("should-not-appear@contoso.test");
    }

    [Fact]
    public void ScrollPreservedSignalRRefreshShouldApplyImmediatelyWhenEmailContentStateOrFreshnessDegrades()
    {
        ProjectConversationItemModel availableEmail = EmailItem(
            itemId: "email-001",
            contentState: "available",
            freshness: "fresh",
            senderDisplay: "Alice Example",
            subject: "Quarterly plan",
            body: "Detailed body");
        ProjectConversationModel initial = new(
            "project-alpha",
            "Project Alpha",
            "tenant-alpha",
            "Current",
            "Associated",
            [availableEmail],
            null,
            false,
            25,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-response.v1",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "none");

        ProjectConversationState loaded = new(false, initial, null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["email-001"], StringComparer.Ordinal),
        };

        ProjectConversationItemModel degradedEmail = availableEmail with
        {
            SourceContentState = "unavailable",
            SourceEvidenceFreshness = "stale",
            EmailSenderDisplay = null,
            EmailSubjectContext = null,
            EmailBodyContext = null,
        };
        ProjectConversationItemModel newerEmail = EmailItem(itemId: "email-002", contentState: "metadata-only");
        ProjectConversationModel incoming = initial with { Items = [newerEmail, degradedEmail] };

        LoadProjectConversationAction load = new("project-alpha") { RequestId = "req-safety", PreserveReadingPosition = true };
        ProjectConversationState afterLoad = ProjectConversationReducers.ReduceLoad(loaded, load);
        ProjectConversationState updated = ProjectConversationReducers.ReduceLoaded(
            afterLoad,
            new ProjectConversationLoadedAction(incoming, load.RequestId, "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        updated.PendingUpdatesConversation.ShouldBeNull();
        updated.Conversation.ShouldNotBeNull();
        updated.Conversation.Items.Single(static i => i.ItemId == "email-001").SourceContentState.ShouldBe("unavailable");
        updated.Conversation.Items.Single(static i => i.ItemId == "email-001").EmailBodyContext.ShouldBeNull();
    }

    private static async Task<string> RenderComponentAsync<TComponent>(
        string language,
        IReadOnlyDictionary<string, object?> parameters)
        where TComponent : IComponent
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(language);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            ServiceProvider provider = CreateProvider();
            await using var providerLifetime = provider.ConfigureAwait(false);
            using HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
            return await renderer.Dispatcher.InvokeAsync(async () =>
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                var root = await renderer
                    .RenderComponentAsync<TComponent>(ParameterView.FromDictionary(new Dictionary<string, object?>(parameters)))
                    .ConfigureAwait(true);
                return WebUtility.HtmlDecode(root.ToHtmlString());
            }).ConfigureAwait(true);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static ServiceProvider CreateProvider()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoOpJsRuntime>();
        services.AddSingleton<ChatBotUiTextLocalizer>();
        services.AddSingleton<ChatBotCultureFormatter>();
        services.AddSingleton<ChatBotAnnouncementDeduplicationState>();
        services.AddSingleton(new ProjectConversationService(DispatchProxy.Create<IChatBotClient, RenderOnlyChatBotClient>()));
        return services.BuildServiceProvider();
    }

    private static ProjectConversationItemModel EmailItem(
        string itemId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
        string actorKind = "Mailbox",
        string actorLabel = "Mailbox event",
        string lifecycleState = "Associated",
        string safeNextAction = "none",
        string redactionState = "metadata_only",
        string? contentState = "metadata-only",
        string? freshness = "fresh",
        string? senderDisplay = null,
        IReadOnlyList<string>? recipients = null,
        string? subject = null,
        string? body = null,
        string? providerMessageId = "graph-msg-001",
        string? decisionLabel = null,
        bool isExternalSender = false)
    {
        ProjectConversationItemModel baseline = System.Text.Json.JsonSerializer.Deserialize<ProjectConversationItemModel>(
            """
            {
              "itemId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "kind": "EmailDerived",
              "actorKind": "Mailbox",
              "actorLabel": "Mailbox event",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "Auto",
              "confidenceScore": 0.96,
              "associationId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conversation-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 4,
              "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "participantAllowedReviewActions": [],
              "attachmentAllowedActions": [],
              "evidenceReferenceSummary": [],
              "requiredStoreKeys": [],
              "completedStoreKeys": [],
              "failedStoreKeys": [],
              "approvalRiskActionClasses": [],
              "approvalAiRiskActionClasses": [],
              "approvalEvidenceReferences": [],
              "approvalEvidenceFreshnessStates": [],
              "approvalAffectedResourceReferences": [],
              "approvalRecipientReferences": []
            }
            """,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Failed to create email item fixture.");

        return baseline with
        {
            ItemId = itemId,
            ActorKind = actorKind,
            ActorLabel = actorLabel,
            LifecycleState = lifecycleState,
            SafeNextAction = safeNextAction,
            RedactionState = redactionState,
            ProjectId = "project-alpha",
            DecisionLabel = decisionLabel,
            SourceProviderMessageId = providerMessageId,
            InternetMessageId = "<email-001@contoso.test>",
            SourceReceivedAtUtc = ReceivedAtUtc,
            SourceSentAtUtc = ReceivedAtUtc.AddMinutes(-1),
            SourceTimezone = "Europe/Paris",
            SourceProvenanceDisplayToken = "Microsoft 365 mailbox",
            SourceIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            SourceEmailVersion = 2,
            SourceCapturedAtUtc = CapturedAtUtc,
            SourceContentState = contentState,
            SourceEvidenceFreshness = freshness,
            SourceEvidenceObservedAtUtc = CapturedAtUtc,
            EmailSenderDisplay = senderDisplay,
            EmailRecipients = recipients ?? [],
            EmailSubjectContext = subject,
            EmailBodyContext = body,
            EmailContentMediaType = "text/html",
            IsExternalSender = isExternalSender,
        };
    }

    private sealed class NoOpJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }

    private class RenderOnlyChatBotClient : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new NotSupportedException($"Unexpected client call during static render: {targetMethod?.Name}");
    }
}
