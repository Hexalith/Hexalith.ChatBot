using System.Net;
using System.Text;

using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.4 typed client tests verifying <see cref="ChatBotClient.GetProjectAssociationExplanationAsync"/>
/// query parameter transmission, validation, and deserialization of explanation metadata.
/// </summary>
public sealed class Story34WhyThisProjectClientTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ProjectId = "project-alpha";

    [Fact]
    public async Task GetProjectAssociationExplanationShouldSendProjectIdQueryAndDeserializeStory34Fields()
    {
        string body = $$"""
            {
              "associationId": "{{AssociationId}}",
              "intakeId": "{{IntakeId}}",
              "sourceMailboxId": "mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceThreadId": "thread-001",
              "lifecycleState": "Correcting",
              "outcome": "auto-associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.94,
              "reasonCodes": ["explicit-project-identifier-matched", "required-evidence-present"],
              "candidates": [],
              "exclusions": [],
              "thresholdPolicyVersion": "association-thresholds.m0.default.v1",
              "evidenceRefs": [
                {
                  "evidenceReference": "explicit:project-alpha",
                  "evidenceFingerprint": "{{new string('a', 64)}}",
                  "evidenceKind": "explicit-project-identifier",
                  "signalClass": "explicit-project-identifier",
                  "matchedValueDisplayToken": "PRJ-ALPHA",
                  "visibilityState": "available",
                  "redactionState": "metadata_only",
                  "freshnessState": "expired",
                  "observedAt": "2026-06-20T10:00:00+00:00",
                  "expiresAt": "2026-06-20T10:30:00+00:00",
                  "confidenceContribution": 0.94
                }
              ],
              "kernelVersion": "association-deterministic.kernel.m0.v3",
              "detectedAt": "2026-06-20T10:00:00+00:00",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.association-routing-status.v1",
              "sourceVersion": 3,
              "correlationId": "{{CorrelationId}}",
              "disabledActionReasonCodes": ["evidence-expired"],
              "nextActionReasonCodes": ["association_correction_propagation_pending"],
              "candidateVisibilityRule": "current-project-only",
              "activeHighThreshold": 0.9,
              "requiredEvidenceClasses": ["explicit-project-identifier"],
              "evidenceConflictFree": true,
              "explanationAiInferenceUsed": false,
              "correctionInfluenceParticipated": false,
              "aiContextBlocked": true,
              "decisionNoteRedactionState": "redacted",
              "correctionRationaleRedactionState": "metadata_only",
              "permittedRationaleSummary": "Moved to authorized billing project.",
              "originalDecisionSummary": {
                "outcome": "auto-associated",
                "thresholdBand": "auto",
                "confidenceScore": 0.94,
                "thresholdPolicyVersion": "association-thresholds.m0.default.v1",
                "kernelVersion": "association-deterministic.kernel.m0.v3",
                "decidedAt": "2026-06-20T10:00:00+00:00",
                "redactionState": "redacted",
                "reasonCodes": ["explicit-project-identifier-matched", "required-evidence-present"],
                "decisionKind": "associate",
                "actorId": "system-scorer",
                "actorType": "system"
              }
            }
            """;

        CapturingHandler handler = new(HttpStatusCode.OK, body);
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://chatbot.local/") };
        ChatBotClient client = new(new Generated.Client(httpClient));

        AssociationRoutingStatus status = await client.GetProjectAssociationExplanationAsync(
            ProjectId,
            AssociationId,
            CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        handler.LastPath.ShouldBe($"/api/v1/associations/{AssociationId}/routing-status");
        handler.LastQuery.ShouldBe($"?projectId={ProjectId}");
        status.CandidateVisibilityRule.ShouldBe(AssociationRoutingStatusCandidateVisibilityRule.CurrentProjectOnly);
        status.ActiveHighThreshold.ShouldBe(0.9);
        status.RequiredEvidenceClasses.ShouldNotBeNull().ShouldBe([AssociationSignalClass.ExplicitProjectIdentifier]);
        status.EvidenceConflictFree.ShouldBe(true);
        status.ExplanationAiInferenceUsed.ShouldBe(false);
        status.CorrectionInfluenceParticipated.ShouldBe(false);
        status.AiContextBlocked.ShouldBe(true);
        status.DecisionNoteRedactionState.ShouldBe(AssociationRoutingStatusDecisionNoteRedactionState.Redacted);
        status.CorrectionRationaleRedactionState.ShouldBe(AssociationRoutingStatusCorrectionRationaleRedactionState.Metadata_only);
        status.PermittedRationaleSummary.ShouldBe("Moved to authorized billing project.");
        status.OriginalDecisionSummary.ShouldNotBeNull();
        status.OriginalDecisionSummary.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        status.OriginalDecisionSummary.RedactionState.ShouldBe(AssociationDecisionSummaryRedactionState.Redacted);
        status.OriginalDecisionSummary.ProjectId.ShouldBeNull();
        status.DisabledActionReasonCodes.ShouldContain("evidence-expired");
        AssociationEvidenceReference evidence = status.EvidenceRefs.ShouldHaveSingleItem();
        evidence.FreshnessState.ShouldBe(AssociationEvidenceReferenceFreshnessState.Expired);
        evidence.ObservedAt.ShouldBe(new DateTimeOffset(2026, 6, 20, 10, 0, 0, TimeSpan.Zero));
        evidence.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 6, 20, 10, 30, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("user@example.com")]
    [InlineData("project\nalpha")]
    [InlineData("project..alpha")]
    [InlineData("*")]
    [InlineData("project alpha")]
    public void GetProjectAssociationExplanationShouldRejectInvalidProjectIdsBeforeTransport(string invalidProjectId)
    {
        CapturingHandler handler = new(HttpStatusCode.OK, "{}");
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://chatbot.local/") };
        ChatBotClient client = new(new Generated.Client(httpClient));

        Should.Throw<ArgumentException>(() => client.GetProjectAssociationExplanationAsync(invalidProjectId, AssociationId));
        handler.CallCount.ShouldBe(0);
    }

    [Fact]
    public void GetProjectAssociationExplanationShouldRejectNonUlidAssociationIdBeforeTransport()
    {
        CapturingHandler handler = new(HttpStatusCode.OK, "{}");
        using HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://chatbot.local/") };
        ChatBotClient client = new(new Generated.Client(httpClient));

        Should.Throw<ArgumentException>(() => client.GetProjectAssociationExplanationAsync(ProjectId, "not-a-ulid"));
        handler.CallCount.ShouldBe(0);
    }

    private sealed class CapturingHandler(HttpStatusCode statusCode, string responseBody) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string? LastPath { get; private set; }
        public string? LastQuery { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastPath = request.RequestUri?.AbsolutePath;
            LastQuery = request.RequestUri?.Query;
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            });
        }
    }
}
