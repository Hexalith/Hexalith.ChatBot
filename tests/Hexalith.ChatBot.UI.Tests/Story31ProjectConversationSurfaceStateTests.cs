using System.Globalization;
using System.Text.Json;

using Fluxor;

using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.ProjectConversation;
using Hexalith.FrontComposer.Contracts.Communication;

using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 3.1 UI state, revocation clearing, reading-position preservation, SignalR detail-nudge filtering,
/// and EN/FR localization coverage (AC3, AC5, AC6).
/// </summary>
public sealed class Story31ProjectConversationSurfaceStateTests
{
    [Theory]
    [InlineData("authentication_denied")]
    [InlineData("tenant_missing")]
    [InlineData("tenant_mismatch")]
    [InlineData("authorization_denied")]
    [InlineData("unauthorized_participant")]
    public void AuthorizationDenialShouldClearPrivateConversationHistoryPendingUpdatesAndWhyPanel(string errorCode)
    {
        ProjectConversationModel conversation = Conversation("project-alpha", [Item("item-001", 3)]);
        ProjectConversationModel pending = Conversation("project-alpha", [Item("item-002", 4), Item("item-001", 3)]);
        ProjectConversationState initial = new(false, conversation, null)
        {
            RequestedProjectId = "project-alpha",
            ProjectScopeVersion = 4,
            CurrentLoadRequestId = "load-req-1",
            HistoryLoadRequestId = "hist-req-1",
            HistoricalItems = [Item("item-older", 1)],
            CurrentPageItemIds = new HashSet<string>(["item-001"], StringComparer.Ordinal),
            PendingUpdatesConversation = pending,
            PendingNewItemCount = 1,
            WhyPanelProjectId = "project-alpha",
            WhyPanelAssociationId = "assoc-001",
            PendingSubmission = new ProjectConversationSubmissionReceiptModel(
                ProjectConversationComposerMode.Message,
                "cmd-001",
                "corr-001",
                null,
                "Proposed",
                new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                "wait-for-projection"),
        };

        ProjectConversationState denied = ProjectConversationReducers.ReduceFailed(
            initial,
            new ProjectConversationFailedAction(errorCode));

        denied.Conversation.ShouldBeNull();
        denied.HistoricalItems.ShouldBeEmpty();
        denied.CurrentPageItemIds.ShouldBeNull();
        denied.PendingUpdatesConversation.ShouldBeNull();
        denied.PendingNewItemCount.ShouldBe(0);
        denied.WhyPanel.ShouldBeNull();
        denied.WhyPanelProjectId.ShouldBeNull();
        denied.WhyPanelAssociationId.ShouldBeNull();
        denied.PendingSubmission.ShouldBeNull();
        denied.CurrentLoadRequestId.ShouldBeNull();
        denied.HistoryLoadRequestId.ShouldBeNull();
        denied.ProjectScopeVersion.ShouldBe(5);
        denied.ErrorCode.ShouldBe(errorCode);

        // Late pre-revocation responses carrying the old load RequestId must not resurrect private state.
        ProjectConversationState afterLateLoad = ProjectConversationReducers.ReduceLoaded(
            denied,
            new ProjectConversationLoadedAction(conversation, RequestId: "load-req-1", RequestedProjectId: "project-alpha"));
        afterLateLoad.Conversation.ShouldBeNull();
    }

    [Fact]
    public void LeaveProjectConversationShouldClearCircuitScopedPrivateStateAndAdvanceScopeVersion()
    {
        ProjectConversationState populated = new(false, Conversation("project-alpha", [Item("item-001", 3)]), null)
        {
            RequestedProjectId = "project-alpha",
            ProjectScopeVersion = 4,
            HistoricalItems = [Item("item-older", 1)],
            PendingUpdatesConversation = Conversation("project-alpha", [Item("item-002", 4)]),
            PendingNewItemCount = 1,
            WhyPanelProjectId = "project-alpha",
            WhyPanelAssociationId = "assoc-001",
        };

        ProjectConversationState left = ProjectConversationReducers.ReduceLeave(
            populated,
            new LeaveProjectConversationAction("project-alpha"));

        left.Conversation.ShouldBeNull();
        left.HistoricalItems.ShouldBeEmpty();
        left.PendingUpdatesConversation.ShouldBeNull();
        left.PendingNewItemCount.ShouldBe(0);
        left.WhyPanel.ShouldBeNull();
        left.RequestedProjectId.ShouldBeNull();
        left.ProjectScopeVersion.ShouldBe(5);
    }

