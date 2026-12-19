using System.Net;
using System.Text;

using Hexalith.ChatBot.Client.Generated;

using Newtonsoft.Json;

using Shouldly;

using ContractMailboxDelegatedSenderState = Hexalith.ChatBot.Contracts.Enums.MailboxDelegatedSenderState;
using GeneratedClient = Hexalith.ChatBot.Client.Generated.Client;

namespace Hexalith.ChatBot.Client.Tests;

public sealed class CommandSubmissionTransportTests
{
    private const string CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";

    /// <summary>Exercise the generated Newtonsoft client with the worker's typed Contracts command.</summary>
    [Fact]
    public async Task MarkNeedsReviewPostsOnlyTheClosedWorkerCommand()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted,
            """
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","lifecycleState":"Proposed","acceptedAt":"2026-10-15T12:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        CommandSubmissionRequest request = Request();
        request.Origin = SurfaceOrigin.Worker;
        request.CommandType = nameof(Contracts.Commands.MarkEmailAssociationNeedsReview);
        request.Command = new Contracts.Commands.MarkEmailAssociationNeedsReview("01ARZ3NDEKTSV4RRFFQ69G5FAZ", "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            Contracts.Enums.AssociationDecisionKind.NeedsReview, null, "hash-project", 3, "chatbot.association-decision-command.v1")
        {
            DecisionSlotId = Contracts.Identities.AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAZ", 0),
            ExpectedRevision = 0,
        };

        _ = await NewClient(handler).SubmitCommandAsync(CorrelationId, TaskId, request, TestContext.Current.CancellationToken);

        var body = Newtonsoft.Json.Linq.JObject.Parse(handler.LastRequestBody.ShouldNotBeNull());
        var command = body["command"].ShouldBeOfType<Newtonsoft.Json.Linq.JObject>();
        command.Properties().Select(property => property.Name).ShouldBe(
            ["associationId", "intakeId", "candidateEvidenceFingerprint", "decisionKind", "decisionSlotId", "sourceVersion", "expectedRevision", "schemaVersion"],
            ignoreOrder: true);
        command["decisionKind"]!.ToString().ShouldBe("needs-review");
        command["expectedRevision"]!.ToObject<long>().ShouldBe(0);
    }

    [Fact]
    public async Task CanonicalConcurrencyShouldSerializeWithoutChangingLegacyCommandIdentity()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted,
            """
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","lifecycleState":"Proposed","acceptedAt":"2026-10-15T12:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        CommandSubmissionRequest request = Request();
        request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 4, DecisionSlotId = "decision:alpha" };
        CommandSubmissionResponse response = await NewClient(handler).SubmitCommandAsync(CorrelationId, TaskId, request, TestContext.Current.CancellationToken);
        handler.LastTaskId.ShouldBe(TaskId);
        handler.LastRequestBody.ShouldContain($"\"commandId\":\"{CommandId}\"");
        handler.LastRequestBody.ShouldContain("\"concurrency\":{\"expectedRevision\":4,\"decisionSlotId\":\"decision:alpha\"}");
        response.OperationId.ShouldBe(CommandId);

        CommandSubmissionRequest slotless = Request();
        slotless.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 4, DecisionSlotId = null };
        _ = await NewClient(handler).SubmitCommandAsync(CorrelationId, TaskId, slotless, TestContext.Current.CancellationToken);
        handler.LastRequestBody.ShouldContain("\"concurrency\":{\"expectedRevision\":4}");
        handler.LastRequestBody.ShouldNotContain("decisionSlotId");
    }

    [Fact]
    public async Task CanonicalStatusShouldDecodeAllSafeFactsWithoutConfusingProjectionLagWithCompletion()
    {
        CapturingHandler handler = new(HttpStatusCode.OK,
            """
            {
              "operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "lifecycleState":"Proposed",
              "retryCount":1,
              "completionStatus":"accepted-projection-pending",
              "auditStatus":"committed",
              "partialOutputs":{"acceptedAt":"2026-10-15T12:00:00Z","completionStatus":"accepted-projection-pending","auditStatus":"committed"},
              "safeNextActions":["none"],
              "operationClass":"command-execution",
              "maxAttempts":2,
              "acceptedAt":"2026-10-15T12:00:00Z",
              "lastUpdatedAt":"2026-10-15T12:00:03Z",
              "reasonCode":"command_accepted",
              "retryEligible":false,
              "executionState":"Committed",
              "projectionState":"ProjectionLagging",
              "canonicalRevision":3,
              "expectedRevision":4,
              "committedRevision":5,
              "origin":"ui",
              "resourceIds":["resource-alpha"],
              "createdAt":"2026-10-15T12:00:00Z",
              "equivalenceVersion":"v1",
              "originalOperationId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "predecessorOperationId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "priorOutcome":{
                "commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
                "operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
                "correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW",
                "lifecycleState":"Failed",
                "acceptedAt":"2026-10-15T11:59:55Z",
                "reasonCode":"audit_unavailable",
                "retryEligible":false
              },
              "hasPartialOutputs":false,
              "terminalReason":"command_accepted",
              "terminalReasonCode":"command_accepted",
              "lastTransition":{"revision":3,"state":"Committed","projectionState":"ProjectionLagging","occurredAt":"2026-10-15T12:00:03Z","reasonCode":"dependency_degraded","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW"}
            }
            """);
        OperationStatus status = await NewClient(handler).GetOperationStatusAsync(CommandId, CorrelationId, TaskId, TestContext.Current.CancellationToken);
        status.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        status.ProjectionState.ShouldBe(CommandProjectionState.ProjectionLagging);
        status.CompletionStatus.ShouldBe(OperationCompletionStatus.AcceptedProjectionPending);
        status.CanonicalRevision.ShouldBe(3);
        status.ExpectedRevision.ShouldBe(4);
        status.CommittedRevision.ShouldBe(5);
        status.Origin.ShouldBe(SurfaceOrigin.Ui);
        status.ResourceIds.ShouldBe(["resource-alpha"]);
        status.CreatedAt.ShouldBe(status.AcceptedAt);
        status.EquivalenceVersion.ShouldBe(OperationStatusEquivalenceVersion.V1);
        status.PredecessorOperationId.ShouldBe(TaskId);
        status.OriginalOperationId.ShouldBe(TaskId);
        status.RetryCount.ShouldBe(1);
        status.MaxAttempts.ShouldBe(2);
        status.PriorOutcome.ShouldNotBeNull().OperationId.ShouldBe(TaskId);
        status.PriorOutcome.CommandId.ShouldBe(TaskId);
        status.PriorOutcome.CorrelationId.ShouldBe(CorrelationId);
        status.PriorOutcome.AcceptedAt.ShouldBe(DateTimeOffset.Parse("2026-10-15T11:59:55Z", System.Globalization.CultureInfo.InvariantCulture));
        status.PriorOutcome.LifecycleState.ShouldBe(LifecycleState.Failed);
        status.PriorOutcome.ReasonCode.ShouldBe(ChatBotMessageCode.Audit_unavailable);
        status.PriorOutcome.RetryEligible.ShouldBeFalse();
        status.HasPartialOutputs.ShouldBe(false);
        status.TerminalReason.ShouldBe(ChatBotMessageCode.Command_accepted);
        status.TerminalReasonCode.ShouldBe(ChatBotMessageCode.Command_accepted);
        status.LastTransition.ShouldNotBeNull().Revision.ShouldBe(3);
        status.LastTransition.State.ShouldBe(CommandExecutionState.Committed);
        status.LastTransition.ProjectionState.ShouldBe(CommandProjectionState.ProjectionLagging);
        status.LastTransition.OccurredAt.ShouldBe(new DateTimeOffset(2026, 10, 15, 12, 0, 3, TimeSpan.Zero));
        status.LastTransition.ReasonCode.ShouldBe(ChatBotMessageCode.Dependency_degraded);
        typeof(CommandOperationTransition).GetProperty("ActorId").ShouldBeNull();
        status.LastTransition.CorrelationId.ShouldBe(CorrelationId);
        status.RetryEligible.ShouldBeFalse();
    }

    [Fact]
    public async Task SubmitCommandShouldPostTheTypedCommandRequestAndParseAcceptedResponse()
    {
        const string responseBody =
            """
            {
              "commandId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
              "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "operationId": "01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "taskId": "01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "lifecycleState": "Proposed",
              "acceptedAt": "2026-06-10T00:00:00+00:00",
              "reasonCode": "command_accepted",
              "retryEligible": false
            }
            """;
        CapturingHandler handler = new(HttpStatusCode.Accepted, responseBody);
        GeneratedClient client = NewClient(handler);

        CommandSubmissionResponse response = await client.SubmitCommandAsync(
            CorrelationId,
            TaskId,
            Request(),
            TestContext.Current.CancellationToken);

        handler.LastMethod.ShouldBe(HttpMethod.Post);
        handler.LastPath.ShouldBe("/api/v1/commands");
        handler.LastCorrelationId.ShouldBe(CorrelationId);
        handler.LastTaskId.ShouldBe(TaskId);
        handler.LastRequestBody.ShouldContain("\"commandId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAV\"");
        handler.LastRequestBody.ShouldContain("\"commandType\":\"CaptureTaskIntent\"");
        handler.LastRequestBody.ShouldContain("\"requestSchemaVersion\":\"v1\"");
        handler.LastRequestBody.ShouldContain("\"origin\":\"ui\"");
        handler.LastRequestBody.ShouldNotContain("\"concurrency\"");
        handler.LastRequestBody.ShouldNotContain("tenantId", Case.Insensitive);
        handler.LastRequestBody.ShouldNotContain("EventStore", Case.Insensitive);
        handler.LastRequestBody.ShouldNotContain("Dapr", Case.Insensitive);

        response.CommandId.ShouldBe(CommandId);
        response.CorrelationId.ShouldBe(CorrelationId);
        response.TaskId.ShouldBe(TaskId);
        response.OperationId.ShouldBe(TaskId);
        response.ReasonCode.ShouldBe(ChatBotMessageCode.Command_accepted);
        response.RetryEligible.ShouldBeFalse();
        response.LifecycleState.ShouldBe(LifecycleState.Proposed);
    }

    [Fact]
    public async Task SubmitCommandShouldSerializeContractEnumsByTheirEnumMemberWireValues()
    {
        CapturingHandler handler = new(HttpStatusCode.Accepted,
            """
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","lifecycleState":"Proposed","acceptedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        GeneratedClient client = NewClient(handler);
        CommandSubmissionRequest request = Request();
        request.Command = new { delegatedSenderState = ContractMailboxDelegatedSenderState.NotDelegated };

        _ = await client.SubmitCommandAsync(
            CorrelationId,
            TaskId,
            request,
            TestContext.Current.CancellationToken);

        handler.LastRequestBody.ShouldContain("\"delegatedSenderState\":\"not-delegated\"");
        handler.LastRequestBody.ShouldNotContain("\"delegatedSenderState\":0");
    }

    [Fact]
    public async Task SubmitCommandShouldRejectNumericEnumsDuringResponseDeserialization()
    {
        CapturingHandler handler = new(
            HttpStatusCode.Accepted,
            """
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","lifecycleState":0,"acceptedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        GeneratedClient client = NewClient(handler);

        HexalithChatBotApiException exception = await Should.ThrowAsync<HexalithChatBotApiException>(
            () => client.SubmitCommandAsync(
                CorrelationId,
                TaskId,
                Request(),
                TestContext.Current.CancellationToken));

        exception.InnerException.ShouldBeOfType<JsonSerializationException>();
    }

    [Fact]
    public async Task GetOperationStatusShouldRejectNumericEnumsInsideEnumCollections()
    {
        // NSwag emits ItemConverterType = StringEnumConverter (AllowIntegerValues = true) on every
        // collection-of-enum property, and Newtonsoft prefers containerProperty.ItemConverter over the settings
        // converter list. Overriding only the scalar property converter left every enum ARRAY accepting ordinals.
        CapturingHandler handler = new(
            HttpStatusCode.OK,
            """
            {"operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","lifecycleState":"Proposed","retryCount":0,"completionStatus":"accepted-projection-pending","auditStatus":"committed","partialOutputs":{"acceptedAt":"2026-06-10T00:00:00Z","completionStatus":"accepted-projection-pending","auditStatus":"committed"},"safeNextActions":[1],"operationClass":"command-execution","maxAttempts":1,"acceptedAt":"2026-06-10T00:00:00Z","lastUpdatedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        GeneratedClient client = NewClient(handler);

        HexalithChatBotApiException exception = await Should.ThrowAsync<HexalithChatBotApiException>(
            () => client.GetOperationStatusAsync(
                CommandId,
                CorrelationId,
                TaskId,
                TestContext.Current.CancellationToken));

        exception.InnerException.ShouldBeOfType<JsonSerializationException>();
    }

    [Fact]
    public async Task GetOperationStatusShouldAcceptNamedEnumWireValuesInsideEnumCollections()
    {
        CapturingHandler handler = new(
            HttpStatusCode.OK,
            """
            {"operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","lifecycleState":"Proposed","retryCount":0,"completionStatus":"accepted-projection-pending","auditStatus":"committed","partialOutputs":{"acceptedAt":"2026-06-10T00:00:00Z","completionStatus":"accepted-projection-pending","auditStatus":"committed"},"safeNextActions":["retry-later","escalate"],"operationClass":"command-execution","maxAttempts":1,"acceptedAt":"2026-06-10T00:00:00Z","lastUpdatedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        GeneratedClient client = NewClient(handler);

        OperationStatus status = await client.GetOperationStatusAsync(
            CommandId,
            CorrelationId,
            TaskId,
            TestContext.Current.CancellationToken);

        status.SafeNextActions.ShouldBe([ChatBotMessageNextAction.RetryLater, ChatBotMessageNextAction.Escalate]);
        status.ExecutionState.ShouldBeNull();
        status.CanonicalRevision.ShouldBeNull();
        status.LastTransition.ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 400, ProblemDetailsCategory.Validation_error, ProblemDetailsClientAction.CorrectRequest)]
    [InlineData(HttpStatusCode.Unauthorized, 401, ProblemDetailsCategory.Authentication_failure, ProblemDetailsClientAction.Authenticate)]
    [InlineData(HttpStatusCode.Forbidden, 403, ProblemDetailsCategory.Authorization_denied, ProblemDetailsClientAction.RequestAccess)]
    [InlineData(HttpStatusCode.Conflict, 409, ProblemDetailsCategory.Conflict, ProblemDetailsClientAction.None)]
    [InlineData(HttpStatusCode.InternalServerError, 500, ProblemDetailsCategory.Internal_error, ProblemDetailsClientAction.RetryLater)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 503, ProblemDetailsCategory.Internal_error, ProblemDetailsClientAction.RetryLater)]
    public async Task SubmitCommandShouldParseDeclaredProblemResponsesAsMetadataOnlyTypedExceptions(
        HttpStatusCode httpStatus,
        int expectedStatus,
        ProblemDetailsCategory expectedCategory,
        ProblemDetailsClientAction expectedClientAction)
    {
        GeneratedClient client = NewClient(new CapturingHandler(httpStatus, ProblemBody(expectedStatus, expectedCategory, expectedClientAction)));

        HexalithChatBotApiException<ProblemDetails> exception = await Should.ThrowAsync<HexalithChatBotApiException<ProblemDetails>>(
            () => client.SubmitCommandAsync(CorrelationId, TaskId, Request(), TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(expectedStatus);
        exception.Result.Status.ShouldBe(expectedStatus);
        exception.Result.Category.ShouldBe(expectedCategory);
        exception.Result.CorrelationId.ShouldBe(CorrelationId);
        exception.Result.TaskId.ShouldBe(TaskId);
        exception.Result.ClientAction.ShouldBe(expectedClientAction);
        exception.Result.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        string response = exception.Response.ShouldNotBeNull();
        response.ShouldNotContain("tenant-alpha", Case.Insensitive);
        response.ShouldNotContain("payload-sentinel", Case.Insensitive);
        response.ShouldNotContain("/tmp/", Case.Insensitive);
        response.ShouldNotContain("secret", Case.Insensitive);
    }

    [Fact]
    public async Task SubmitCommandShouldDecodeNonRetryableCanonicalExecutionRefusalFor503()
    {
        const string body =
            """
            {
              "type":"https://hexalith.dev/errors/chatbot/canonical-execution-unavailable",
              "title":"Command execution unavailable.",
              "schemaVersion":"chatbot.message-catalog.v1",
              "status":503,
              "category":"internal_error",
              "code":"canonical_execution_unavailable",
              "message":"This command is unavailable in the current configuration.",
              "correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "taskId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "retryable":false,
              "clientAction":"none",
              "details":{"visibility":"metadata_only"}
            }
            """;
        GeneratedClient client = NewClient(new CapturingHandler(HttpStatusCode.ServiceUnavailable, body));
        CommandSubmissionRequest request = Request();
        request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0 };

        HexalithChatBotApiException<ProblemDetails> exception = await Should.ThrowAsync<HexalithChatBotApiException<ProblemDetails>>(
            () => client.SubmitCommandAsync(CorrelationId, TaskId, request, TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(503);
        exception.Result.Status.ShouldBe(503);
        exception.Result.Type.ShouldBe("https://hexalith.dev/errors/chatbot/canonical-execution-unavailable");
        exception.Result.Category.ShouldBe(ProblemDetailsCategory.Internal_error);
        exception.Result.Code.ShouldBe("canonical_execution_unavailable");
        exception.Result.CorrelationId.ShouldBe(CorrelationId);
        exception.Result.TaskId.ShouldBe(TaskId);
        exception.Result.Retryable.ShouldBeFalse();
        exception.Result.ClientAction.ShouldBe(ProblemDetailsClientAction.None);
        exception.Result.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
    }

    /// <summary>The generated 422 response branch decodes the terminal classifier disposition as a typed problem.</summary>
    [Fact]
    public async Task SubmitCommandShouldDecodeTerminalClassifierIndeterminateProblemFor422()
    {
        const string body =
            """
            {
              "type":"https://hexalith.dev/errors/chatbot/classifier-indeterminate",
              "title":"Action classification unavailable",
              "schemaVersion":"chatbot.message-catalog.v1",
              "status":422,
              "category":"validation_error",
              "code":"classifier-indeterminate",
              "message":"The action could not be classified safely.",
              "correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "taskId":"01ARZ3NDEKTSV4RRFFQ69G5FAX",
              "retryable":false,
              "clientAction":"correct-request",
              "details":{"visibility":"metadata_only"}
            }
            """;
        GeneratedClient client = NewClient(new CapturingHandler(HttpStatusCode.UnprocessableEntity, body));

        HexalithChatBotApiException<ProblemDetails> exception = await Should.ThrowAsync<HexalithChatBotApiException<ProblemDetails>>(
            () => client.SubmitCommandAsync(CorrelationId, TaskId, Request(), TestContext.Current.CancellationToken));

        exception.StatusCode.ShouldBe(422);
        exception.Result.Status.ShouldBe(422);
        exception.Result.Type.ShouldBe("https://hexalith.dev/errors/chatbot/classifier-indeterminate");
        exception.Result.Code.ShouldBe("classifier-indeterminate");
        exception.Result.Retryable.ShouldBeFalse();
        exception.Result.ClientAction.ShouldBe(ProblemDetailsClientAction.CorrectRequest);
        exception.Result.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
    }

    public static IEnumerable<object[]> RequiredResponseMembers()
    {
        string[] acceptance = ["commandId", "correlationId", "operationId", "lifecycleState", "acceptedAt", "reasonCode", "retryEligible"];
        foreach (string member in acceptance)
        {
            yield return ["accepted", member];
            yield return ["accepted", "priorOutcome." + member];
            yield return ["status", "priorOutcome." + member];
        }
        foreach (string member in new[] { "operationId", "commandId", "correlationId", "lifecycleState", "retryCount", "completionStatus", "auditStatus", "partialOutputs", "safeNextActions", "operationClass", "maxAttempts", "acceptedAt", "lastUpdatedAt", "reasonCode", "retryEligible" })
        {
            yield return ["status", member];
        }
        foreach (string member in new[] { "acceptedAt", "completionStatus", "auditStatus" })
        {
            yield return ["status", "partialOutputs." + member];
        }
        yield return ["problem", "schemaVersion"];
    }

    [Theory]
    [MemberData(nameof(RequiredResponseMembers))]
    public async Task HttpDeserializationMustRejectEveryMissingRequiredResponseFact(string responseKind, string memberPath)
    {
        ArgumentNullException.ThrowIfNull(memberPath);
        var acceptance = Newtonsoft.Json.Linq.JObject.Parse("""
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","lifecycleState":"Proposed","acceptedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        var body = responseKind == "accepted" ? (Newtonsoft.Json.Linq.JObject)acceptance.DeepClone() : Newtonsoft.Json.Linq.JObject.Parse("""
            {"operationId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAV","correlationId":"01ARZ3NDEKTSV4RRFFQ69G5FAW","lifecycleState":"Proposed","retryCount":0,"completionStatus":"accepted-projection-pending","auditStatus":"committed","partialOutputs":{"acceptedAt":"2026-06-10T00:00:00Z","completionStatus":"accepted-projection-pending","auditStatus":"committed"},"safeNextActions":["none"],"operationClass":"command-execution","maxAttempts":1,"acceptedAt":"2026-06-10T00:00:00Z","lastUpdatedAt":"2026-06-10T00:00:00Z","reasonCode":"command_accepted","retryEligible":false}
            """);
        body["priorOutcome"] = acceptance;
        if (responseKind == "problem")
        {
            body = Newtonsoft.Json.Linq.JObject.Parse(ProblemBody(400, ProblemDetailsCategory.Validation_error, ProblemDetailsClientAction.CorrectRequest));
        }
        ((Newtonsoft.Json.Linq.JProperty)body.SelectToken(memberPath)!.Parent!).Remove();
        HttpStatusCode responseStatus = responseKind switch
        {
            "accepted" => HttpStatusCode.Accepted,
            "problem" => HttpStatusCode.BadRequest,
            _ => HttpStatusCode.OK,
        };
        GeneratedClient client = NewClient(new CapturingHandler(responseStatus, body.ToString()));
        HexalithChatBotApiException exception = await Should.ThrowAsync<HexalithChatBotApiException>(async () =>
        {
            if (responseKind is "accepted" or "problem") { _ = await client.SubmitCommandAsync(CorrelationId, null, Request(), TestContext.Current.CancellationToken).ConfigureAwait(true); }
            else { _ = await client.GetOperationStatusAsync(CommandId, CorrelationId, null, TestContext.Current.CancellationToken).ConfigureAwait(true); }
        });
        exception.InnerException.ShouldBeOfType<JsonSerializationException>().Message.ShouldContain(memberPath.Split('.').Last());
    }

    private static CommandSubmissionRequest Request()
        => new()
        {
            CommandId = CommandId,
            CommandType = "CaptureTaskIntent",
            Command = new { taskIntentId = "task-intent-alpha" },
            RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            Origin = SurfaceOrigin.Ui,
        };

    private static string ProblemBody(
        int status,
        ProblemDetailsCategory category,
        ProblemDetailsClientAction clientAction)
        => $$"""
            {
              "type": "https://problems.hexalith.local/chatbot/{{status}}",
              "title": "Synthetic metadata-only problem",
              "schemaVersion": "chatbot.message-catalog.v1",
              "status": {{status}},
              "category": "{{WireValue(category)}}",
              "code": "synthetic_metadata_only_problem",
              "message": "Synthetic safe failure message.",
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
            ProblemDetailsCategory.Validation_error => "validation_error",
            ProblemDetailsCategory.Conflict => "conflict",
            ProblemDetailsCategory.Internal_error => "internal_error",
            ProblemDetailsClientAction.Authenticate => "authenticate",
            ProblemDetailsClientAction.RetryLater => "retry-later",
            ProblemDetailsClientAction.RequestAccess => "request-access",
            ProblemDetailsClientAction.Escalate => "escalate",
            ProblemDetailsClientAction.Dismiss => "dismiss",
            ProblemDetailsClientAction.CorrectRequest => "correct-request",
            ProblemDetailsClientAction.None => "none",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unexpected enum value."),
        };

    private static GeneratedClient NewClient(CapturingHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });

    private sealed class CapturingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public HttpMethod? LastMethod { get; private set; }

        public string? LastPath { get; private set; }

        public string? LastCorrelationId { get; private set; }

        public string? LastTaskId { get; private set; }

        public string LastRequestBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastMethod = request.Method;
            LastPath = request.RequestUri?.AbsolutePath;
            LastCorrelationId = request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? correlationValues)
                ? correlationValues.SingleOrDefault()
                : null;
            LastTaskId = request.Headers.TryGetValues("X-Hexalith-Task-Id", out IEnumerable<string>? taskValues)
                ? taskValues.SingleOrDefault()
                : null;

            if (request.Content is not null)
            {
                LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }
}
