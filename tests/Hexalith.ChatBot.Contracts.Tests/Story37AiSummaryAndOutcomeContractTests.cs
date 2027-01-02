using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

/// <summary>
/// Story 3.7 contract and OpenAPI tests for typed AI summary provenance, immutable origin/trust/boundary
/// source fragments, A5/fixture invocation posture, completion states, and untrusted-instruction-detected refusal.
/// </summary>
public static class Story37AiSummaryAndOutcomeContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public static void OpenApiShouldDeclareStory37AiProvenanceBoundaryEnumsAndUntrustedInstructionCode()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");

        Sequence(Mapping(schemas, "AiSummaryCompletionState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["complete", "partial", "stale", "superseded", "failed", "redacted", "missing-source", "unavailable"],
                ignoreOrder: false);

        Sequence(Mapping(schemas, "AiInvocationOrigin"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["live-production", "a5-blocked", "conformance-fixture"], ignoreOrder: false);

        Sequence(Mapping(schemas, "AiOutcomeCategory"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["proposal", "allowed-response", "denied-request", "failed-request", "completed-execution", "ai-summary"],
                ignoreOrder: false);

        // AC5 / ADD:97: all eight named untrusted data origins.
        Sequence(Mapping(schemas, "AiContextFragmentOrigin"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "email-body",
                    "quoted-thread",
                    "attachment",
                    "filename",
                    "extracted-text",
                    "retrieved-project-context",
                    "model-output",
                    "tool-result",
                ],
                ignoreOrder: false);

        // AC5: closed non-promotable trust class and instruction-vs-data boundary enums.
        Sequence(Mapping(schemas, "AiContextTrustClass"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["untrusted-data"], ignoreOrder: false);

        Sequence(Mapping(schemas, "AiInstructionDataBoundary"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["data-only"], ignoreOrder: false);

        YamlMappingNode fragmentSchema = Mapping(schemas, "ProjectConversationAiSourceFragment");
        Scalar(fragmentSchema, "additionalProperties").ShouldBe("false");
        Sequence(fragmentSchema, "required").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                ["sourceEvidenceId", "origin", "trustClass", "instructionDataBoundary", "redactionState", "extractionBoundary"],
                ignoreOrder: false);

        YamlMappingNode provenanceSchema = Mapping(schemas, "ProjectConversationAiSummaryProvenance");
        Scalar(provenanceSchema, "additionalProperties").ShouldBe("false");
        string[] provenanceProps = Mapping(provenanceSchema, "properties").Children.Keys
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();
        foreach (string expected in new[]
        {
            "providerIdentifier",
            "modelIdentifier",
            "modelVersion",
            "sourceFragments",
            "policyVersion",
            "redactionVersion",
            "retentionVersion",
            "completionState",
            "invocationOrigin",
            "outcomeCategory",
            "authorityStatus",
            "safeReasonCode",
            "summaryText",
            "summaryLanguage",
            "isCommittedProjectMessage",
            "replacesSourceAuthority",
            "remediationAction",
        })
        {
            provenanceProps.ShouldContain(expected);
        }

        // AC6: untrusted-instruction-detected in both ChatBotMessageCode and ProjectAiContextPackageExclusion.
        Sequence(Mapping(schemas, "ChatBotMessageCode"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("untrusted-instruction-detected");

        YamlMappingNode exclusionProps = Mapping(Mapping(schemas, "ProjectAiContextPackageExclusion"), "properties");
        Sequence(Mapping(exclusionProps, "reasonCode"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("untrusted-instruction-detected");

        YamlMappingNode packageProps = Mapping(Mapping(schemas, "ProjectAiContextPackage"), "properties");
        foreach (string expected in new[]
        {
            "contextFragments",
            "untrustedInstructionDetected",
            "refusalReasonCode",
            "remediationRequired",
            "quarantinedFragmentReferences",
        })
        {
            packageProps.Children.Keys.OfType<YamlScalarNode>().Select(static k => k.Value).ShouldContain(expected);
        }
    }

    [Fact]
    public static void AiSummaryProvenanceAndSourceFragmentsShouldRoundTripWithoutForbiddenPayloadFields()
    {
        DateTimeOffset generatedAt = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);
        ProjectConversationAiSummaryProvenance provenance = new(
            "conformance-fixture/summary-model+v1.2",
            generatedAt,
            ["msg:intake:001", "att:doc:002"],
            "ai-context:proj-a:4",
            "v1",
            "metadata_only")
        {
            ProviderIdentifier = "conformance-fixture",
            ModelIdentifier = "summary-model",
            ModelVersion = "v1.2",
            SourceFragments =
            [
                new ProjectConversationAiSourceFragment(
                    "msg:intake:001",
                    AiContextFragmentOrigin.EmailBody,
                    AiContextTrustClass.UntrustedData,
                    AiInstructionDataBoundary.DataOnly,
                    "metadata_only",
                    "sanitized-email-body")
                {
                    SourceVersion = 4,
                    FreshnessState = SourceEvidenceFreshness.Fresh,
                    ObservedAtUtc = generatedAt,
                },
                new ProjectConversationAiSourceFragment(
                    "att:doc:002",
                    AiContextFragmentOrigin.Attachment,
                    AiContextTrustClass.UntrustedData,
                    AiInstructionDataBoundary.DataOnly,
                    "metadata_only",
                    "quarantined-attachment-reference")
                {
                    SourceVersion = 2,
                    FreshnessState = SourceEvidenceFreshness.Stale,
                    ObservedAtUtc = generatedAt.AddMinutes(-5),
                },
            ],
            PolicyVersion = "policy-snap-v3",
            RedactionVersion = "chatbot.redaction.v1",
            RetentionVersion = "collaboration_input",
            CompletionState = AiSummaryCompletionState.Complete,
            InvocationOrigin = AiInvocationOrigin.ConformanceFixture,
            OutcomeCategory = AiOutcomeCategory.AiSummary,
            AuthorityStatus = "non-authoritative-ai",
            SafeReasonCode = "low-risk-assistance-generated",
            SummaryText = "Non-authoritative summary citing approved delivery dates.",
            SummaryLanguage = "en",
            IsCommittedProjectMessage = false,
            ReplacesSourceAuthority = false,
        };

        string json = JsonSerializer.Serialize(provenance, WebJson);
        json.ShouldContain("\"completionState\":\"complete\"");
        json.ShouldContain("\"invocationOrigin\":\"conformance-fixture\"");
        json.ShouldContain("\"outcomeCategory\":\"ai-summary\"");
        json.ShouldContain("\"origin\":\"email-body\"");
        json.ShouldContain("\"trustClass\":\"untrusted-data\"");
        json.ShouldContain("\"instructionDataBoundary\":\"data-only\"");
        json.ShouldContain("\"isCommittedProjectMessage\":false");
        json.ShouldContain("\"replacesSourceAuthority\":false");
        json.ShouldNotContain("prompt", Case.Insensitive);
        json.ShouldNotContain("modelOutput", Case.Insensitive);
        json.ShouldNotContain("toolResult", Case.Insensitive);
        json.ShouldNotContain("policyBody", Case.Insensitive);
        json.ShouldNotContain("auditEnvelope", Case.Insensitive);

        ProjectConversationAiSummaryProvenance roundTripped = JsonSerializer
            .Deserialize<ProjectConversationAiSummaryProvenance>(json, WebJson)
            .ShouldNotBeNull();
        roundTripped.ProviderIdentifier.ShouldBe("conformance-fixture");
        roundTripped.ModelVersion.ShouldBe("v1.2");
        roundTripped.CompletionState.ShouldBe(AiSummaryCompletionState.Complete);
        roundTripped.InvocationOrigin.ShouldBe(AiInvocationOrigin.ConformanceFixture);
        roundTripped.SourceFragments.ShouldNotBeNull().Count.ShouldBe(2);
        roundTripped.SourceFragments![0].TrustClass.ShouldBe(AiContextTrustClass.UntrustedData);
        roundTripped.SourceFragments[0].InstructionDataBoundary.ShouldBe(AiInstructionDataBoundary.DataOnly);
    }

    [Theory]
    [InlineData("trusted-instruction")]
    [InlineData("system-policy")]
    [InlineData("approved-authority")]
    public static void ForgedTrustOrInstructionBoundaryTokensShouldFailDeserializationClosed(string forgedToken)
    {
        string forgedTrustJson = $$"""
            {
              "sourceEvidenceId": "msg:001",
              "origin": "email-body",
              "trustClass": "{{forgedToken}}",
              "instructionDataBoundary": "data-only",
              "redactionState": "metadata_only",
              "extractionBoundary": "sanitized-email-body"
            }
            """;
        string forgedBoundaryJson = $$"""
            {
              "sourceEvidenceId": "msg:001",
              "origin": "email-body",
              "trustClass": "untrusted-data",
              "instructionDataBoundary": "{{forgedToken}}",
              "redactionState": "metadata_only",
              "extractionBoundary": "sanitized-email-body"
            }
            """;

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<ProjectConversationAiSourceFragment>(forgedTrustJson, WebJson));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<ProjectConversationAiSourceFragment>(forgedBoundaryJson, WebJson));
    }

    [Fact]
    public static void UntrustedInstructionDetectedShouldResolveToTerminalBlockedCatalogEntry()
    {
        ChatBotRefusalReasonCodes.UntrustedInstructionDetected.ShouldBe("untrusted-instruction-detected");
        ChatBotMessageCodes.UntrustedInstructionDetected.ShouldBe("untrusted-instruction-detected");

        ChatBotMessageCatalogEntry entry = ChatBotRefusalReasonCodes.CatalogEntryFor(ChatBotRefusalReasonCodes.UntrustedInstructionDetected);
        entry.Code.ShouldBe("untrusted-instruction-detected");
        entry.State.ShouldBe("blocked");
        entry.IsTerminal.ShouldBeTrue();
        entry.Headline.Length.ShouldBeLessThanOrEqualTo(80);
        entry.NextAction.ShouldBe(ChatBotMessageNextActions.CorrectRequest);
        entry.DisabledActionReason.ShouldBe(ChatBotDisabledActionReasons.PolicyBlocked);
        entry.DetailVisibility.ShouldBe(ChatBotDetailVisibility.MetadataOnly);
    }

    [Fact]
    public static void OptionalStory37DtoPropertiesShouldOmitNullsOnSerializationForOpenApi30Compliance()
    {
        ProjectConversationAiSummaryProvenance minimalProvenance = new(
            "unavailable",
            new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero),
            [],
            null,
            null,
            "redacted");
        string provenanceJson = JsonSerializer.Serialize(minimalProvenance, WebJson);
        provenanceJson.ShouldNotContain("providerIdentifier");
        provenanceJson.ShouldNotContain("modelIdentifier");
        provenanceJson.ShouldNotContain("modelVersion");
        provenanceJson.ShouldNotContain("summaryText");
        provenanceJson.ShouldNotContain("summaryLanguage");
        provenanceJson.ShouldNotContain("remediationAction");

        ProjectConversationAiSourceFragment minimalFragment = new(
            "evidence-001",
            AiContextFragmentOrigin.EmailBody,
            AiContextTrustClass.UntrustedData,
            AiInstructionDataBoundary.DataOnly,
            "metadata_only",
            "sanitized-email-body");
        string fragmentJson = JsonSerializer.Serialize(minimalFragment, WebJson);
        fragmentJson.ShouldNotContain("sourceVersion");
        fragmentJson.ShouldNotContain("freshnessState");
        fragmentJson.ShouldNotContain("observedAtUtc");

        ProjectAiContextPackage minimalPackage = new(
            "tenant-ref",
            "project-alpha",
            "policy-1",
            "metadata_only",
            "collaboration_input",
            "disabled",
            "pkg-1",
            "v1",
            ProjectAiContextPackage.SchemaVersionValue,
            1,
            "corr-1",
            [],
            [],
            [],
            "m365-mailbox-intake",
            ProjectAiContextPackage.DerivationKernelVersionValue);
        string packageJson = JsonSerializer.Serialize(minimalPackage, WebJson);
        packageJson.ShouldNotContain("contextFragments");
        packageJson.ShouldNotContain("untrustedInstructionDetected");
        packageJson.ShouldNotContain("refusalReasonCode");
        packageJson.ShouldNotContain("remediationRequired");
        packageJson.ShouldNotContain("quarantinedFragmentReferences");
    }

    private static YamlMappingNode LoadContract()
    {
        string path = Path.Combine(LocateRepositoryRoot(), "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml");
        using StringReader reader = new(File.ReadAllText(path));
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

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root unavailable.");
    }
}