    [Fact]
    public void RevokedReviewCannotRemainVisibleWhileReadingHistory()
    {
        ProjectConversationReviewHistoryEntryModel note = new("association", "association", "review-note", null,
            "human", "actor", DateTimeOffset.UnixEpoch, "ui", "corr", "op", "metadata_only", "approved", Rationale: "protected");
        var current = Item("item-002", 2) with { ReviewHistory = [note] };
        var older = Item("item-001", 1) with { ReviewHistory = [note] };
        ProjectConversationState state = new(false, Conversation("project-alpha", [current, older]), null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-002"], StringComparer.Ordinal),
            HistoricalItems = [older],
        };
        LoadProjectConversationAction refresh = new("project-alpha") { RequestId = "refresh", PreserveReadingPosition = true };
        var response = Conversation("project-alpha", [Item("item-003", 3), current with { ReviewHistory = [] }]);
        var next = ProjectConversationReducers.ReduceLoaded(ProjectConversationReducers.ReduceLoad(state, refresh),
            new ProjectConversationLoadedAction(response, refresh.RequestId, "project-alpha") { PreserveReadingPosition = true });
        next.PendingNewItemCount.ShouldBe(0);
        next.Conversation!.Items.SelectMany(item => item.ReviewHistory ?? []).ShouldBeEmpty();
        next.HistoricalItems!.SelectMany(item => item.ReviewHistory ?? []).ShouldBeEmpty();
    }

