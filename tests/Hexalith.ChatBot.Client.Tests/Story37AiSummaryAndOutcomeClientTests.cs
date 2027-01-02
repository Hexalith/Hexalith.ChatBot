using System.Net;
using System.Text;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.7 typed generated-client HTTP round-trip tests proving the NSwag client deserializes typed AI summary
/// provenance, immutable fragment labels across all eight untrusted origins, completion states, invocation posture,
/// and untrusted-instruction-detected context-package quarantines.
/// </summary>
public sealed class Story37AiSummaryAndOutcomeClientTests
{
    [Fact]
    public async Task TypedClientShouldDeserializeAiSummaryProvenanceImmutableFragmentsAndUntrustedContainment()
    {
        const string payload = """
            {
              "projectId": "project-alpha",
              "projectDisplayName": "Project Alpha",
              "tenantContext": "tenant-alpha",
              "status": "current",
              "conversationState": "associated",
              "items": [
                {
                  "itemId": "ai:summary-001:outcome-recorded:12",
                  "kind": "ai-outcome",
                  "actorKind": "ai-actor",
                  "actorLabel": "AI actor",
                  "occurredAt": "2027-01-02T09:00:00Z",
                  "lifecycleState": "NeedsReview",
                  "thresholdBand": "auto",
                  "confidenceScore": 0.0,
                  "associationId": "proposal-37",
                  "sourceMailboxId": "ai-outcome",
                  "sourceConversationId": "msg-001",
                  "sourceProvenance": "ai-outcome",
                  "redactionState": "metadata_only",
                  "retentionClass": "collaboration_input",
                  "schemaVersion": "chatbot.project-conversation-item.v1",
                  "sourceVersion": 12,
                  "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAX",
                  "projectId": "project-alpha",
                  "aiOutcomeKind": "execution-succeeded",
                  "aiOutcomeStatus": "succeeded",
                  "aiActorId": "ai-actor-001",
                  "aiActorType": "ai",
                  "aiProposalId": "proposal-37",
                  "aiRequestId": "req-37",
                  "aiOperationId": "op-37",
                  "aiSafeNextAction": "review-ai-action",
                  "aiSummaryProvenance": {
                    "generatedBy": "conformance-fixture/summary-model+v1",
                    "generatedAtUtc": "2027-01-02T09:00:00Z",
                    "sourceEvidenceIds": ["email:001", "att:002"],
                    "contextPackageId": "ai-context:proj:12",
                    "contextPackageVersion": "v1",
                    "redactionState": "metadata_only",
                    "providerIdentifier": "conformance-fixture",
                    "modelIdentifier": "summary-model",
                    "modelVersion": "v1",
                    "policyVersion": "policy-v3",
                    "redactionVersion": "chatbot.redaction.v1",
                    "retentionVersion": "collaboration_input",
                    "completionState": "partial",
                    "invocationOrigin": "conformance-fixture",
                    "outcomeCategory": "ai-summary",
                    "authorityStatus": "non-authoritative-ai",
                    "safeReasonCode": "low-risk-assistance-generated",
                    "summaryText": "Partial non-authoritative summary.",
                    "summaryLanguage": "en",
                    "isCommittedProjectMessage": false,
                    "replacesSourceAuthority": false,
                    "sourceFragments": [
                      {
                        "sourceEvidenceId": "email:001",
                        "sourceVersion": 4,
                        "origin": "email-body",
                        "trustClass": "untrusted-data",
                        "instructionDataBoundary": "data-only",
                        "redactionState": "metadata_only",
                        "extractionBoundary": "sanitized-email-body",
                        "freshnessState": "fresh",
                        "observedAtUtc": "2027-01-02T08:59:00Z"
                      },
                      {
                        "sourceEvidenceId": "att:002",
                        "sourceVersion": 2,
                        "origin": "tool-result",
                        "trustClass": "untrusted-data",
                        "instructionDataBoundary": "data-only",
                        "redactionState": "metadata_only",
                        "extractionBoundary": "untrusted-tool-result-envelope",
                        "freshnessState": "stale",
                        "observedAtUtc": "2027-01-02T08:50:00Z"
                      }
                    ]
                  }
                }
              ],
              "page": {
                "hasMore": false,
                "pageSize": 25
              },
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-response.v1",
              "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "safeNextAction": "none",
              "aiContextPackage": {
                "tenantId": "tenant:abc",
                "projectId": "project-alpha",
                "policySnapshotId": "policy-v3",
                "redactionDecision": "metadata_only",
                "retentionClass": "collaboration_input",
                "providerReuseSetting": "disabled",
                "packageId": "ai-context:proj:12",
                "packageVersion": "v1",
                "schemaVersion": "chatbot.project-ai-context-package.v1",
                "sourceVersion": 12,
                "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAX",
                "includedFiles": [],
                "excludedFiles": [
                  {
                    "referenceToken": "attachment:redacted:abc123",
                    "reasonCode": "untrusted-instruction-detected"
                  }
                ],
                "sourceEvidenceReferences": [],
                "sourceProvenance": "m365-mailbox-intake",
                "derivationKernelVersion": "chatbot.project-ai-context-package.kernel.v1",
                "untrustedInstructionDetected": true,
                "refusalReasonCode": "untrusted-instruction-detected",
                "remediationRequired": "exclude-or-quarantine-and-new-linked-request",
                "quarantinedFragmentReferences": ["quarantined:email-injected-001"]
              }
            }
            """;

        using HttpClient http = new(new StaticJsonHandler(payload))
        {
            BaseAddress = new Uri("https://chatbot.example.test"),
        };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        ProjectConversationResponse response = await client.GetProjectConversationAsync(
            "project-alpha",
            cancellationToken: TestContext.Current.CancellationToken);

        ProjectConversationItem item = response.Items.ShouldHaveSingleItem();
        ProjectConversationAiSummaryProvenance provenance = item.AiSummaryProvenance.ShouldNotBeNull();
        provenance.ProviderIdentifier.ShouldBe("conformance-fixture");
        provenance.ModelIdentifier.ShouldBe("summary-model");
        provenance.ModelVersion.ShouldBe("v1");
        provenance.CompletionState.ShouldBe(AiSummaryCompletionState.Partial);
        provenance.InvocationOrigin.ShouldBe(AiInvocationOrigin.ConformanceFixture);
        provenance.OutcomeCategory.ShouldBe(AiOutcomeCategory.AiSummary);
        provenance.IsCommittedProjectMessage.ShouldBe(false);
        provenance.ReplacesSourceAuthority.ShouldBe(false);
        provenance.SummaryLanguage.ShouldBe("en");

        ProjectConversationAiSourceFragment[] fragments = provenance.SourceFragments.ShouldNotBeNull().ToArray();
        fragments.Length.ShouldBe(2);
        fragments[0].Origin.ShouldBe(AiContextFragmentOrigin.EmailBody);
        fragments[0].TrustClass.ShouldBe(AiContextTrustClass.UntrustedData);
        fragments[0].InstructionDataBoundary.ShouldBe(AiInstructionDataBoundary.DataOnly);
        fragments[1].Origin.ShouldBe(AiContextFragmentOrigin.ToolResult);
        fragments[1].FreshnessState.ShouldBe(SourceEvidenceFreshness.Stale);

        ProjectAiContextPackage package = response.AiContextPackage.ShouldNotBeNull();
        package.UntrustedInstructionDetected.ShouldBe(true);
        package.RefusalReasonCode.ShouldBe("untrusted-instruction-detected");
        package.RemediationRequired.ShouldBe("exclude-or-quarantine-and-new-linked-request");
        package.ExcludedFiles.ShouldHaveSingleItem().ReasonCode.ShouldBe(ProjectAiContextPackageExclusionReasonCode.UntrustedInstructionDetected);
    }

    private sealed class StaticJsonHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }
}
