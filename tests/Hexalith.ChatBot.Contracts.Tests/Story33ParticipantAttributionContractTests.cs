using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

/// <summary>
/// Story 3.3 independent FR22 participant-concern contract and OpenAPI tests (AC1, AC2, AC4, AC5, AC7).
/// Executes without email, attachment, decision, approval, failure, or AI-outcome fixtures.
/// </summary>
public static class Story33ParticipantAttributionContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string ContractPath = Path.Combine(
        RepositoryRoot,
        "src",
        "Hexalith.ChatBot.Contracts",
        "openapi",
        "hexalith.chatbot.v1.yaml");

    [Fact]
    public static void OpenApiShouldDeclareStory33ParticipantAttributionSchemasAndAppendedEnums()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");

        Sequence(Mapping(schemas, "ParticipantDisplayState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["available", "stable-id-fallback", "stale", "unavailable", "redacted", "unauthorized"],
                ignoreOrder: false);

        string[] actorKinds = Sequence(Mapping(schemas, "ProjectConversationActorKind"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();
        actorKinds.ShouldContain("human-user");
        actorKinds.ShouldContain("external-participant");
        actorKinds.ShouldContain("mailbox");
        actorKinds.ShouldContain("service-client");
        actorKinds.ShouldContain("background-worker");
        actorKinds.ShouldContain("ui-api");
        actorKinds.ShouldContain("cli");
        actorKinds.ShouldContain("mcp");
        actorKinds.ShouldContain("ai-actor");
        actorKinds.ShouldContain("system-process");
        actorKinds[^2].ShouldBe("ui-api");
        actorKinds[^1].ShouldBe("system-process");

        YamlMappingNode itemProperties = Mapping(Mapping(schemas, "ProjectConversationItem"), "properties");
        Sequence(Mapping(itemProperties, "participantRedactionState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["metadata_only", "redacted", "unavailable", "unauthorized"], ignoreOrder: false);

        string[] propertyNames = itemProperties.Children.Keys
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();

        propertyNames.ShouldContain("participantSourceRole");
        propertyNames.ShouldContain("participantResolutionVersion");
        propertyNames.ShouldContain("participantOrigin");
        propertyNames.ShouldContain("participantDisplayState");
        propertyNames.ShouldContain("participantDisplayFreshness");
        propertyNames.ShouldContain("participantDisplayObservedAtUtc");
        propertyNames.ShouldContain("participantAuthorityPosture");
        propertyNames.ShouldContain("participantAuthorityUnavailableReason");
        propertyNames.ShouldContain("participantFieldRedactions");

        Sequence(Mapping(itemProperties, "participantSourceRole"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["sender", "recipient", "redacted"], ignoreOrder: false);

        Sequence(Mapping(itemProperties, "participantAuthorityPosture"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "resolved-party",
                    "non-authoritative-external",
                    "non-authoritative-service",
                    "non-authoritative-ai",
                    "non-authoritative-display",
                    "unresolved-no-authority",
                    "stale-no-authority",
                    "restricted-no-authority",
                ],
                ignoreOrder: false);

        Sequence(Mapping(Mapping(itemProperties, "participantFieldRedactions"), "items"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["display-label", "party-id", "source-role", "evidence-reference", "evidence-fingerprint", "review-actions"],
                ignoreOrder: false);
    }

    [Fact]
    public static void ParticipantItemShouldSerializeAttributionVersionRoleOriginFreshnessAndRedactionsIndependently()
    {
        DateTimeOffset observedAt = new(2026, 6, 15, 9, 45, 0, TimeSpan.Zero);
        ProjectConversationItem participant = new(
            "participant:01ARZ3NDEKTSV4RRFFQ69G5FAV:slot-1",
            ProjectConversationItemKind.Participant,
            ProjectConversationActorKind.InternalParticipant,
            "Alice Example",
            observedAt,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            0.96,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "controlled-mailbox-001",
            null,
            null,
            "conversation-001",
            null,
            null,
            null,
            null,
            null,
            null,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-item.v1",
            3,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            ProjectId: "project-alpha",
            ParticipantResolutionId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            SourceParticipantId: new string('A', 64),
            PartyId: "tenant-alpha:parties:party-001",
            ParticipantStatus: ParticipantResolutionStatus.Resolved,
            ParticipantDisplayKind: ProjectConversationParticipantDisplayKind.InternalParticipant,
            ParticipantEvidenceReference: $"mailbox-slot:{new string('A', 64)}",
            ParticipantEvidenceFingerprint: new string('B', 64),
            ParticipantAllowedReviewActions: [],
            ParticipantRedactionState: "metadata_only",
            SurfaceOrigin: "mailbox")
        {
            ParticipantSourceRole = "sender",
            ParticipantResolutionVersion = "owner-revision-17",
            ParticipantOrigin = "mailbox",
            ParticipantDisplayState = ParticipantDisplayState.Available,
            ParticipantDisplayFreshness = SourceEvidenceFreshness.Fresh,
            ParticipantDisplayObservedAtUtc = observedAt,
            ParticipantAuthorityPosture = "resolved-party",
        };

        string json = JsonSerializer.Serialize(participant, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        root.GetProperty("kind").GetString().ShouldBe("participant");
        root.GetProperty("actorKind").GetString().ShouldBe("internal-participant");
        root.GetProperty("partyId").GetString().ShouldBe("tenant-alpha:parties:party-001");
        root.GetProperty("participantSourceRole").GetString().ShouldBe("sender");
        root.GetProperty("participantResolutionVersion").GetString().ShouldBe("owner-revision-17");
        root.GetProperty("participantOrigin").GetString().ShouldBe("mailbox");
        root.GetProperty("participantDisplayState").GetString().ShouldBe("available");
        root.GetProperty("participantDisplayFreshness").GetString().ShouldBe("fresh");
        root.GetProperty("participantAuthorityPosture").GetString().ShouldBe("resolved-party");
        root.GetProperty("participantRedactionState").GetString().ShouldBe("metadata_only");
    }

    private static YamlMappingNode LoadContract()
    {
        YamlStream yaml = new();
        using StreamReader reader = File.OpenText(ContractPath);
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static YamlMappingNode Mapping(YamlMappingNode parent, string key)
        => (YamlMappingNode)parent.Children[new YamlScalarNode(key)];

    private static YamlSequenceNode Sequence(YamlMappingNode parent, string key)
        => (YamlSequenceNode)parent.Children[new YamlScalarNode(key)];

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Hexalith.ChatBot.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing Hexalith.ChatBot.slnx.");
    }
}
