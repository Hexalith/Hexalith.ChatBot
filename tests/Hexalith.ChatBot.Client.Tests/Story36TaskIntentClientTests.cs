using Hexalith.ChatBot.Client.Generated;

using Newtonsoft.Json;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.6 generated-client deserialization tests covering every intent category and typed error/indeterminate state.
/// </summary>
public static class Story36TaskIntentClientTests
{
    [Theory]
    [InlineData("informational", TaskIntentCategory.Informational, ProjectConversationClassificationKind.Informational)]
    [InlineData("request-information", TaskIntentCategory.RequestInformation, ProjectConversationClassificationKind.Actionable)]
    [InlineData("request-action", TaskIntentCategory.RequestAction, ProjectConversationClassificationKind.Actionable)]
    [InlineData("request-decision", TaskIntentCategory.RequestDecision, ProjectConversationClassificationKind.Actionable)]
    public static void GeneratedClientShouldDeserializeClassifiedIntentCategoryAndOffsets(
        string wireCategory,
        TaskIntentCategory expectedCategory,
        ProjectConversationClassificationKind expectedKind)
    {
        string kindWire = expectedKind == ProjectConversationClassificationKind.Actionable ? "actionable" : "informational";
        string json = $$"""
            {
              "kind": "{{kindWire}}",
              "kernelVersion": "chatbot.task-intent-detector.m0.v1",
              "confidenceScore": 0.87,
              "messageCode": "task_intent_classified",
              "sourceEvidenceIds": ["intent:offset:001"],
              "redactionState": "metadata_only",
              "intentCategory": "{{wireCategory}}",
              "evaluationState": "classified",
              "detectorVersion": "chatbot.task-intent-detector.m0.v1",
              "detectorArtifactId": "chatbot.task-intent-detector.artifact.m0.v1",
              "evaluatedAtUtc": "2026-12-31T14:00:00Z",
              "sourceMessageId": "msg-001",
              "sourceMessageVersion": 4,
              "evidenceVersion": 4,
              "sourceProvenance": "m365-mailbox-intake",
              "retentionClass": "collaboration_input",
              "correlationId": "corr-001",
              "evidenceOffsets": [
                {
                  "evidenceReference": "intent:offset:001",
                  "startOffset": 0,
                  "endOffset": 14,
                  "redactionState": "permitted",
                  "excerpt": "Please approve"
                }
              ],
              "safeGuidanceCode": "intent_guidance_actionable_governed_review"
            }
            """;

        ProjectConversationItemClassification parsed = JsonConvert
            .DeserializeObject<ProjectConversationItemClassification>(json)
            .ShouldNotBeNull();

        parsed.Kind.ShouldBe(expectedKind);
        parsed.IntentCategory.ShouldBe(expectedCategory);
        parsed.EvaluationState.ShouldBe(TaskIntentEvaluationState.Classified);
        parsed.DetectorVersion.ShouldBe("chatbot.task-intent-detector.m0.v1");
        parsed.DetectorArtifactId.ShouldBe("chatbot.task-intent-detector.artifact.m0.v1");
        parsed.SourceMessageVersion.ShouldBe(4);
        parsed.EvidenceOffsets.ShouldNotBeNull().ShouldHaveSingleItem().Excerpt.ShouldBe("Please approve");
    }

    [Theory]
    [InlineData("indeterminate", TaskIntentEvaluationState.Indeterminate)]
    [InlineData("low-confidence", TaskIntentEvaluationState.LowConfidence)]
    [InlineData("conflicting-evidence", TaskIntentEvaluationState.ConflictingEvidence)]
    [InlineData("source-version-mismatch", TaskIntentEvaluationState.SourceVersionMismatch)]
    [InlineData("malformed-offsets", TaskIntentEvaluationState.MalformedOffsets)]
    [InlineData("detector-failure", TaskIntentEvaluationState.DetectorFailure)]
    [InlineData("detector-unavailable", TaskIntentEvaluationState.DetectorUnavailable)]
    [InlineData("provider-unavailable", TaskIntentEvaluationState.ProviderUnavailable)]
    [InlineData("redacted", TaskIntentEvaluationState.Redacted)]
    public static void GeneratedClientShouldDeserializeEveryTypedErrorAndIndeterminateState(
        string wireState,
        TaskIntentEvaluationState expectedState)
    {
        string json = $$"""
            {
              "kind": "informational",
              "kernelVersion": "chatbot.task-intent-detector.m0.v1",
              "confidenceScore": 0.0,
              "messageCode": "task_intent_manual_review",
              "sourceEvidenceIds": [],
              "redactionState": "unavailable",
              "evaluationState": "{{wireState}}",
              "detectorVersion": "chatbot.task-intent-detector.m0.v1",
              "detectorArtifactId": "chatbot.task-intent-detector.artifact.m0.v1",
              "safeGuidanceCode": "intent_guidance_indeterminate_manual_review"
            }
            """;

        ProjectConversationItemClassification parsed = JsonConvert
            .DeserializeObject<ProjectConversationItemClassification>(json)
            .ShouldNotBeNull();

        parsed.EvaluationState.ShouldBe(expectedState);
        parsed.IntentCategory.ShouldBeNull();
        parsed.EvidenceOffsets.ShouldBeNull();
    }
}
