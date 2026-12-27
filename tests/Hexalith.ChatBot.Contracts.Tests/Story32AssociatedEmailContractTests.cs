using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

/// <summary>
/// Story 3.2 independent FR22 associated-email contract and OpenAPI tests.
/// Executes without participant, attachment, decision, approval, failure, or AI-outcome fixtures.
/// </summary>
public static class Story32AssociatedEmailContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string ContractPath = Path.Combine(
        RepositoryRoot,
        "src",
        "Hexalith.ChatBot.Contracts",
        "openapi",
        "hexalith.chatbot.v1.yaml");

    [Fact]
    public static void OpenApiShouldDeclareStory32AssociatedEmailEnumsAndOptionalProperties()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");

        Sequence(Mapping(schemas, "EmailSourceContentState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["available", "metadata-only", "redacted", "audit-only", "stale", "unavailable", "unauthorized"],
                ignoreOrder: false);

        Sequence(Mapping(schemas, "SourceEvidenceFreshness"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["fresh", "stale", "expired"], ignoreOrder: false);

        string[] actorKinds = Sequence(Mapping(schemas, "ProjectConversationActorKind"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();
        actorKinds.ShouldContain("mailbox");
        actorKinds.ShouldContain("system-decision");
        actorKinds.ShouldContain("human-user");
        actorKinds.ShouldContain("service-client");
        actorKinds.ShouldContain("background-worker");
        actorKinds.ShouldContain("cli");
        actorKinds.ShouldContain("mcp");
        actorKinds.ShouldContain("ai-actor");

        YamlMappingNode itemProperties = Mapping(Mapping(schemas, "ProjectConversationItem"), "properties");
        string[] propertyNames = itemProperties.Children.Keys
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();

        propertyNames.ShouldContain("sourceIntakeId");
        propertyNames.ShouldContain("sourceEmailVersion");
        propertyNames.ShouldContain("sourceCapturedAtUtc");
        propertyNames.ShouldContain("sourceContentState");
        propertyNames.ShouldContain("sourceEvidenceFreshness");
        propertyNames.ShouldContain("sourceEvidenceObservedAtUtc");
        propertyNames.ShouldContain("emailSenderDisplay");
        propertyNames.ShouldContain("emailRecipients");
        propertyNames.ShouldContain("emailSubjectContext");
        propertyNames.ShouldContain("emailBodyContext");
        propertyNames.ShouldContain("emailContentMediaType");

        Sequence(Mapping(itemProperties, "redactionState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["metadata_only", "redacted", "audit_only", "unavailable", "unauthorized"], ignoreOrder: false);
    }

    [Fact]
    public static void AssociatedEmailItemShouldSerializeAuthoritativeProvenanceAndSanitizedContextIndependently()
    {
        DateTimeOffset receivedAt = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);
        DateTimeOffset capturedAt = new(2026, 6, 15, 9, 31, 0, TimeSpan.Zero);
        ProjectConversationItem email = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            ProjectConversationItemKind.EmailDerived,
            ProjectConversationActorKind.Mailbox,
            "Mailbox event",
            receivedAt,
            LifecycleState.Associated,
            AssociationThresholdBand.Auto,
            0.96,
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "controlled-mailbox-001",
            "graph-message-email-001",
            "<email-001@contoso.test>",
            "conversation-email-001",
            "thread-email-001",
            receivedAt,
            receivedAt.AddMinutes(-2),
            receivedAt.AddMinutes(-3),
            "Europe/Paris",
            "Microsoft 365 mailbox",
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-item.v1",
            4,
            "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            ProjectId: "project-alpha",
            ProjectDisplayName: "Project Alpha")
        {
            SourceIntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            SourceEmailVersion = 2,
            SourceCapturedAtUtc = capturedAt,
            SourceContentState = EmailSourceContentState.Available,
            SourceEvidenceFreshness = SourceEvidenceFreshness.Fresh,
            SourceEvidenceObservedAtUtc = capturedAt,
            EmailSenderDisplay = "Alice Example",
            EmailRecipients = ["Project Team (to)", "Bob Reviewer (cc)"],
            EmailSubjectContext = "Q3 architecture review agenda",
            EmailBodyContext = "Please confirm the rollout checklist before Friday.",
            EmailContentMediaType = "text/html",
        };

        ProjectConversationResponse response = new(
            "project-alpha",
            "Project Alpha",
            "tenant-alpha",
            ProjectConversationReadStatus.Current,
            LifecycleState.Associated,
            [email],
            new ProjectConversationCursorPage(null, false, 25),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation-response.v1",
            "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            "none");

        string json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"kind\":\"email-derived\"");
        json.ShouldContain("\"sourceIntakeId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAU\"");
        json.ShouldContain("\"sourceEmailVersion\":2");
        json.ShouldContain("\"sourceVersion\":4");
        json.ShouldContain("\"sourceCapturedAtUtc\":\"2026-06-15T09:31:00+00:00\"");
        json.ShouldContain("\"sourceContentState\":\"available\"");
        json.ShouldContain("\"sourceEvidenceFreshness\":\"fresh\"");
        json.ShouldContain("\"emailSenderDisplay\":\"Alice Example\"");
        json.ShouldContain("\"emailRecipients\":[\"Project Team (to)\",\"Bob Reviewer (cc)\"]");
        json.ShouldContain("\"emailSubjectContext\":\"Q3 architecture review agenda\"");
        json.ShouldContain("\"emailBodyContext\":\"Please confirm the rollout checklist before Friday.\"");
        json.ShouldContain("\"emailContentMediaType\":\"text/html\"");
        json.ShouldNotContain("\"kind\":\"participant\"");
        json.ShouldNotContain("\"kind\":\"attachment\"");
        json.ShouldNotContain("\"kind\":\"approval-event\"");
        json.ShouldNotContain("\"kind\":\"failure-state\"");
        json.ShouldNotContain("\"kind\":\"ai-outcome\"");
    }

    private static YamlMappingNode LoadContract()
    {
        using StringReader reader = new(File.ReadAllText(ContractPath));
        YamlStream stream = new();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlMappingNode Mapping(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlMappingNode>();
    }

    private static YamlSequenceNode Sequence(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlSequenceNode>();
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
    }
}
