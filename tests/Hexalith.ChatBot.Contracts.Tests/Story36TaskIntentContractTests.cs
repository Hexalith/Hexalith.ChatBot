using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

/// <summary>
/// Story 3.6 contract and OpenAPI spine tests for the independently versioned TaskIntentDetector schema.
/// </summary>
public static class Story36TaskIntentContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public static void OpenApiShouldDeclareIndependentTaskIntentEnumsEvidenceAndAdditiveClassificationFields()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");

        // Closed 4-label categorical contract: "actionable" is never a fifth model label.
        Sequence(Mapping(schemas, "TaskIntentCategory"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["informational", "request-information", "request-action", "request-decision"], ignoreOrder: false);

        // Typed evaluation states covering determinate, indeterminate, and fail-closed error conditions.
        Sequence(Mapping(schemas, "TaskIntentEvaluationState"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "classified",
                    "indeterminate",
                    "low-confidence",
                    "conflicting-evidence",
                    "source-version-mismatch",
                    "malformed-offsets",
                    "detector-failure",
                    "detector-unavailable",
                    "provider-unavailable",
                    "redacted",
                ],
                ignoreOrder: false);

        YamlMappingNode evidenceSchema = Mapping(schemas, "ProjectConversationIntentEvidence");
        Scalar(evidenceSchema, "additionalProperties").ShouldBe("false");
        string[] evidenceRequired = Sequence(evidenceSchema, "required").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();
        evidenceRequired.ShouldBe(["evidenceReference", "startOffset", "endOffset", "redactionState"], ignoreOrder: false);

        YamlMappingNode classificationSchema = Mapping(schemas, "ProjectConversationItemClassification");
        Scalar(classificationSchema, "additionalProperties").ShouldBe("false");
        string[] classificationProps = Mapping(classificationSchema, "properties").Children.Keys
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ToArray();

        foreach (string expected in new[]
        {
            "intentCategory",
            "evaluationState",
            "detectorVersion",
            "detectorArtifactId",
            "evaluatedAtUtc",
            "sourceMessageId",
            "sourceMessageVersion",
            "evidenceVersion",
            "sourceProvenance",
            "retentionClass",
            "correlationId",
            "evidenceOffsets",
            "safeGuidanceCode",
        })
        {
            classificationProps.ShouldContain(expected);
        }

        // AC2: TaskIntent classification must never carry association thresholds, risk class, or approval disposition.
        foreach (string forbidden in new[]
        {
            "riskClass",
            "aiRiskClass",
            "thresholdBand",
            "activeHighThreshold",
            "approvalStatus",
            "approved",
            "lowRisk",
            "executable",
        })
        {
            classificationProps.ShouldNotContain(forbidden);
        }
    }

    [Theory]
    [InlineData(TaskIntentCategory.Informational, "informational", ProjectConversationClassificationKind.Informational)]
    [InlineData(TaskIntentCategory.RequestInformation, "request-information", ProjectConversationClassificationKind.Actionable)]
    [InlineData(TaskIntentCategory.RequestAction, "request-action", ProjectConversationClassificationKind.Actionable)]
    [InlineData(TaskIntentCategory.RequestDecision, "request-decision", ProjectConversationClassificationKind.Actionable)]
    public static void TaskIntentClassificationShouldRoundTripEveryClosedCategoryWithOffsets(
        TaskIntentCategory category,
        string expectedWireCategory,
        ProjectConversationClassificationKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedWireCategory);
        DateTimeOffset evaluatedAt = new(2026, 12, 31, 14, 0, 0, TimeSpan.Zero);
        ProjectConversationItemClassification dto = new(
            kind,
            "chatbot.task-intent-detector.m0.v1",
            0.88,
            $"task_intent_classified_{expectedWireCategory.Replace("-", "_", StringComparison.Ordinal)}",
            ["intent:offset:001"],
            "metadata_only")
        {
            IntentCategory = category,
            EvaluationState = TaskIntentEvaluationState.Classified,
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
            DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
            EvaluatedAtUtc = evaluatedAt,
            SourceMessageId = "msg-001",
            SourceMessageVersion = 3,
            EvidenceVersion = 3,
            SourceProvenance = "m365-mailbox-intake",
            RetentionClass = "collaboration_input",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            EvidenceOffsets =
            [
                new ProjectConversationIntentEvidence("intent:offset:001", 0, 14, "permitted", "Please approve"),
            ],
            SafeGuidanceCode = "intent_guidance_actionable_governed_review",
        };

        string json = JsonSerializer.Serialize(dto, WebJson);
        json.ShouldContain($"\"intentCategory\":\"{expectedWireCategory}\"");
        json.ShouldContain("\"evaluationState\":\"classified\"");
        json.ShouldContain("\"detectorVersion\":\"chatbot.task-intent-detector.m0.v1\"");
        json.ShouldContain("\"detectorArtifactId\":\"chatbot.task-intent-detector.artifact.m0.v1\"");
        json.ShouldContain("\"excerpt\":\"Please approve\"");

        ProjectConversationItemClassification roundTripped = JsonSerializer
            .Deserialize<ProjectConversationItemClassification>(json, WebJson)
            .ShouldNotBeNull();
        roundTripped.IntentCategory.ShouldBe(category);
        roundTripped.EvaluationState.ShouldBe(TaskIntentEvaluationState.Classified);
        roundTripped.EvidenceOffsets.ShouldNotBeNull().ShouldHaveSingleItem().Excerpt.ShouldBe("Please approve");
    }

    [Theory]
    [InlineData(TaskIntentEvaluationState.Indeterminate, "indeterminate")]
    [InlineData(TaskIntentEvaluationState.LowConfidence, "low-confidence")]
    [InlineData(TaskIntentEvaluationState.ConflictingEvidence, "conflicting-evidence")]
    [InlineData(TaskIntentEvaluationState.SourceVersionMismatch, "source-version-mismatch")]
    [InlineData(TaskIntentEvaluationState.MalformedOffsets, "malformed-offsets")]
    [InlineData(TaskIntentEvaluationState.DetectorFailure, "detector-failure")]
    [InlineData(TaskIntentEvaluationState.DetectorUnavailable, "detector-unavailable")]
    [InlineData(TaskIntentEvaluationState.ProviderUnavailable, "provider-unavailable")]
    [InlineData(TaskIntentEvaluationState.Redacted, "redacted")]
    public static void TaskIntentErrorAndIndeterminateStatesShouldOmitCategoryAndExcerpts(
        TaskIntentEvaluationState state,
        string expectedWireState)
    {
        ProjectConversationItemClassification dto = new(
            ProjectConversationClassificationKind.Informational,
            "chatbot.task-intent-detector.m0.v1",
            0.0,
            "task_intent_manual_review",
            [],
            state == TaskIntentEvaluationState.Redacted ? "redacted" : "unavailable")
        {
            IntentCategory = null,
            EvaluationState = state,
            DetectorVersion = "chatbot.task-intent-detector.m0.v1",
            DetectorArtifactId = "chatbot.task-intent-detector.artifact.m0.v1",
            SafeGuidanceCode = "intent_guidance_indeterminate_manual_review",
        };

        string json = JsonSerializer.Serialize(dto, WebJson);
        json.ShouldContain($"\"evaluationState\":\"{expectedWireState}\"");
        json.ShouldNotContain("\"intentCategory\"");
        json.ShouldNotContain("\"excerpt\"");
    }

    private static YamlMappingNode LoadContract()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Hexalith.ChatBot.slnx")))
        {
            dir = dir.Parent;
        }

        string path = Path.Combine(
            (dir ?? throw new InvalidOperationException("Repository root not found.")).FullName,
            "src",
            "Hexalith.ChatBot.Contracts",
            "openapi",
            "hexalith.chatbot.v1.yaml");
        using StreamReader reader = File.OpenText(path);
        YamlStream yaml = new();
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static YamlMappingNode Mapping(YamlMappingNode parent, string key)
        => (YamlMappingNode)parent.Children[new YamlScalarNode(key)];

    private static YamlSequenceNode Sequence(YamlMappingNode parent, string key)
        => (YamlSequenceNode)parent.Children[new YamlScalarNode(key)];

    private static string Scalar(YamlMappingNode parent, string key)
        => ((YamlScalarNode)parent.Children[new YamlScalarNode(key)]).Value.ShouldNotBeNull();
}
