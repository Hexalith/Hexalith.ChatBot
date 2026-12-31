using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

/// <summary>
/// Story 3.4 contract spine tests verifying OpenAPI 3.1 declarations and DTO round-trip fidelity for
/// "Why this project" explanation fields, preserved original decision summaries, and project-scoped query parameters.
/// </summary>
public sealed class Story34WhyThisProjectContractTests
{
    private static readonly string OpenApiPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml"));

    [Fact]
    public void OpenApiShouldDeclareProjectScopedWhyExplanationParametersAndSchemas()
    {
        File.Exists(OpenApiPath).ShouldBeTrue($"OpenAPI contract not found at {OpenApiPath}");
        string yaml = File.ReadAllText(OpenApiPath);

        yaml.ShouldContain("operationId: GetAssociationRoutingStatus");
        yaml.ShouldContain("- name: projectId");
        yaml.ShouldContain("candidateVisibilityRule:");
        yaml.ShouldContain("- authorized-candidates-only");
        yaml.ShouldContain("- current-project-only");
        yaml.ShouldContain("- redacted-scope");
        yaml.ShouldContain("activeHighThreshold:");
        yaml.ShouldContain("requiredEvidenceClasses:");
        yaml.ShouldContain("evidenceConflictFree:");
        yaml.ShouldContain("explanationAiInferenceUsed:");
        yaml.ShouldContain("correctionInfluenceParticipated:");
        yaml.ShouldContain("aiContextBlocked:");
        yaml.ShouldContain("originalDecisionSummary:");
        yaml.ShouldContain("permittedRationaleSummary:");
        yaml.ShouldContain("AssociationDecisionSummary:");
        yaml.ShouldContain("$ref: \"#/components/schemas/AssociationDecisionSummary\"");
    }

    [Fact]
    public void AssociationRoutingStatusShouldRoundTripStory34ExplanationFields()
    {
        DateTimeOffset observedAt = new(2026, 6, 20, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset expiresAt = observedAt.AddMinutes(30);
        AssociationDecisionSummary original = new(
            AssociationScoringOutcome.AutoAssociated,
            AssociationThresholdBand.Auto,
            0.94,
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v3",
            observedAt,
            "metadata_only",
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            AssociationDecisionKind.Associate,
            "system-scorer",
            "system",
            "01ARZ3NDEKTSV4RRFFQ69G5FA1",
            "project-alpha");

        AssociationRoutingStatus status = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "mailbox-001",
            "conv-001",
            "thread-001",
            LifecycleState.Correcting,
            AssociationScoringOutcome.AutoAssociated,
            AssociationThresholdBand.Auto,
            0.94,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched, AssociationReasonCode.RequiredEvidencePresent],
            [],
            [],
            "association-thresholds.m0.default.v1",
            [
                new AssociationEvidenceReference(
                    "explicit:project-alpha",
                    new string('a', 64),
                    "explicit-project-identifier",
                    "explicit-project-identifier",
                    "PRJ-ALPHA",
                    "available",
                    "metadata_only",
                    "fresh",
                    0.94)
                {
                    ObservedAtUtc = observedAt,
                    ExpiresAtUtc = expiresAt,
                    RetentionClass = "collaboration_input",
                },
            ],
            "association-deterministic.kernel.m0.v3",
            observedAt,
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            3,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            [],
            [])
        {
            CandidateVisibilityRule = "current-project-only",
            ActiveHighThreshold = 0.90,
            RequiredEvidenceClasses = [AssociationSignalClass.ExplicitProjectIdentifier],
            EvidenceConflictFree = true,
            ExplanationAiInferenceUsed = false,
            CorrectionInfluenceParticipated = false,
            AiContextBlocked = true,
            OriginalDecisionSummary = original,
            PermittedRationaleSummary = "Reassigned to confirmed client delivery project.",
        };

        string json = JsonSerializer.Serialize(status, JsonSerializerOptions.Web);
        AssociationRoutingStatus deserialized = JsonSerializer.Deserialize<AssociationRoutingStatus>(json, JsonSerializerOptions.Web).ShouldNotBeNull();

        deserialized.CandidateVisibilityRule.ShouldBe("current-project-only");
        deserialized.ActiveHighThreshold.ShouldBe(0.90);
        deserialized.RequiredEvidenceClasses.ShouldBe([AssociationSignalClass.ExplicitProjectIdentifier]);
        deserialized.EvidenceConflictFree.ShouldBe(true);
        deserialized.ExplanationAiInferenceUsed.ShouldBe(false);
        deserialized.CorrectionInfluenceParticipated.ShouldBe(false);
        deserialized.AiContextBlocked.ShouldBe(true);
        deserialized.PermittedRationaleSummary.ShouldBe("Reassigned to confirmed client delivery project.");
        deserialized.OriginalDecisionSummary.ShouldNotBeNull();
        deserialized.OriginalDecisionSummary.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        deserialized.OriginalDecisionSummary.ThresholdPolicyVersion.ShouldBe("association-thresholds.m0.default.v1");
        deserialized.OriginalDecisionSummary.KernelVersion.ShouldBe("association-deterministic.kernel.m0.v3");
        deserialized.OriginalDecisionSummary.ProjectId.ShouldBe("project-alpha");
        deserialized.EvidenceRefs.ShouldHaveSingleItem().ObservedAtUtc.ShouldBe(observedAt);
        deserialized.EvidenceRefs[0].ExpiresAtUtc.ShouldBe(expiresAt);
    }
}
