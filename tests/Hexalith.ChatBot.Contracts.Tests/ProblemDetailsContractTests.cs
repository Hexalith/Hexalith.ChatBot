using Hexalith.ChatBot.Contracts.Messages;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

public static class ProblemDetailsContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string ContractPath = Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml");

    /// <summary>The public message enum and the authoritative catalog expose exactly the same stable codes.</summary>
    [Fact]
    public static void OpenApiMessageCodesShouldMatchTheCompleteCatalog()
    {
        string[] wireCodes = Sequence(Schema("ChatBotMessageCode"), "enum").Children
            .Select(static value => value.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull())
            .ToArray();

        wireCodes.ShouldBe(wireCodes.Distinct(StringComparer.Ordinal).ToArray(), ignoreOrder: false);
        wireCodes.Order(StringComparer.Ordinal).ShouldBe(
            ChatBotMessageCatalog.Entries.Select(static entry => entry.Code).Order(StringComparer.Ordinal),
            ignoreOrder: false);
    }

    [Fact]
    public static void ProblemDetailsShouldExposeRfcAndHexalithMetadataFields()
    {
        YamlMappingNode schema = Schema("ProblemDetails");
        string[] properties = Mapping(schema, "properties").Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value.ShouldNotBeNull()).ToArray();

        foreach (string property in new[]
        {
            "type",
            "title",
            "status",
            "detail",
            "instance",
            "category",
            "code",
            "message",
            "correlationId",
            "taskId",
            "retryable",
            "clientAction",
            "details",
            "schemaVersion",
        })
        {
            properties.ShouldContain(property);
        }
    }

    [Fact]
    public static void ProblemDetailsShouldRequireVersionedMetadataOnlyFailureShape()
    {
        YamlMappingNode schema = Schema("ProblemDetails");
        string[] required = Sequence(schema, "required").Children.OfType<YamlScalarNode>()
            .Select(static value => value.Value.ShouldNotBeNull()).ToArray();
        required.ShouldContain("schemaVersion");
        Scalar(Mapping(Mapping(schema, "properties"), "schemaVersion"), "const")
            .ShouldBe(ChatBotMessageCatalogVersion.Current);
        Scalar(schema, "additionalProperties").ShouldBe("false");
    }

    [Fact]
    public static void ProblemDetailsDetailsShouldExposeVisibilityOnlyAsRequiredNestedMetadata()
    {
        YamlMappingNode schema = Schema("ProblemDetailsDetails");
        string[] required = Sequence(schema, "required").Children.OfType<YamlScalarNode>().Select(static value => value.Value.ShouldNotBeNull()).ToArray();
        string[] properties = Mapping(schema, "properties").Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value.ShouldNotBeNull()).ToArray();

        required.ShouldBe(["visibility"]);
        properties.ShouldBe(["visibility", "mailboxAssociationContext"], ignoreOrder: false);
        Scalar(Mapping(Mapping(schema, "properties"), "mailboxAssociationContext"), "$ref")
            .ShouldBe("#/components/schemas/MailboxAssociationContextStatus");
        Scalar(schema, "additionalProperties").ShouldBe("false");
    }

    [Fact]
    public static void ProblemExamplesShouldRemainSyntheticAndMetadataOnly()
    {
        string text = File.ReadAllText(ContractPath);

        text.ShouldContain("synthetic");
        text.ShouldNotContain("restricted project", Case.Insensitive);
        text.ShouldNotContain("candidate evidence", Case.Insensitive);
        text.ShouldNotContain("audit detail", Case.Insensitive);
        text.ShouldNotContain("payload", Case.Insensitive);
        text.ShouldNotContain("secret", Case.Insensitive);
        text.ShouldNotContain("/home/", Case.Insensitive);
        text.ShouldNotContain("C:\\", Case.Insensitive);
    }

    [Fact]
    public static void GatewayProblemExamplesShouldUseCatalogBackedSafeValues()
    {
        YamlMappingNode examples = Mapping(Mapping(LoadContract(), "components"), "examples");

        AssertCatalogBackedProblemExample(
            examples,
            "AuthenticationProblem",
            ChatBotMessageCodes.AuthenticationDenied,
            "authenticate");
        AssertCatalogBackedProblemExample(
            examples,
            "AuthorizationProblem",
            ChatBotMessageCodes.AuthorizationDenied,
            ChatBotMessageNextActions.RequestAccess);
        AssertCatalogBackedProblemExample(
            examples,
            "ConflictProblem",
            ChatBotMessageCodes.IdempotencyConflictCommandExecution,
            "none");
        AssertCatalogBackedProblemExample(
            examples,
            "InternalProblem",
            ChatBotMessageCodes.AuditUnavailable,
            ChatBotMessageNextActions.RetryLater);
    }

    [Fact]
    public static void ProblemClientActionsShouldExposeOnlyCatalogSafeValues()
    {
        YamlMappingNode clientAction = Mapping(Schema("ProblemDetails"), "properties")
            .Children[new YamlScalarNode("clientAction")]
            .ShouldBeOfType<YamlMappingNode>();

        string[] values = Sequence(clientAction, "enum")
            .Children
            .OfType<YamlScalarNode>()
            .Select(static value => value.Value.ShouldNotBeNull())
            .ToArray();

        values.ShouldBe(
            [
                ChatBotMessageNextActions.Authenticate,
                ChatBotMessageNextActions.RetryLater,
                ChatBotMessageNextActions.RequestAccess,
                ChatBotMessageNextActions.Escalate,
                ChatBotMessageNextActions.Dismiss,
                ChatBotMessageNextActions.CorrectRequest,
                ChatBotMessageNextActions.None,
            ],
            ignoreOrder: false);
        values.ShouldNotContain("contact_support");
    }

    private static YamlMappingNode Schema(string name)
        => Mapping(Mapping(LoadContract(), "components"), "schemas").Children[new YamlScalarNode(name)].ShouldBeOfType<YamlMappingNode>();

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

    private static string Scalar(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull();
    }

    private static void AssertCatalogBackedProblemExample(
        YamlMappingNode examples,
        string exampleName,
        string expectedCode,
        string expectedClientAction)
    {
        YamlMappingNode example = examples.Children[new YamlScalarNode(exampleName)].ShouldBeOfType<YamlMappingNode>();
        YamlMappingNode value = Mapping(example, "value");
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(expectedCode);

        Scalar(value, "code").ShouldBe(entry.Code);
        Scalar(value, "title").ShouldBe(entry.Headline);
        Scalar(value, "message").ShouldBe(entry.Reason);
        Scalar(value, "clientAction").ShouldBe(expectedClientAction);
        Scalar(Mapping(value, "details"), "visibility").ShouldBe(ChatBotDetailVisibility.MetadataOnly);
        Scalar(value, "clientAction").ShouldNotBe("contact_support");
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
