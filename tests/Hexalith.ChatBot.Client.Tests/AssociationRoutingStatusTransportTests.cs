using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Client.Generated;

using Shouldly;

using GeneratedClient = Hexalith.ChatBot.Client.Generated.Client;
using Queries = Hexalith.ChatBot.Contracts.Queries;

namespace Hexalith.ChatBot.Client.Tests;

public sealed class AssociationRoutingStatusTransportTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";

    [Fact]
    public async Task GetAssociationRoutingStatusShouldReadMetadataOnlyStatusWithCorrelationHeaders()
    {
        CapturingHandler handler = new(HttpStatusCode.OK, SuccessBody());
        GeneratedClient client = NewClient(handler);

        AssociationRoutingStatus status = await client.GetAssociationRoutingStatusAsync(
            AssociationId,
            null,
            null,
            CorrelationId,
            TaskId,
            TestContext.Current.CancellationToken);

        handler.LastMethod.ShouldBe(HttpMethod.Get);
        handler.LastPath.ShouldBe($"/api/v1/associations/{AssociationId}/routing-status");
        handler.LastCorrelationId.ShouldBe(CorrelationId);
        handler.LastTaskId.ShouldBe(TaskId);
        status.AssociationId.ShouldBe(AssociationId);
        status.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        status.CorrectionHistory.ShouldBeNull();
        status.CorrectionProgress.ShouldBeNull();
        status.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        status.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        status.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        status.CanResume.ShouldBe(false);
        status.DecisionEnvelopeId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAZ");
        status.DecisionEvidenceFingerprint.ShouldBe("source-digest");
        AssociationEvidenceReference evidence = status.EvidenceRefs.ShouldHaveSingleItem();
        evidence.RedactionState.ShouldBe(AssociationEvidenceReferenceRedactionState.Metadata_only);
        evidence.EvidenceFingerprint.ShouldBe("hash-project");
        evidence.SignalClass.ShouldBe(AssociationEvidenceReferenceSignalClass.ExplicitProjectIdentifier);
        evidence.MatchedValueDisplayToken.ShouldBe("safe-project-token");
        evidence.FreshnessState.ShouldBe(AssociationEvidenceReferenceFreshnessState.Fresh);
        evidence.RetentionClass.ShouldBe("collaboration_input");
        evidence.ConfidenceContribution.ShouldBe(0.72);
        status.DisabledActionReasonCodes.ShouldContain("projection-pending");
        status.NextActionReasonCodes.ShouldContain(ChatBotMessageCode.Association_ambiguous_routed);
    }

    /// <summary>Authorized correction destinations are distinct from the original ranking.</summary>
    [Fact]
    public async Task RoutingStatusReadsCorrectionTargetsWithoutExpandingScoredEvidence()
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(SuccessBody())!.AsObject();
        body["lifecycleState"] = "Associated";
        body["currentProjectId"] = "project-001";
        body["correctionTargetProjectIds"] = new System.Text.Json.Nodes.JsonArray("project-003");
        var client = NewClient(new CapturingHandler(HttpStatusCode.OK, body.ToJsonString()));

        var status = await client.GetAssociationRoutingStatusAsync(
            AssociationId, null, null, CorrelationId, TaskId, TestContext.Current.CancellationToken);

        status.CurrentProjectId.ShouldBe("project-001");
        status.PriorProjectId.ShouldBeNull();
        status.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        status.CorrectionTargetProjectIds.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe("project-003");
    }

    /// <summary>Earlier completed corrections retain their own receipts and incidents beside an active correction.</summary>
    [Fact]
    public async Task RoutingStatusReadsCompletedCorrectionHistoryInRevisionOrderAsync()
    {
        DateTimeOffset start = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        Queries.AssociationCorrectionHistoryEntry[] history =
        [
            Completed(3, "project-001", "project-002", "01ARZ3NDEKTSV4RRFFQ69G5FB1", "01ARZ3NDEKTSV4RRFFQ69G5FB2", 'a'),
            Completed(8, "project-002", "project-003", "01ARZ3NDEKTSV4RRFFQ69G5FB3", "01ARZ3NDEKTSV4RRFFQ69G5FB4", 'b'),
        ];
        Queries.AssociationCorrectionProgress current = new(13, start.AddHours(13),
            [new(new string('e', 64), "folder-record", "Folders", 12, "repair", "outstanding", [])], []);
        var body = JsonNode.Parse(SuccessBody())!.AsObject();
        body["lifecycleState"] = "Correcting";
        body["sourceVersion"] = 13;
        body["correctionHistory"] = JsonSerializer.SerializeToNode(history, JsonSerializerOptions.Web);
        body["correctionProgress"] = JsonSerializer.SerializeToNode(current, JsonSerializerOptions.Web);
        var client = NewClient(new CapturingHandler(HttpStatusCode.OK, body.ToJsonString()));

        var status = await client.GetAssociationRoutingStatusAsync(
            AssociationId, null, null, CorrelationId, TaskId, TestContext.Current.CancellationToken);

        status.CorrectionProgress.ShouldNotBeNull().Items.Single().State.ShouldBe("outstanding");
        var previous = status.CorrectionHistory.ShouldNotBeNull();
        previous.Select(entry => entry.Progress.SourceVersion).ShouldBe([3L, 8L]);
        JsonElement.DeepEquals(JsonSerializer.SerializeToElement(history, JsonSerializerOptions.Web),
            JsonSerializer.Deserialize<JsonElement>(Newtonsoft.Json.JsonConvert.SerializeObject(previous))).ShouldBeTrue();

        Queries.AssociationCorrectionHistoryEntry Completed(long revision, string from, string to, string operation, string correlation, char id)
        {
            DateTimeOffset began = start.AddHours(revision);
            return new(AssociationId, $"{AssociationId}:correction:{revision}", from, to, operation, correlation, began.AddMinutes(10),
                new(revision, began,
                    [new(new string(id, 64), "sent-mail", "Mailbox", 2, "disposition", "contained",
                        [new(revision + 3, began.AddMinutes(12), began.AddMinutes(13), 2, 2, "contained")])],
                    [new(new string((char)(id + 2), 64), "P2", revision + 2, began.AddMinutes(11), "operations", "escalate-to-operations")],
                    began.AddMinutes(14)));
        }
    }

    /// <summary>A deferred response carries the authorized resume flag and its evidence binding.</summary>
    [Fact]
    public async Task RoutingStatusReadsDeferredReviewEligibility()
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(SuccessBody())!.AsObject();
        body["lifecycleState"] = "Deferred";
        body["canResume"] = true;
        body["candidates"] = new System.Text.Json.Nodes.JsonArray();
        body["disabledActionReasonCodes"] = new System.Text.Json.Nodes.JsonArray();
        body["nextActionReasonCodes"] = new System.Text.Json.Nodes.JsonArray();
        var client = NewClient(new CapturingHandler(HttpStatusCode.OK, body.ToJsonString()));

        var status = await client.GetAssociationRoutingStatusAsync(
            AssociationId, null, null, CorrelationId, TaskId, TestContext.Current.CancellationToken);

        status.LifecycleState.ShouldBe(LifecycleState.Deferred);
        status.CanResume.ShouldBe(true);
        status.DecisionEnvelopeId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAZ");
        status.DecisionEvidenceFingerprint.ShouldBe("source-digest");
        status.EvidenceRefs.ShouldHaveSingleItem().RetentionClass.ShouldBe("collaboration_input");
    }

    [Fact]
    public async Task RoutingStatusPassesOptionalIntakeIdAndDeserializesExpiredTimestampedEvidence()
    {
        const string intakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        var body = System.Text.Json.Nodes.JsonNode.Parse(SuccessBody())!.AsObject();
        body["lifecycleState"] = "Received";
        body["candidates"] = new System.Text.Json.Nodes.JsonArray();
        var evidence = body["evidenceRefs"]![0]!.AsObject();
        evidence["freshnessState"] = "expired";
        evidence["observedAt"] = "2026-12-19T10:00:00+00:00";
        evidence["expiresAt"] = "2026-12-19T10:30:00+00:00";
        CapturingHandler handler = new(HttpStatusCode.OK, body.ToJsonString());
        ChatBotClient facade = new(NewClient(handler));

        AssociationRoutingStatus status = await facade.GetAssociationRoutingStatusAsync(
            AssociationId,
            CorrelationId,
            TaskId,
            intakeId,
            TestContext.Current.CancellationToken);

        handler.LastPath.ShouldBe($"/api/v1/associations/{AssociationId}/routing-status");
        handler.LastQuery.ShouldBe($"?intakeId={intakeId}");
        status.LifecycleState.ShouldBe(LifecycleState.Received);
        AssociationEvidenceReference parsedEvidence = status.EvidenceRefs.ShouldHaveSingleItem();
        parsedEvidence.FreshnessState.ShouldBe(AssociationEvidenceReferenceFreshnessState.Expired);
        parsedEvidence.ObservedAt.ShouldBe(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        parsedEvidence.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.Zero));

        Should.Throw<ArgumentException>(() => facade.GetAssociationRoutingStatusAsync(AssociationId, intakeId: "not-a-ulid"));
        Should.Throw<ArgumentException>(() => facade.GetAssociationRoutingStatusAsync(AssociationId, intakeId: intakeId.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, 401, ProblemDetailsCategory.Authentication_failure, ProblemDetailsClientAction.Authenticate)]
    [InlineData(HttpStatusCode.Forbidden, 403, ProblemDetailsCategory.Authorization_denied, ProblemDetailsClientAction.RequestAccess)]
    [InlineData(HttpStatusCode.InternalServerError, 500, ProblemDetailsCategory.Internal_error, ProblemDetailsClientAction.RetryLater)]
    public async Task GetAssociationRoutingStatusShouldParseDeclaredProblemResponsesAsMetadataOnlyTypedExceptions(
        HttpStatusCode httpStatus,
        int expectedStatus,
        ProblemDetailsCategory expectedCategory,
        ProblemDetailsClientAction expectedClientAction)
    {
        GeneratedClient client = NewClient(new CapturingHandler(httpStatus, ProblemBody(expectedStatus, expectedCategory, expectedClientAction)));

        HexalithChatBotApiException<ProblemDetails> exception = await Should.ThrowAsync<HexalithChatBotApiException<ProblemDetails>>(
            () => client.GetAssociationRoutingStatusAsync(AssociationId, null, null, CorrelationId, TaskId, TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(expectedStatus);
        exception.Result.Status.ShouldBe(expectedStatus);
        exception.Result.Category.ShouldBe(expectedCategory);
        exception.Result.CorrelationId.ShouldBe(CorrelationId);
        exception.Result.TaskId.ShouldBe(TaskId);
        exception.Result.ClientAction.ShouldBe(expectedClientAction);
        exception.Result.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        string response = exception.Response.ShouldNotBeNull();
        response.ShouldNotContain("tenant-alpha", Case.Insensitive);
        response.ShouldNotContain("restricted@example.com", Case.Insensitive);
        response.ShouldNotContain("Secret Project", Case.Insensitive);
        response.ShouldNotContain("raw provider payload", Case.Insensitive);
        response.ShouldNotContain("/tmp/", Case.Insensitive);
    }

    private static string SuccessBody()
        => $$"""
            {
              "associationId": "{{AssociationId}}",
              "intakeId": "01ARZ3NDEKTSV4RRFFQ69G5FAY",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conversation-001",
              "sourceThreadId": "thread-001",
              "lifecycleState": "NeedsReview",
              "outcome": "candidates-generated",
              "thresholdBand": "ambiguous",
              "confidenceScore": 0.72,
              "reasonCodes": ["multiple-authorized-candidates"],
              "candidates": [
                {
                  "projectId": "project-001",
                  "displayName": "Authorized candidate",
                  "confidenceScore": 0.72,
                  "rank": 1,
                  "reasonCodes": ["explicit-project-identifier-matched"],
                  "evidenceRefs": [
                    {
                      "evidenceReference": "mailbox:project-id",
                      "evidenceFingerprint": "hash-project",
                      "evidenceKind": "ExplicitProjectIdentifier",
                      "redactionState": "metadata_only",
                      "visibilityState": "available",
                      "freshnessState": "fresh"
                    }
                  ],
                  "confidenceInputs": [],
                  "requiredEvidenceComplete": true
                }
              ],
              "exclusions": [],
              "thresholdPolicyVersion": "association-thresholds.m0.default.v1",
              "evidenceRefs": [
                {
                  "evidenceReference": "mailbox:project-id",
                  "evidenceFingerprint": "hash-project",
                  "evidenceKind": "ExplicitProjectIdentifier",
                  "redactionState": "metadata_only",
                  "visibilityState": "available",
                  "freshnessState": "fresh",
                  "retentionClass": "collaboration_input",
                  "signalClass": "explicit-project-identifier",
                  "matchedValueDisplayToken": "safe-project-token",
                  "confidenceContribution": 0.72
                }
              ],
              "kernelVersion": "association-deterministic.kernel.m0.v1",
              "detectedAt": "2026-05-31T09:00:00+00:00",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.association-routing-status.v1",
              "sourceVersion": 7,
              "canResume": false,
              "decisionEnvelopeId": "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
              "decisionEvidenceFingerprint": "source-digest",
              "correlationId": "{{CorrelationId}}",
              "disabledActionReasonCodes": ["projection-pending"],
              "nextActionReasonCodes": ["association_ambiguous_routed"]
            }
            """;

    private static string ProblemBody(
        int status,
        ProblemDetailsCategory category,
        ProblemDetailsClientAction clientAction)
        => $$"""
            {
              "type": "https://problems.hexalith.local/chatbot/{{status}}",
              "title": "Synthetic metadata-only association routing problem",
              "schemaVersion": "chatbot.message-catalog.v1",
              "status": {{status}},
              "category": "{{WireValue(category)}}",
              "code": "synthetic_association_routing_problem",
              "message": "Synthetic safe routing-status failure.",
              "correlationId": "{{CorrelationId}}",
              "taskId": "{{TaskId}}",
              "retryable": false,
              "clientAction": "{{WireValue(clientAction)}}",
              "details": {
                "visibility": "metadata_only"
              }
            }
            """;

    private static string WireValue<TEnum>(TEnum value)
        where TEnum : struct, Enum
        => value switch
        {
            ProblemDetailsCategory.Authentication_failure => "authentication_failure",
            ProblemDetailsCategory.Authorization_denied => "authorization_denied",
            ProblemDetailsCategory.Internal_error => "internal_error",
            ProblemDetailsClientAction.Authenticate => "authenticate",
            ProblemDetailsClientAction.RetryLater => "retry-later",
            ProblemDetailsClientAction.RequestAccess => "request-access",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unexpected enum value."),
        };

    private static GeneratedClient NewClient(CapturingHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });

    private sealed class CapturingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public HttpMethod? LastMethod { get; private set; }

        public string? LastPath { get; private set; }

        public string? LastQuery { get; private set; }

        public string? LastCorrelationId { get; private set; }

        public string? LastTaskId { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastMethod = request.Method;
            LastPath = request.RequestUri?.AbsolutePath;
            LastQuery = request.RequestUri?.Query;
            LastCorrelationId = request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? correlationValues)
                ? correlationValues.SingleOrDefault()
                : null;
            LastTaskId = request.Headers.TryGetValues("X-Hexalith-Task-Id", out IEnumerable<string>? taskValues)
                ? taskValues.SingleOrDefault()
                : null;

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            });
        }
    }
}