    [Fact]
    public void BackgroundRefreshWhileReadingHistoryShouldStageNewUpdatesWithoutMutatingVisibleItemsUntilApplied()
    {
        ProjectConversationItemModel currentItem = Item("item-002", 2);
        ProjectConversationItemModel olderItem = Item("item-001", 1);
        ProjectConversationState readingHistory = new(false, Conversation("project-alpha", [currentItem, olderItem]), null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-002"], StringComparer.Ordinal),
            HistoricalItems = [olderItem],
        };

        LoadProjectConversationAction backgroundRefresh = new("project-alpha")
        {
            RequestId = "bg-refresh-1",
            PreserveReadingPosition = true,
        };
        ProjectConversationState loading = ProjectConversationReducers.ReduceLoad(readingHistory, backgroundRefresh);
        loading.IsLoading.ShouldBeFalse("background reading-position refresh must not flash cold-load busy state");

        ProjectConversationItemModel newestItem = Item("item-003", 3);
        ProjectConversationModel authoritative = Conversation("project-alpha", [newestItem, currentItem]);
        ProjectConversationState staged = ProjectConversationReducers.ReduceLoaded(
            loading,
            new ProjectConversationLoadedAction(authoritative, backgroundRefresh.RequestId, "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        // Visible items stay untouched while reading history; new updates wait behind explicit user action.
        staged.Conversation!.Items.Select(static item => item.ItemId).ShouldBe(["item-002", "item-001"]);
        staged.PendingUpdatesConversation.ShouldBe(authoritative);
        staged.PendingNewItemCount.ShouldBe(1);

        ProjectConversationState applied = ProjectConversationReducers.ReduceApplyPendingUpdates(
            staged,
            new ApplyPendingProjectConversationUpdatesAction("project-alpha"));

        applied.PendingUpdatesConversation.ShouldBeNull();
        applied.PendingNewItemCount.ShouldBe(0);
        applied.Conversation!.Items.Select(static item => item.ItemId).ShouldBe(["item-003", "item-002", "item-001"]);
    }

    [Fact]
    public void BackgroundRefreshWhileReadingHistoryShouldApplyImmediatelyWhenPreviouslyVisibleItemIsRedactedOrBlocked()
    {
        ProjectConversationItemModel redactedItem = Item("item-redacted", 2);
        ProjectConversationState readingHistory = new(false, Conversation("project-alpha", [redactedItem]), null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-redacted"], StringComparer.Ordinal),
            HistoricalItems = [Item("item-older", 1)],
        };

        LoadProjectConversationAction backgroundRefresh = new("project-alpha")
        {
            RequestId = "bg-refresh-safety",
            PreserveReadingPosition = true,
        };
        ProjectConversationState loading = ProjectConversationReducers.ReduceLoad(readingHistory, backgroundRefresh);

        ProjectConversationModel authoritativeWithoutRedacted = Conversation("project-alpha", [Item("item-permitted", 3)]);
        ProjectConversationState updated = ProjectConversationReducers.ReduceLoaded(
            loading,
            new ProjectConversationLoadedAction(authoritativeWithoutRedacted, backgroundRefresh.RequestId, "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        updated.PendingUpdatesConversation.ShouldBeNull();
        updated.Conversation!.Items.Select(static item => item.ItemId).ShouldNotContain("item-redacted");
        updated.Conversation.Items.Select(static item => item.ItemId).ShouldContain("item-permitted");
    }

    [Fact]
    public void FullPageRolloverWhileReadingHistoryShouldStageNewUpdatesAndStillApplyInWindowRedactionsImmediately()
    {
        DateTimeOffset baseUtc = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);
        // Full 25-item page 1 (item-025 newest .. item-001 oldest on page 1) with HasMore = true.
        ProjectConversationItemModel[] page1 = Enumerable.Range(1, 25)
            .Reverse()
            .Select(i => TimedItem($"item-{i:D3}", i, baseUtc.AddMinutes(i)))
            .ToArray();
        ProjectConversationModel initialConversation = Conversation("project-alpha", page1, hasMore: true, nextCursor: "cursor-p2");
        ProjectConversationState reading = new(false, initialConversation, null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = page1.Select(static item => item.ItemId).ToHashSet(StringComparer.Ordinal),
        };

        // 1 new item arrives (item-026), rolling item-001 naturally off page 1 onto page 2.
        ProjectConversationItemModel[] nextPage1 = Enumerable.Range(2, 25)
            .Reverse()
            .Select(i => TimedItem($"item-{i:D3}", i, baseUtc.AddMinutes(i)))
            .ToArray();
        LoadProjectConversationAction refresh = new("project-alpha") { RequestId = "bg-rollover", PreserveReadingPosition = true };
        ProjectConversationState loading = ProjectConversationReducers.ReduceLoad(reading, refresh);
        ProjectConversationState staged = ProjectConversationReducers.ReduceLoaded(
            loading,
            new ProjectConversationLoadedAction(
                Conversation("project-alpha", nextPage1, hasMore: true, nextCursor: "cursor-p2b"),
                refresh.RequestId,
                "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        staged.PendingUpdatesConversation.ShouldNotBeNull("tail rollover must not bypass reading-position preservation");
        staged.PendingNewItemCount.ShouldBe(1);
        staged.Conversation!.Items[0].ItemId.ShouldBe("item-025");

        // Removing an item INSIDE the incoming window (item-015) is a real redaction and must apply immediately.
        ProjectConversationItemModel[] redactedPage1 = nextPage1
            .Where(static item => item.ItemId != "item-015")
            .Append(TimedItem("item-001", 1, baseUtc.AddMinutes(1)))
            .ToArray();
        LoadProjectConversationAction redactionRefresh = new("project-alpha") { RequestId = "bg-redact", PreserveReadingPosition = true };
        ProjectConversationState redactionLoading = ProjectConversationReducers.ReduceLoad(reading, redactionRefresh);
        ProjectConversationState redacted = ProjectConversationReducers.ReduceLoaded(
            redactionLoading,
            new ProjectConversationLoadedAction(
                Conversation("project-alpha", redactedPage1, hasMore: true, nextCursor: "cursor-p2c"),
                redactionRefresh.RequestId,
                "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        redacted.PendingUpdatesConversation.ShouldBeNull();
        redacted.Conversation!.Items.Select(static item => item.ItemId).ShouldNotContain("item-015");
    }

    [Fact]
    public void StalePendingUpdatesShouldClearWhenStagedItemIsLaterRedactedAndInPlaceUpdatesShouldApply()
    {
        ProjectConversationItemModel item2 = Item("item-002", 2);
        ProjectConversationItemModel item3 = Item("item-003", 3);
        ProjectConversationState withStaged = new(false, Conversation("project-alpha", [item2]), null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-002"], StringComparer.Ordinal),
            PendingUpdatesConversation = Conversation("project-alpha", [item3, item2]),
            PendingNewItemCount = 1,
        };

        // Nudge 2 returns [item-002] because item-003 was redacted before the user clicked "Show new updates".
        LoadProjectConversationAction refresh = new("project-alpha") { RequestId = "bg-clear", PreserveReadingPosition = true };
        ProjectConversationState loading = ProjectConversationReducers.ReduceLoad(withStaged, refresh);
        ProjectConversationState cleared = ProjectConversationReducers.ReduceLoaded(
            loading,
            new ProjectConversationLoadedAction(Conversation("project-alpha", [item2]), refresh.RequestId, "project-alpha")
            {
                PreserveReadingPosition = true,
            });

        cleared.PendingUpdatesConversation.ShouldBeNull();
        cleared.PendingNewItemCount.ShouldBe(0);

        // Status recovery Stale -> Current with no new items must apply immediately instead of staying stuck Stale.
        ProjectConversationState staleState = new(false, Conversation("project-alpha", [item2], status: "Stale"), null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-002"], StringComparer.Ordinal),
        };
        LoadProjectConversationAction recoverLoad = new("project-alpha") { RequestId = "bg-recover", PreserveReadingPosition = true };
        ProjectConversationState recovered = ProjectConversationReducers.ReduceLoaded(
            ProjectConversationReducers.ReduceLoad(staleState, recoverLoad),
            new ProjectConversationLoadedAction(Conversation("project-alpha", [item2], status: "Current"), recoverLoad.RequestId, "project-alpha")
            {
                PreserveReadingPosition = true,
            });
        recovered.Conversation!.Status.ShouldBe("Current");
    }

    [Fact]
    public void DegradedResponsesShouldPreserveCursorOnHistoryAndClearDanglingHistoryOnEmptyCurrentRefresh()
    {
        ProjectConversationItemModel page1Item = Item("item-page1", 2);
        ProjectConversationItemModel page2Item = Item("item-page2", 1);
        ProjectConversationState loadedWithHistory = new(
            false,
            Conversation("project-alpha", [page1Item, page2Item], hasMore: true, nextCursor: "cursor-page-3"),
            null)
        {
            RequestedProjectId = "project-alpha",
            CurrentPageItemIds = new HashSet<string>(["item-page1"], StringComparer.Ordinal),
            HistoricalItems = [page2Item],
        };

        // History pagination hitting 200 OK Degraded must preserve NextCursor/HasMore and surface DependencyDegraded.
        LoadProjectConversationAction historyLoad = new("project-alpha", "cursor-page-3") { RequestId = "hist-degraded" };
        ProjectConversationState historyFailed = ProjectConversationReducers.ReduceLoaded(
            ProjectConversationReducers.ReduceLoad(loadedWithHistory, historyLoad),
            new ProjectConversationLoadedAction(
                Conversation("project-alpha", [], status: "Degraded", hasMore: false, nextCursor: null),
                historyLoad.RequestId,
                "project-alpha",
                Cursor: "cursor-page-3"));

        historyFailed.ErrorCode.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        historyFailed.Conversation!.HasMore.ShouldBeTrue();
        historyFailed.Conversation.NextCursor.ShouldBe("cursor-page-3");
        historyFailed.Conversation.Items.Select(static item => item.ItemId).ShouldBe(["item-page1", "item-page2"]);

        // Current-page refresh hitting 200 OK Degraded empty must clear dangling HistoricalItems so Page 2 never orphans.
        LoadProjectConversationAction currentLoad = new("project-alpha") { RequestId = "cur-degraded" };
        ProjectConversationState currentDegraded = ProjectConversationReducers.ReduceLoaded(
            ProjectConversationReducers.ReduceLoad(loadedWithHistory, currentLoad),
            new ProjectConversationLoadedAction(
                Conversation("project-alpha", [], status: "Degraded", hasMore: false, nextCursor: null),
                currentLoad.RequestId,
                "project-alpha"));

        currentDegraded.Conversation!.Status.ShouldBe("Degraded");
        currentDegraded.Conversation.Items.ShouldBeEmpty();
        currentDegraded.HistoricalItems.ShouldBeEmpty();
    }

    [Fact]
    public async Task StreamingSubscriberShouldAcceptMatchingTenantProjectConversationDetailAndIgnoreForeignScopes()
    {
        DetailAwareHubConnection connection = new();
        ProjectConversationStreamingSubscriber subscriber = new(
            new ChatBotHubEndpoint(new Uri("https://chatbot.example/")),
            new SingleHubConnectionFactory(connection));
        await using var cleanup = subscriber.ConfigureAwait(true);

        int changedCount = 0;
        await subscriber.EnsureSubscribedAsync(
            "tenant-alpha",
            () => { changedCount++; return Task.CompletedTask; },
            () => Task.CompletedTask);

        connection.JoinedGroups.ShouldContain((ProjectConversationProjectionChange.ProjectionType, "tenant-alpha"));

        // Foreign tenant, foreign projection type, or non-null groupScope must be ignored.
        await connection.DeliverDetailAsync(new ProjectionChangedDetail(ProjectConversationProjectionChange.ProjectionType, "tenant-beta", null, new Dictionary<string, string>()));
        await connection.DeliverDetailAsync(new ProjectionChangedDetail("other-projection", "tenant-alpha", null, new Dictionary<string, string>()));
        await connection.DeliverDetailAsync(new ProjectionChangedDetail(ProjectConversationProjectionChange.ProjectionType, "tenant-alpha", "foreign-scope", new Dictionary<string, string>()));
        changedCount.ShouldBe(0);

        // Matching bounded tenant-scoped detail frame triggers re-query callback.
        await connection.DeliverDetailAsync(new ProjectionChangedDetail(
            ProjectConversationProjectionChange.ProjectionType,
            "tenant-alpha",
            null,
            new Dictionary<string, string> { ["sourceVersion"] = "12" }));
        changedCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public void Story31WorkspaceStateAndNewUpdatesKeysShouldBeLocalizedInEnglishAndFrench(string locale)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(locale);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            ServiceCollection services = new();
            services.AddLogging();
            services.AddLocalization();
            services.AddSingleton<ChatBotUiTextLocalizer>();
            using ServiceProvider provider = services.BuildServiceProvider();
            ChatBotUiTextLocalizer text = provider.GetRequiredService<ChatBotUiTextLocalizer>();

            text[ChatBotUiTextKey.ProjectWorkspaceStateStaleProjection].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectWorkspaceStateContextBlocked].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectConversationNewUpdatesAvailable].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectConversationApplyNewUpdates].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectConversationResponsibleOwnerLabel].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectConversationRefreshAction].ShouldNotBeNullOrWhiteSpace();
            text[ChatBotUiTextKey.ProjectWorkspaceStateStaleProjection]
                .ShouldNotBe(text[ChatBotUiTextKey.ProjectWorkspaceStateDependencyDegraded]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static ProjectConversationModel Conversation(
        string projectId,
        IReadOnlyList<ProjectConversationItemModel> items,
        string status = "Current",
        bool hasMore = false,
        string? nextCursor = null)
        => new(
            projectId,
            "Project Alpha",
            "tenant-alpha",
            status,
            "Associated",
            items,
            nextCursor,
            hasMore,
            25,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-response.v1",
            "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            "none");

    private static ProjectConversationItemModel Item(string itemId, long sourceVersion)
        => JsonSerializer.Deserialize<ProjectConversationItemModel>(
            $$"""{"itemId":"{{itemId}}","sourceVersion":{{sourceVersion}}}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Failed to deserialize test item.");

    private static ProjectConversationItemModel TimedItem(string itemId, long sourceVersion, DateTimeOffset occurredAt)
        => JsonSerializer.Deserialize<ProjectConversationItemModel>(
            $$"""{"itemId":"{{itemId}}","sourceVersion":{{sourceVersion}},"occurredAt":"{{occurredAt:O}}"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Failed to deserialize test item.");

    private sealed class SingleHubConnectionFactory(IProjectConversationHubConnection connection) : IProjectConversationHubConnectionFactory
    {
        public IProjectConversationHubConnection Create(Uri hubUri, Func<Task<string?>>? accessTokenProvider) => connection;
    }

    private sealed class DetailAwareHubConnection : IProjectConversationHubConnection
    {
        private Func<ProjectionChangedDetail, Task>? _detailCallback;

        public HubConnectionState State { get; private set; } = HubConnectionState.Disconnected;

        public List<(string ProjectionType, string TenantId)> JoinedGroups { get; } = [];

        public event Func<Task>? Closed
        {
            add { }
            remove { }
        }

        public event Func<Task>? Reconnected
        {
            add { }
            remove { }
        }

        public void RegisterChanged(string methodName, Func<string, Task> callback)
        {
        }

        public void RegisterDetail(string methodName, Func<ProjectionChangedDetail, Task> callback)
            => _detailCallback = callback;

        public Task StartAsync()
        {
            State = HubConnectionState.Connected;
            return Task.CompletedTask;
        }

        public Task InvokeAsync(string methodName, string tenantId) => Task.CompletedTask;

        public Task InvokeAsync(string methodName, string projectionType, string tenantId)
        {
            JoinedGroups.Add((projectionType, tenantId));
            return Task.CompletedTask;
        }

        public Task DeliverDetailAsync(ProjectionChangedDetail detail)
            => _detailCallback?.Invoke(detail) ?? Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            State = HubConnectionState.Disconnected;
            return ValueTask.CompletedTask;
        }
    }
}
