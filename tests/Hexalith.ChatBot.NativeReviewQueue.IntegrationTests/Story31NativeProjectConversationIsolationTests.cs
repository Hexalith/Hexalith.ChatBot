using System.Text.Json;

using Dapr.Client;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

using Shouldly;

namespace Hexalith.ChatBot.NativeReviewQueue.IntegrationTests;

/// <summary>
/// Story 3.1 AC2 native-store isolation proof against a real Dapr sidecar + Redis backing store
/// (<c>chatbot-statestore</c>). Verifies physical tenant/project key partitioning with adversarial identifiers
/// directly through <see cref="DaprReadModelStore"/> and independent raw <see cref="DaprClient.GetStateAsync{TValue}"/>
/// reads, proving isolation by construction rather than application filtering alone.
/// </summary>
public sealed class Story31NativeProjectConversationIsolationTests
{
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task NativeDaprStateStoreShouldPhysicallyIsolateTenantsAndProjectsWithAdversarialIdentifiers()
    {
        string? endpoint = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(endpoint), "Set HEXALITH_CHATBOT_TEST_DAPR_GRPC_ENDPOINT to an isolated test sidecar.");

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        CancellationToken ct = timeout.Token;

        string runId = Guid.NewGuid().ToString("N")[..12];
        string tenantA = $"s31-{runId}-a";
        string tenantB = $"s31-{runId}-b";
        string colonTenant = $"s31-{runId}:a";

        ProjectConversationItemView[] items =
        [
            Item(tenantA, "proj", "sub:item1", 1, BaseTimeUtc.AddMinutes(1), "Tenant A Proj"),
            Item(tenantA, "proj:sub", "item1", 2, BaseTimeUtc.AddMinutes(2), "Tenant A ProjSub"),
            Item(tenantA, "projects", "index", 3, BaseTimeUtc.AddMinutes(3), "Tenant A Reserved"),
            Item(tenantA, "a:b", "item1", 4, BaseTimeUtc.AddMinutes(4), "Tenant A Colon"),
            Item(tenantA, "a%3Ab", "item1", 5, BaseTimeUtc.AddMinutes(5), "Tenant A PreEscaped"),
            Item(tenantB, "proj", "sub:item1", 6, BaseTimeUtc.AddMinutes(6), "Tenant B Proj"),
            Item(colonTenant, "proj", "item1", 7, BaseTimeUtc.AddMinutes(7), "Colon Tenant Proj"),
        ];

        using DaprClient writerClient = new DaprClientBuilder().UseGrpcEndpoint(endpoint!).Build();
        ReadModelProjectConversationProjectionStore writerStore = new(new DaprReadModelStore(writerClient));
        foreach (ProjectConversationItemView item in items)
        {
            await writerStore.UpsertAsync(item, ct);
        }

        // Read back through a fresh independent DaprClient to prove durable physical partitioning in Redis.
        using DaprClient readerClient = new DaprClientBuilder().UseGrpcEndpoint(endpoint!).Build();
        ReadModelProjectConversationProjectionStore readerStore = new(new DaprReadModelStore(readerClient));

        foreach (ProjectConversationItemView expected in items)
        {
            ProjectConversationPage page = await readerStore.ReadPageAsync(expected.TenantId, expected.ProjectId, null, 25, ct);
            ProjectConversationItemView persisted = page.Items.ShouldHaveSingleItem();
            persisted.TenantId.ShouldBe(expected.TenantId);
            persisted.ProjectId.ShouldBe(expected.ProjectId);
            persisted.ItemId.ShouldBe(expected.ItemId);
            persisted.ProjectDisplayName.ShouldBe(expected.ProjectDisplayName);

            // Independently read the exact physical key directly from Dapr state store without going through ReadPageAsync.
            string physicalKey = ProjectConversationItemView.KeyFor(expected.TenantId, expected.ProjectId, expected.ItemId);
            JsonElement raw = await readerClient.GetStateAsync<JsonElement>(
                ChatBotReadModelStoreNames.StateStoreName,
                physicalKey,
                cancellationToken: ct);
            raw.ValueKind.ShouldBe(JsonValueKind.Object);
            raw.GetProperty("tenantId").GetString().ShouldBe(expected.TenantId);
            raw.GetProperty("projectId").GetString().ShouldBe(expected.ProjectId);
            raw.GetProperty("itemId").GetString().ShouldBe(expected.ItemId);
        }

        // Cross-tenant physical key lookup must miss directly at the storage layer (no record under tenantB for tenantA's reserved project).
        string missingCrossTenantKey = ProjectConversationItemView.KeyFor(tenantB, "projects", "index");
        JsonElement missing = await readerClient.GetStateAsync<JsonElement>(
            ChatBotReadModelStoreNames.StateStoreName,
            missingCrossTenantKey,
            cancellationToken: ct);
        missing.ValueKind.ShouldBe(JsonValueKind.Undefined);

        // Tenant project index key for tenantA must remain valid JSON array of projectIds and uncorrupted by projectId="projects", itemId="index".
        string tenantProjectsIndexKey = $"{ProjectConversationKeySegment.Encode(tenantA)}:project-conversation:projects:index";
        JsonElement tenantProjectsIndex = await readerClient.GetStateAsync<JsonElement>(
            ChatBotReadModelStoreNames.StateStoreName,
            tenantProjectsIndexKey,
            cancellationToken: ct);
        tenantProjectsIndex.ValueKind.ShouldBe(JsonValueKind.Object);
        tenantProjectsIndex.GetProperty("projectIds").EnumerateArray().Select(static e => e.GetString()).ShouldContain("projects");
        tenantProjectsIndex.GetProperty("projectIds").EnumerateArray().Select(static e => e.GetString()).ShouldContain("proj:sub");
    }

    private static ProjectConversationItemView Item(
        string tenantId,
        string projectId,
        string itemId,
        long sourceVersion,
        DateTimeOffset occurredAt,
        string projectDisplayName)
        => new(
            tenantId,
            projectId,
            projectDisplayName,
            itemId,
            $"intake-{sourceVersion}",
            ProjectConversationItemKind.EmailDerived,
            ProjectConversationActorKind.Mailbox,
            "Mailbox intake",
            occurredAt,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            0.95,
            $"assoc-{sourceVersion}",
            "mailbox-001",
            $"graph-{sourceVersion}",
            $"<msg-{sourceVersion}@example.test>",
            $"conv-{sourceVersion}",
            "thread-001",
            occurredAt,
            occurredAt,
            occurredAt,
            "UTC",
            "Microsoft 365 mailbox",
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            ProjectConversationItemView.CurrentSchemaVersion,
            sourceVersion,
            CorrelationId);
}
