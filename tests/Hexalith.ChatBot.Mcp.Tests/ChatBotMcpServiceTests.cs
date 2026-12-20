using System.Reflection;
using System.Text.Json;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Cli;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Mcp;

using ModelContextProtocol.Server;

using NSubstitute;

using Shouldly;

namespace Hexalith.ChatBot.Mcp.Tests;

using AssociateEmailToProjectCommand = Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject;
using CorrectEmailProjectAssociationCommand = Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation;
using DecideAiActionApprovalCommand = Hexalith.ChatBot.Contracts.Commands.DecideAiActionApproval;
using DeferEmailProjectAssociationCommand = Hexalith.ChatBot.Contracts.Commands.DeferEmailProjectAssociation;
using ExecuteApprovedAIActionCommand = Hexalith.ChatBot.Contracts.Commands.ExecuteApprovedAIAction;
using RejectEmailProjectAssociationCommand = Hexalith.ChatBot.Contracts.Commands.RejectEmailProjectAssociation;
using RequestFailedWorkflowRetryCommand = Hexalith.ChatBot.Contracts.Commands.RequestFailedWorkflowRetry;
using ChatBotSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;

public static class ChatBotMcpServiceTests
{
    private const string AssociationId = "01HX0000000000000000000001";
    private const string IntakeId = "01HX0000000000000000000002";
    private const string ProjectId = "project-123";
    private const string EvidenceFingerprint = "ev-fingerprint";
    private const string CorrelationId = "01HX0000000000000000000003";
    private const string TaskId = "01HX0000000000000000000004";


    [Theory]
    [InlineData(401, "authentication_denied")]
    [InlineData(403, "authorization_denied")]
    [InlineData(503, "dependency_degraded")]
    public static void NullProblemBodyShouldUseStatusCatalogFallback(int status, string code)
    {
        var error = new HexalithChatBotApiException<ProblemDetails>("restricted-secret", status, "restricted-secret", null!, null!, null);
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(error);
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(code);
        result.GetProperty("code").GetString().ShouldBe(code);
        result.GetProperty("message").GetString().ShouldBe(entry.Reason);
        result.GetProperty("clientAction").GetString().ShouldBe(entry.NextAction);
        result.GetRawText().ShouldNotContain("restricted-secret");
    }

    [Theory]
    [InlineData(false, ProblemDetailsClientAction.RetryLater, false, "none")]
    [InlineData(true, ProblemDetailsClientAction.None, false, "none")]
    [InlineData(false, ProblemDetailsClientAction.None, false, "none")]
    [InlineData(true, ProblemDetailsClientAction.RetryLater, true, "retry-later")]
    public static void SafeDenialShouldPreserveBackendRetryPermissions(
        bool retryable, ProblemDetailsClientAction clientAction, bool expectedRetryable, string expectedAction)
    {
        var exception = new HexalithChatBotApiException<ProblemDetails>(
            "restricted exception", 503, "restricted payload", new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails
            {
                Code = "audit_unavailable",
                Retryable = retryable,
                ClientAction = clientAction,
                Message = "restricted message",
            }, null);
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(exception);

        result.GetProperty("retryable").GetBoolean().ShouldBe(expectedRetryable);
        result.GetProperty("clientAction").GetString().ShouldBe(expectedAction);
        result.GetProperty("safeSuggestion").GetString().ShouldBe(expectedAction);
        result.GetProperty("code").GetString().ShouldBe("audit_unavailable");
        result.GetRawText().ShouldNotContain("restricted");
    }

    [Theory]
    [InlineData("primary")]
    [InlineData("terminal")]
    [InlineData("failure")]
    [InlineData("terminal-code")]
    [InlineData("workflow")]
    [InlineData("generic")]
    public static void UnknownStatusReasonShouldDenyEntireOutcome(string field)
    {
        OperationStatus status = OperationStatus();
        ChatBotMessageCode unknown = (ChatBotMessageCode)999999;
        switch (field)
        {
            case "primary": status.ReasonCode = unknown; break;
            case "terminal": status.TerminalReason = unknown; break;
            case "failure": status.FailureReasonCode = unknown; break;
            case "terminal-code": status.TerminalReasonCode = unknown; break;
            case "workflow": status.WorkflowLastFailureCode = unknown; break;
            case "generic": status.ReasonCode = ChatBotMessageCode.Generic_denial; break;
        }

        JsonElement result = ChatBotMcpResultFormatter.FormatOperationStatus(status);

        result.GetProperty("completionStatus").GetString().ShouldBe("failed");
        result.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        result.GetProperty("partialSuccess").GetBoolean().ShouldBeFalse();
        result.GetProperty("safeNextActions").EnumerateArray().Select(action => action.GetString()).ShouldBe(["dismiss"]);
        result.GetProperty("terminalReason").GetString().ShouldBe("generic_denial");
        result.GetProperty("failureReasonCode").GetString().ShouldBe("generic_denial");
        result.GetProperty("terminalReasonCode").GetString().ShouldBe("generic_denial");
        result.GetProperty("retryCount").GetInt32().ShouldBe(0);
        result.GetRawText().ShouldNotContain("999999");
    }

    [Theory]
    [InlineData(401, "authentication_denied", "authenticate", false)]
    [InlineData(403, "authorization_denied", "request-access", false)]
    [InlineData(400, "command_contract_invalid", "correct-request", false)]
    [InlineData(409, "generic_denial", "dismiss", false)]
    [InlineData(422, "command_contract_invalid", "correct-request", false)]
    [InlineData(408, "dependency_degraded", "retry-later", true)]
    [InlineData(429, "dependency_degraded", "retry-later", true)]
    [InlineData(503, "dependency_degraded", "retry-later", true)]
    [InlineData(404, "authorization_denied", "request-access", false)]
    public static void HttpDenialShouldKeepCatalogGuidance(int statusCode, string code, string action, bool retryable)
    {
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(RestrictedPayloadException(statusCode, "restricted"));

        result.GetProperty("code").GetString().ShouldBe(code);
        result.GetProperty("clientAction").GetString().ShouldBe(action);
        result.GetProperty("retryable").GetBoolean().ShouldBe(retryable);
        result.GetProperty("headline").GetString().ShouldBe(ChatBotMessageCatalog.Resolve(code).Headline);
        result.GetProperty("catalogVersion").GetString().ShouldBe(ChatBotMessageCatalogVersion.Current);
        result.GetRawText().ShouldNotContain("restricted");
    }

    [Fact]
    public static void LocalValidationShouldKeepCorrectionGuidance()
    {
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(new ArgumentException("restricted"));

        result.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        result.GetProperty("clientAction").GetString().ShouldBe("correct-request");
        result.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        result.GetRawText().ShouldNotContain("restricted");
    }

    [Fact]
    public static void UnknownToolShouldKeepCorrectionGuidanceWithoutSuggestedToolName()
    {
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(
            McpToolDeniedException.UnknownTool("restricted-tool-secret"));

        result.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        result.GetProperty("clientAction").GetString().ShouldBe(ChatBotMessageNextActions.CorrectRequest);
        result.GetRawText().ShouldNotContain("restricted-tool-secret");
    }

    [Fact]
    public static void ToolCatalogShouldExposeOnlyGovernedMcpToolsWithExplicitMetadata()
    {
        string[] expectedNames =
        [
            "chatbot.association.status",
            "chatbot.association.associate",
            "chatbot.association.reject",
            "chatbot.association.defer",
            "chatbot.association.correct",
            "chatbot.conversation.get",
            "chatbot.task.review",
            "chatbot.operation.retry",
            "chatbot.approval.decide",
            "chatbot.ai_action.execute",
            "chatbot.operation.status",
            "chatbot.operation.audit",
        ];

        ChatBotMcpToolCatalog.Tools.Select(static tool => tool.Name).ShouldBe(expectedNames, ignoreOrder: false);
        foreach (ChatBotMcpToolMetadata tool in ChatBotMcpToolCatalog.Tools)
        {
            tool.Tags.ShouldContain(ChatBotMcpToolMetadata.ExposureMarker);
            tool.Description.ShouldContain(ChatBotMcpToolMetadata.ExposureMarker);
            tool.ContractName.ShouldNotBe("CaptureMailboxMessageIntake");
            tool.ContractName.ShouldNotBe("SetAssociationConfidenceThresholds");
            tool.ContractName.ShouldNotBe("ExecuteLowRiskAIAssistance");
        }
    }

    [Fact]
    public static void ToolCatalogShouldMapOnlyTheBoundedMcpCommandAndQueryContracts()
    {
        var expected = new Dictionary<string, (string ContractName, bool StateChanging)>(StringComparer.Ordinal)
        {
            ["chatbot.association.status"] = ("GetAssociationRoutingStatus", false),
            ["chatbot.association.associate"] = ("AssociateEmailToProject", true),
            ["chatbot.association.reject"] = ("RejectEmailProjectAssociation", true),
            ["chatbot.association.defer"] = ("DeferEmailProjectAssociation", true),
            ["chatbot.association.correct"] = ("CorrectEmailProjectAssociation", true),
            ["chatbot.conversation.get"] = ("GetProjectConversation", false),
            ["chatbot.task.review"] = ("GetTaskIntentReview", false),
            ["chatbot.operation.retry"] = ("RequestFailedWorkflowRetry", true),
            ["chatbot.approval.decide"] = ("DecideAiActionApproval", true),
            ["chatbot.ai_action.execute"] = ("ExecuteApprovedAIAction", true),
            ["chatbot.operation.status"] = ("GetOperationStatus", false),
            ["chatbot.operation.audit"] = ("GetOperationAuditHistory", false),
        };

        ChatBotMcpToolCatalog.Tools.Count.ShouldBe(expected.Count);
        foreach (ChatBotMcpToolMetadata tool in ChatBotMcpToolCatalog.Tools)
        {
            expected.ContainsKey(tool.Name).ShouldBeTrue(tool.Name);
            tool.ContractName.ShouldBe(expected[tool.Name].ContractName);
            tool.StateChanging.ShouldBe(expected[tool.Name].StateChanging);
            tool.RequiredArguments.ShouldNotBeEmpty(tool.Name);
            tool.RequiredArguments.Distinct(StringComparer.Ordinal).Count().ShouldBe(tool.RequiredArguments.Count);
            tool.OptionalArguments.Distinct(StringComparer.Ordinal).Count().ShouldBe(tool.OptionalArguments.Count);
            tool.OptionalArguments.ShouldContain("correlationId");
            tool.OptionalArguments.ShouldContain("taskId");
            tool.OptionalArguments.ShouldContain("tenant");
        }
    }

    [Fact]
    public static void AttributedMcpToolsShouldCarryStableNamesAndMcpExposedDescriptions()
    {
        var attributed = typeof(ChatBotMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => new
            {
                Method = method,
                Tool = method.GetCustomAttribute<McpServerToolAttribute>(),
                Description = method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(),
            })
            .Where(item => item.Tool is not null)
            .ToArray();

        attributed.Select(item => item.Tool!.Name).ShouldBe(ChatBotMcpToolCatalog.Tools.Select(static tool => tool.Name), ignoreOrder: true);
        foreach (var item in attributed)
        {
            item.Description.ShouldNotBeNull(item.Method.Name);
            item.Description!.Description.ShouldContain("mcp-exposed");
        }
    }

    [Fact]
    public static void AttributedMcpToolsShouldDeclareSafeDiscoverySemantics()
    {
        var attributed = typeof(ChatBotMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => new
            {
                Method = method,
                Tool = method.GetCustomAttribute<McpServerToolAttribute>(),
            })
            .Where(item => item.Tool is not null)
            .ToDictionary(item => item.Tool!.Name!, StringComparer.Ordinal);

        foreach (ChatBotMcpToolMetadata metadata in ChatBotMcpToolCatalog.Tools)
        {
            attributed.ContainsKey(metadata.Name).ShouldBeTrue(metadata.Name);
            McpServerToolAttribute tool = attributed[metadata.Name].Tool!;
            tool.OpenWorld.ShouldBeFalse(metadata.Name);
            tool.UseStructuredContent.ShouldBeTrue(metadata.Name);
            tool.ReadOnly.ShouldBe(!metadata.StateChanging, metadata.Name);
            tool.Destructive.ShouldBe(metadata.StateChanging, metadata.Name);
            tool.Idempotent.ShouldBeFalse(metadata.Name);
        }
    }

    [Fact]
    public static void AttributedMcpToolParametersShouldMatchCatalogArgumentContract()
    {
        var attributed = typeof(ChatBotMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => new
            {
                Method = method,
                Tool = method.GetCustomAttribute<McpServerToolAttribute>(),
            })
            .Where(item => item.Tool is not null)
            .ToDictionary(item => item.Tool!.Name!, StringComparer.Ordinal);

        foreach (ChatBotMcpToolMetadata metadata in ChatBotMcpToolCatalog.Tools)
        {
            MethodInfo method = attributed[metadata.Name].Method;
            ParameterInfo[] toolParameters = method
                .GetParameters()
                .Where(static parameter => parameter.ParameterType != typeof(CancellationToken))
                .ToArray();

            string[] required = toolParameters
                .Where(static parameter => !parameter.HasDefaultValue)
                .Select(static parameter => parameter.Name!)
                .ToArray();
            string[] optional = toolParameters
                .Where(static parameter => parameter.HasDefaultValue)
                .Select(static parameter => parameter.Name!)
                .ToArray();

            required.ShouldBe(metadata.RequiredArguments, ignoreOrder: true, metadata.Name);
            optional.ShouldBe(metadata.OptionalArguments, ignoreOrder: true, metadata.Name);
        }
    }

    [Theory]
    [InlineData("chatbot.association.associate", typeof(AssociateEmailToProjectCommand))]
    [InlineData("chatbot.association.reject", typeof(RejectEmailProjectAssociationCommand))]
    [InlineData("chatbot.association.defer", typeof(DeferEmailProjectAssociationCommand))]
    [InlineData("chatbot.association.correct", typeof(CorrectEmailProjectAssociationCommand))]
    [InlineData("chatbot.operation.retry", typeof(RequestFailedWorkflowRetryCommand))]
    [InlineData("chatbot.approval.decide", typeof(DecideAiActionApprovalCommand))]
    [InlineData("chatbot.ai_action.execute", typeof(ExecuteApprovedAIActionCommand))]
    public static async Task StateChangingToolsSubmitTypedCommandsWithMcpOrigin(string toolName, Type expectedCommandType)
    {
        IChatBotClient client = ClientReturningAcceptedCommand();
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(Invocation(toolName, ArgumentsFor(toolName)), TestContext.Current.CancellationToken);

        result.GetProperty("outcome").GetString().ShouldBe("command-accepted");
        result.GetProperty("operationId").GetString().ShouldBe("operation-command-1");
        result.GetProperty("taskId").GetString().ShouldBe("op-1");
        result.GetProperty("completionStatus").GetString().ShouldBe("accepted-projection-pending");
        result.GetProperty("auditStatus").GetString().ShouldBe("reconciling");
        await client.Received(1).SubmitAsync(
            Arg.Is<IChatBotCommand>(command => command != null && command.GetType() == expectedCommandType),
            null,
            null,
            ChatBotSurfaceOrigin.Mcp,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public static async Task ReadToolsUseClientFacadeReadMethodsOnly()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.GetAssociationRoutingStatusAsync(AssociationId, CorrelationId, TaskId, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AssociationStatus()));
        _ = client.GetProjectConversationAsync(ProjectId, null, 25, CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ProjectConversation()));
        _ = client.GetTaskIntentReviewAsync(ProjectId, "task-intent-1", CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(TaskReview()));
        _ = client.GetOperationStatusAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OperationStatus()));
        _ = client.GetOperationAuditHistoryAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OperationAudit()));
        var service = new ChatBotMcpService(client);

        await service.InvokeAsync(Invocation("chatbot.association.status", WithTrace(("associationId", AssociationId))), TestContext.Current.CancellationToken);
        await service.InvokeAsync(Invocation("chatbot.conversation.get", WithTrace(("projectId", ProjectId))), TestContext.Current.CancellationToken);
        await service.InvokeAsync(Invocation("chatbot.task.review", WithTrace(("projectId", ProjectId), ("taskIntentId", "task-intent-1"))), TestContext.Current.CancellationToken);
        await service.InvokeAsync(Invocation("chatbot.operation.status", WithTrace(("operationId", AssociationId))), TestContext.Current.CancellationToken);
        await service.InvokeAsync(Invocation("chatbot.operation.audit", WithTrace(("operationId", AssociationId))), TestContext.Current.CancellationToken);

        await client.Received(1).GetAssociationRoutingStatusAsync(AssociationId, CorrelationId, TaskId, cancellationToken: Arg.Any<CancellationToken>());
        await client.Received(1).GetProjectConversationAsync(ProjectId, null, 25, CorrelationId, TaskId, Arg.Any<CancellationToken>());
        await client.Received(1).GetTaskIntentReviewAsync(ProjectId, "task-intent-1", CorrelationId, TaskId, Arg.Any<CancellationToken>());
        await client.Received(1).GetOperationStatusAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>());
        await client.Received(1).GetOperationAuditHistoryAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>());
        await client.DidNotReceive().SubmitAsync(
            Arg.Any<IChatBotCommand>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<ChatBotSurfaceOrigin>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("chatbot.association.stats", "command_contract_invalid")]
    [InlineData("chatbot.association.associate", "command_contract_invalid")]
    public static async Task BoundaryValidationReturnsSafeMetadataOnlyDenials(string toolName, string expectedCode)
    {
        var service = new ChatBotMcpService(Substitute.For<IChatBotClient>());
        IReadOnlyDictionary<string, object?> arguments = toolName == "chatbot.association.associate"
            ? new Dictionary<string, object?>(StringComparer.Ordinal) { ["associationId"] = AssociationId }
            : new Dictionary<string, object?>(StringComparer.Ordinal);

        JsonElement result = await service.InvokeAsync(Invocation(toolName, arguments), TestContext.Current.CancellationToken);

        result.GetProperty("outcome").GetString().ShouldBe("denied");
        result.GetProperty("code").GetString().ShouldBe(expectedCode);
        result.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        result.GetProperty("safeSuggestion").GetString().ShouldNotBeNullOrWhiteSpace();
        result.GetRawText().ShouldNotContain("restricted project");
        result.GetRawText().ShouldNotContain("bearer-token");
        result.GetRawText().ShouldNotContain("raw-claim");
        result.GetRawText().ShouldNotContain("provider-payload");
    }

    [Fact]
    public static async Task InvalidEnumAndUnsupportedArgumentFailClosedWithSafeSuggestion()
    {
        var service = new ChatBotMcpService(Substitute.For<IChatBotClient>());

        JsonElement invalidEnum = await service.InvokeAsync(
            Invocation("chatbot.approval.decide", ArgumentsFor("chatbot.approval.decide", ("decision", "ship-it"))),
            TestContext.Current.CancellationToken);
        JsonElement unsupportedArgument = await service.InvokeAsync(
            Invocation("chatbot.operation.status", WithTrace(("operationId", AssociationId), ("projectName", "restricted project"))),
            TestContext.Current.CancellationToken);

        invalidEnum.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        invalidEnum.GetProperty("safeSuggestion").GetString().ShouldBe("correct-request");
        unsupportedArgument.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        unsupportedArgument.GetRawText().ShouldNotContain("restricted project");
    }

    [Fact]
    public static void ArbitraryMcpArgumentCodeShouldRemainGenericDenial()
    {
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(
            McpToolDeniedException.InvalidArgument("mcp.argument.private", "restricted private reason", "unsafe-action"));

        result.GetProperty("code").GetString().ShouldBe("generic_denial");
        result.GetProperty("category").GetString().ShouldBe("request_denied");
        result.GetProperty("safeSuggestion").GetString().ShouldBe("dismiss");
        result.GetRawText().ShouldNotContain("restricted private reason");
        result.GetRawText().ShouldNotContain("unsafe-action");
    }

    [Fact]
    public static async Task InvalidNumberAndListArgumentsFailClosedBeforeCommandSubmission()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        var service = new ChatBotMcpService(client);

        JsonElement invalidNumber = await service.InvokeAsync(
            Invocation("chatbot.operation.retry", ArgumentsFor("chatbot.operation.retry", ("expectedFailedSourceVersion", "not-a-number"))),
            TestContext.Current.CancellationToken);
        JsonElement invalidList = await service.InvokeAsync(
            Invocation("chatbot.ai_action.execute", ArgumentsFor("chatbot.ai_action.execute", ("sourceEvidenceReferences", 123))),
            TestContext.Current.CancellationToken);

        invalidNumber.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        invalidNumber.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        invalidList.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        invalidList.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        await client.DidNotReceive().SubmitAsync(
            Arg.Any<IChatBotCommand>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<ChatBotSurfaceOrigin>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public static async Task JsonObjectArgumentsFailClosedBeforeCommandSubmissionWithoutEchoingPayload()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        using JsonDocument objectPayload = JsonDocument.Parse("""{"projectName":"restricted project","candidateEvidence":"secret"}""");
        using JsonDocument listPayload = JsonDocument.Parse("""["evidence-1",{"fileName":"restricted.pdf"}]""");
        var service = new ChatBotMcpService(client);

        JsonElement invalidString = await service.InvokeAsync(
            Invocation("chatbot.association.associate", ArgumentsFor(
                "chatbot.association.associate",
                ("projectId", objectPayload.RootElement.Clone()))),
            TestContext.Current.CancellationToken);
        JsonElement invalidListMember = await service.InvokeAsync(
            Invocation("chatbot.ai_action.execute", ArgumentsFor(
                "chatbot.ai_action.execute",
                ("sourceEvidenceReferences", listPayload.RootElement.Clone()))),
            TestContext.Current.CancellationToken);

        invalidString.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        invalidString.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        invalidString.GetRawText().ShouldNotContain("restricted project");
        invalidString.GetRawText().ShouldNotContain("candidateEvidence");
        invalidListMember.GetProperty("code").GetString().ShouldBe("command_contract_invalid");
        invalidListMember.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        invalidListMember.GetRawText().ShouldNotContain("restricted.pdf");
        await client.DidNotReceive().SubmitAsync(
            Arg.Any<IChatBotCommand>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<ChatBotSurfaceOrigin>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(401, "stale credential")]
    [InlineData(403, "revoked grant")]
    [InlineData(403, "wrong surface")]
    [InlineData(403, "tenant mismatch")]
    [InlineData(404, "safe not found")]
    public static async Task BackendDenialsRemainMetadataOnly(int statusCode, string scenario)
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.SubmitAsync(
                Arg.Any<IChatBotCommand>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<ChatBotSurfaceOrigin>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<CommandSubmissionResponse>>(_ => throw RestrictedPayloadException(statusCode, scenario));
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(Invocation("chatbot.association.reject", ArgumentsFor("chatbot.association.reject")), TestContext.Current.CancellationToken);

        result.GetProperty("outcome").GetString().ShouldBe("denied");
        result.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        result.GetRawText().ShouldNotContain("restricted project");
        result.GetRawText().ShouldNotContain("bearer-token");
        result.GetRawText().ShouldNotContain("raw-claim");
        result.GetRawText().ShouldNotContain("provider-payload");
    }

    [Fact]
    public static async Task TypedBackendProblemDetailsDenialPreservesCatalogMetadataOnly()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.SubmitAsync(
                Arg.Any<IChatBotCommand>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<ChatBotSurfaceOrigin>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<CommandSubmissionResponse>>(_ => throw TypedProblemException());
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(
            Invocation("chatbot.association.reject", ArgumentsFor("chatbot.association.reject", ("correlationId", CorrelationId), ("taskId", TaskId))),
            TestContext.Current.CancellationToken);

        result.GetProperty("outcome").GetString().ShouldBe("denied");
        result.GetProperty("category").GetString().ShouldBe("authorization_denied");
        result.GetProperty("code").GetString().ShouldBe("authorization_denied");
        result.GetProperty("message").GetString().ShouldBe("The operation is not available to this caller.");
        result.GetProperty("correlationId").GetString().ShouldBe(CorrelationId);
        result.GetProperty("taskId").GetString().ShouldBe(TaskId);
        result.GetProperty("clientAction").GetString().ShouldBe("request-access");
        result.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        result.GetRawText().ShouldNotContain("restricted project");
        result.GetRawText().ShouldNotContain("bearer-token");
        result.GetRawText().ShouldNotContain("raw-claim");
        result.GetRawText().ShouldNotContain("provider-payload");
    }

    [Fact]
    public static async Task TenantArgumentIsFilterIntentOnlyAndIsNotForwardedAsAuthority()
    {
        IChatBotClient client = ClientReturningAcceptedCommand();
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(
            Invocation("chatbot.association.associate", ArgumentsFor("chatbot.association.associate", ("tenant", "tenant-alpha"), ("correlationId", CorrelationId), ("taskId", TaskId))),
            TestContext.Current.CancellationToken);

        await client.Received(1).SubmitAsync(
            Arg.Is<IChatBotCommand>(command => command != null && command.GetType() == typeof(AssociateEmailToProjectCommand)),
            CorrelationId,
            TaskId,
            ChatBotSurfaceOrigin.Mcp,
            Arg.Any<CancellationToken>());
        result.GetRawText().ShouldNotContain("tenant-alpha");
    }

    [Theory]
    [InlineData("accepted-operation", "historical-task", "accepted-operation")]
    [InlineData(null, "historical-task", "historical-task")]
    [InlineData("", "historical-task", "historical-task")]
    [InlineData(" ", null, "caller-command")]
    [InlineData(null, "", "caller-command")]
    [InlineData(null, " ", "caller-command")]
    [InlineData(" ", " ", "caller-command")]
    public static void AcceptedFormatterShouldPreserveHistoricalFallbackOnlyWithoutOperationId(string? operationId, string? taskId, string expected)
    {
        CommandSubmissionResponse receipt = new() { OperationId = operationId!, CommandId = "caller-command", TaskId = taskId };
        JsonElement formatted = ChatBotMcpResultFormatter.FormatCommandAccepted(receipt);
        formatted.GetProperty("operationId").GetString().ShouldBe(expected);
        if (string.IsNullOrWhiteSpace(taskId))
        {
            formatted.TryGetProperty("taskId", out _).ShouldBeFalse();
        }
        else
        {
            formatted.GetProperty("taskId").GetString().ShouldBe(taskId);
        }
    }

    [Fact]
    public static void OperationStatusFormatterPreservesProjectionPendingPartialSuccess()
    {
        JsonElement result = ChatBotMcpResultFormatter.FormatOperationStatus(OperationStatus());

        result.GetProperty("completionStatus").GetString().ShouldBe("accepted-projection-pending");
        result.GetProperty("auditStatus").GetString().ShouldBe("reconciling");
        result.GetProperty("partialSuccess").GetBoolean().ShouldBeTrue();
        result.GetRawText().ShouldNotContain("\"outcome\":\"success\"", Case.Insensitive);
        result.GetRawText().ShouldNotContain("\"completionStatus\":\"completed\"", Case.Insensitive);
        result.GetRawText().ShouldNotContain("done", Case.Insensitive);
    }

    [Fact]
    public static void OperationStatusFormatterShouldDenyUndefinedGeneratedCodesAndActions()
    {
        OperationStatus status = OperationStatus();
        status.TerminalReason = (ChatBotMessageCode)999999;
        status.FailureReasonCode = (ChatBotMessageCode)999999;
        status.TerminalReasonCode = (ChatBotMessageCode)999999;
        status.SafeNextActions = [(ChatBotMessageNextAction)999999];

        JsonElement result = ChatBotMcpResultFormatter.FormatOperationStatus(status);

        result.GetProperty("terminalReason").GetString().ShouldBe("generic_denial");
        result.GetProperty("failureReasonCode").GetString().ShouldBe("generic_denial");
        result.GetProperty("terminalReasonCode").GetString().ShouldBe("generic_denial");
        result.GetProperty("safeNextActions")[0].GetString().ShouldBe("dismiss");
        result.GetRawText().ShouldNotContain("999999");
    }

    /// <summary>Rejects acceptance codes and malformed categories in denied problem output.</summary>
    /// <param name="code">The supplied catalog code.</param>
    /// <param name="category">The supplied category.</param>
    [Theory]
    [InlineData("command_accepted", ProblemDetailsCategory.Authorization_denied)]
    [InlineData("association_decision_accepted", ProblemDetailsCategory.Authorization_denied)]
    [InlineData("retry_queued", ProblemDetailsCategory.Authorization_denied)]
    [InlineData("retry_accepted", ProblemDetailsCategory.Authorization_denied)]
    [InlineData("audit_unavailable", (ProblemDetailsCategory)999999)]
    public static void RefusedProblemShouldDenyIncompatibleMetadata(string code, ProblemDetailsCategory category)
    {
        var exception = new HexalithChatBotApiException<ProblemDetails>("restricted", 403, "restricted", null!,
            new ProblemDetails { Code = code, Category = category, Retryable = true, ClientAction = ProblemDetailsClientAction.RetryLater }, null);
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(exception);
        result.GetProperty("code").GetString().ShouldBe("generic_denial");
        result.GetProperty("category").GetString().ShouldBe("request_denied");
        result.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        result.GetProperty("clientAction").GetString().ShouldBe("dismiss");
        result.GetProperty("message").GetString().ShouldBe("The requested action is unavailable.");
        result.GetRawText().ShouldNotContain("accepted");
        result.GetRawText().ShouldNotContain("999999");
    }

    /// <summary>Known dependency transport failures retain catalog retry guidance without exception prose.</summary>
    /// <param name="timeout">Whether the transport failure is a timeout.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TransportFailureShouldUseSafeDependencyRetry(bool timeout)
    {
        Exception exception = timeout ? new TimeoutException("restricted transport secret")
            : new System.Net.Http.HttpRequestException("restricted transport secret");
        JsonElement result = ChatBotMcpResultFormatter.FormatSafeDenial(exception);
        result.GetProperty("clientAction").GetString().ShouldBe("retry-later");
        result.GetProperty("code").GetString().ShouldBe("dependency_degraded");
        result.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        result.GetProperty("message").GetString().ShouldBe("A required dependency is temporarily degraded.");
        result.GetRawText().ShouldNotContain("restricted");
    }

    /// <summary>Exercises action normalization with otherwise valid status metadata.</summary>
    [Fact]
    public static void OtherwiseValidStatusShouldDismissOnlyUndefinedAction()
    {
        OperationStatus status = OperationStatus();
        status.ReasonCode = ChatBotMessageCode.Command_accepted;
        status.SafeNextActions = [(ChatBotMessageNextAction)999999];
        JsonElement result = ChatBotMcpResultFormatter.FormatOperationStatus(status);
        result.GetProperty("safeNextActions")[0].GetString().ShouldBe("dismiss");
        result.GetProperty("completionStatus").GetString().ShouldBe("accepted-projection-pending");
        result.GetRawText().ShouldNotContain("999999");
        result.GetRawText().ShouldNotContain("generic_denial");
    }

    [Theory]
    [InlineData("lifecycle")]
    [InlineData("completion")]
    [InlineData("audit")]
    public static void UndefinedStatusStateShouldProduceTerminalSafeOutput(string field)
    {
        OperationStatus status = OperationStatus();
        if (field == "lifecycle") status.LifecycleState = (Hexalith.ChatBot.Client.Generated.LifecycleState)999999;
        if (field == "completion") status.CompletionStatus = (OperationCompletionStatus)999999;
        if (field == "audit") status.AuditStatus = (OperationAuditStatus)999999;

        JsonElement result = ChatBotMcpResultFormatter.FormatOperationStatus(status);
        result.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        result.GetProperty("completionStatus").GetString().ShouldBe("failed");
        result.GetProperty("partialSuccess").GetBoolean().ShouldBeFalse();
        result.GetProperty("safeNextActions")[0].GetString().ShouldBe("dismiss");
        result.GetRawText().ShouldNotContain("999999");
    }

    [Fact]
    public static async Task ReadToolResultsEmitGovernedWireNameEnumsNotRawOrdinals()
    {
        IChatBotClient client = ClientReturningReads();
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(
            Invocation("chatbot.association.status", WithTrace(("associationId", AssociationId))),
            TestContext.Current.CancellationToken);

        // Enums must surface as their governed EnumMember wire names, identical to the operation-status surface,
        // never as version-brittle integer ordinals.
        result.GetProperty("lifecycleState").GetString().ShouldBe("NeedsReview");
        result.GetProperty("redactionState").GetString().ShouldBe("metadata_only");
        result.GetProperty("reasonCodes")[0].GetString().ShouldBe("explicit-project-identifier-matched");
        result.GetProperty("lifecycleState").ValueKind.ShouldBe(JsonValueKind.String);
        result.GetProperty("redactionState").ValueKind.ShouldBe(JsonValueKind.String);
        result.GetRawText().ShouldNotContain("\"redactionState\":0");
        result.GetRawText().ShouldNotContain("\"lifecycleState\":5");
    }

    [Fact]
    public static async Task TransportAndUnexpectedFailuresBecomeMetadataOnlySafeDenials()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.SubmitAsync(
                Arg.Any<IChatBotCommand>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<ChatBotSurfaceOrigin>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<CommandSubmissionResponse>>(_ =>
                throw new System.Net.Http.HttpRequestException("connection refused to chatbot-backend:8080 bearer-token raw-claim"));
        var service = new ChatBotMcpService(client);

        JsonElement result = await service.InvokeAsync(
            Invocation("chatbot.association.reject", ArgumentsFor("chatbot.association.reject")),
            TestContext.Current.CancellationToken);

        result.GetProperty("outcome").GetString().ShouldBe("denied");
        result.GetProperty("detailsVisibility").GetString().ShouldBe("metadata-only");
        result.GetProperty("message").GetString().ShouldBe("A required dependency is temporarily degraded.");
        result.GetProperty("code").GetString().ShouldBe("dependency_degraded");
        result.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        result.GetProperty("clientAction").GetString().ShouldBe("retry-later");
        // The raw transport message (endpoint topology, fabricated secrets) must never reach the MCP client.
        result.GetRawText().ShouldNotContain("chatbot-backend");
        result.GetRawText().ShouldNotContain("bearer-token");
        result.GetRawText().ShouldNotContain("raw-claim");
    }

    [Fact]
    public static async Task CooperativeCancellationPropagatesAndIsNotMaskedAsDenial()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        var cancelled = new CancellationToken(canceled: true);
        _ = client.GetAssociationRoutingStatusAsync(AssociationId, CorrelationId, TaskId, cancellationToken: Arg.Any<CancellationToken>())
            .Returns<Task<AssociationRoutingStatus>>(_ => throw new OperationCanceledException(cancelled));
        var service = new ChatBotMcpService(client);

        await Should.ThrowAsync<OperationCanceledException>(
            () => service.InvokeAsync(
                Invocation("chatbot.association.status", WithTrace(("associationId", AssociationId))),
                cancelled));
    }

    [Fact]
    public static async Task FocusedCliAndMcpParityShouldConstructEquivalentWorkflowCalls()
    {
        await AssertReadParityAsync(
            ["association", "status", "--association-id", AssociationId],
            "chatbot.association.status",
            WithTrace(("associationId", AssociationId)),
            static client => client.Received(1).GetAssociationRoutingStatusAsync(AssociationId, CorrelationId, TaskId, cancellationToken: Arg.Any<CancellationToken>()));
        await AssertWriteParityAsync(
            AssociationCliArgs("associate"),
            "chatbot.association.associate",
            typeof(AssociateEmailToProjectCommand));
        await AssertWriteParityAsync(
            CommandCliArgs("operation retry"),
            "chatbot.operation.retry",
            typeof(RequestFailedWorkflowRetryCommand));
        await AssertWriteParityAsync(
            CommandCliArgs("approval decide"),
            "chatbot.approval.decide",
            typeof(DecideAiActionApprovalCommand));
        await AssertWriteParityAsync(
            CommandCliArgs("ai-action execute"),
            "chatbot.ai_action.execute",
            typeof(ExecuteApprovedAIActionCommand));
        await AssertReadParityAsync(
            ["operation", "status", "--operation-id", AssociationId],
            "chatbot.operation.status",
            WithTrace(("operationId", AssociationId)),
            static client => client.Received(1).GetOperationStatusAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>()));
        await AssertReadParityAsync(
            ["operation", "audit", "--operation-id", AssociationId],
            "chatbot.operation.audit",
            WithTrace(("operationId", AssociationId)),
            static client => client.Received(1).GetOperationAuditHistoryAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>()));
    }

    private static async Task AssertWriteParityAsync(string[] cliArgs, string mcpToolName, Type expectedCommandType)
    {
        IChatBotClient cliClient = ClientReturningAcceptedCommand();
        IChatBotClient mcpClient = ClientReturningAcceptedCommand();
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = await ChatBotCliCommands.InvokeAsync(
            [.. cliArgs, "--correlation-id", CorrelationId, "--task-id", TaskId],
            cliClient,
            output,
            error,
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        JsonElement mcp = await new ChatBotMcpService(mcpClient)
            .InvokeAsync(Invocation(mcpToolName, ArgumentsFor(mcpToolName, ("correlationId", CorrelationId), ("taskId", TaskId))), TestContext.Current.CancellationToken)
            .ConfigureAwait(false);

        exitCode.ShouldBe(0);
        mcp.GetProperty("outcome").GetString().ShouldBe("command-accepted");
        await cliClient.Received(1).SubmitAsync(
            Arg.Is<IChatBotCommand>(command => command != null && command.GetType() == expectedCommandType),
            CorrelationId,
            TaskId,
            ChatBotSurfaceOrigin.Cli,
            Arg.Any<CancellationToken>()).ConfigureAwait(false);
        await mcpClient.Received(1).SubmitAsync(
            Arg.Is<IChatBotCommand>(command => command != null && command.GetType() == expectedCommandType),
            CorrelationId,
            TaskId,
            ChatBotSurfaceOrigin.Mcp,
            Arg.Any<CancellationToken>()).ConfigureAwait(false);
    }

    private static async Task AssertReadParityAsync(
        string[] cliArgs,
        string mcpToolName,
        IReadOnlyDictionary<string, object?> mcpArguments,
        Func<IChatBotClient, Task> assertRead)
    {
        IChatBotClient cliClient = ClientReturningReads();
        IChatBotClient mcpClient = ClientReturningReads();
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = await ChatBotCliCommands.InvokeAsync(
            [.. cliArgs, "--correlation-id", CorrelationId, "--task-id", TaskId],
            cliClient,
            output,
            error,
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        _ = await new ChatBotMcpService(mcpClient)
            .InvokeAsync(Invocation(mcpToolName, mcpArguments), TestContext.Current.CancellationToken)
            .ConfigureAwait(false);

        exitCode.ShouldBe(0);
        await assertRead(cliClient).ConfigureAwait(false);
        await assertRead(mcpClient).ConfigureAwait(false);
    }

    private static IChatBotClient ClientReturningAcceptedCommand()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.SubmitAsync(
                Arg.Any<IChatBotCommand>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<ChatBotSurfaceOrigin>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CommandSubmissionResponse
            {
                CommandId = "cmd-1",
                OperationId = "operation-command-1",
                CorrelationId = "corr-1",
                TaskId = "op-1",
                LifecycleState = LifecycleState.Received,
                AcceptedAt = DateTimeOffset.UnixEpoch,
            }));
        return client;
    }

    private static IChatBotClient ClientReturningReads()
    {
        IChatBotClient client = Substitute.For<IChatBotClient>();
        _ = client.GetAssociationRoutingStatusAsync(AssociationId, CorrelationId, TaskId, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(AssociationStatus()));
        _ = client.GetOperationStatusAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OperationStatus()));
        _ = client.GetOperationAuditHistoryAsync(AssociationId, CorrelationId, TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OperationAudit()));
        return client;
    }

    private static ChatBotMcpInvocation Invocation(string toolName, IReadOnlyDictionary<string, object?> arguments)
        => ChatBotMcpInvocation.Create(toolName, arguments);

    private static IReadOnlyDictionary<string, object?> WithTrace(params (string Key, object? Value)[] values)
        => Args([.. values, ("correlationId", CorrelationId), ("taskId", TaskId)]);

    private static IReadOnlyDictionary<string, object?> Args(params (string Key, object? Value)[] values)
        => values.ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, object?> ArgumentsFor(string toolName, params (string Key, object? Value)[] overrides)
    {
        Dictionary<string, object?> values = toolName switch
        {
            "chatbot.association.associate" => new(StringComparer.Ordinal)
            {
                ["associationId"] = AssociationId,
                ["intakeId"] = IntakeId,
                ["projectId"] = ProjectId,
                ["evidenceFingerprint"] = EvidenceFingerprint,
                ["sourceVersion"] = 7L,
                ["schemaVersion"] = "chatbot.association-decision.v1",
            },
            "chatbot.association.reject" => new(StringComparer.Ordinal)
            {
                ["associationId"] = AssociationId,
                ["intakeId"] = IntakeId,
                ["evidenceFingerprint"] = EvidenceFingerprint,
                ["sourceVersion"] = 7L,
                ["schemaVersion"] = "chatbot.association-decision.v1",
            },
            "chatbot.association.defer" => new(StringComparer.Ordinal)
            {
                ["associationId"] = AssociationId,
                ["intakeId"] = IntakeId,
                ["evidenceFingerprint"] = EvidenceFingerprint,
                ["sourceVersion"] = 7L,
                ["schemaVersion"] = "chatbot.association-decision.v1",
            },
            "chatbot.association.correct" => new(StringComparer.Ordinal)
            {
                ["associationId"] = AssociationId,
                ["intakeId"] = IntakeId,
                ["priorProjectId"] = "project-old",
                ["targetProjectId"] = ProjectId,
                ["predecessorAssociationId"] = "assoc-previous",
                ["evidenceFingerprint"] = EvidenceFingerprint,
                ["sourceVersion"] = 7L,
                ["schemaVersion"] = "chatbot.association-correction.v1",
            },
            "chatbot.operation.retry" => new(StringComparer.Ordinal)
            {
                ["retryId"] = "retry-1",
                ["failedEventId"] = "failed-event-1",
                ["failedOperationClass"] = "projection",
                ["failureReasonCode"] = "dependency_degraded",
                ["expectedFailedSourceVersion"] = 9L,
            },
            "chatbot.approval.decide" => new(StringComparer.Ordinal)
            {
                ["projectId"] = ProjectId,
                ["approvalId"] = "approval-1",
                ["proposalId"] = "proposal-1",
                ["sourceMessageId"] = "message-1",
                ["decision"] = "approve",
                ["expectedApprovalSourceVersion"] = 3L,
                ["commandCorrelationId"] = CorrelationId,
                ["decisionId"] = "decision-1",
            },
            "chatbot.ai_action.execute" => new(StringComparer.Ordinal)
            {
                ["projectId"] = ProjectId,
                ["proposalId"] = "proposal-1",
                ["approvalId"] = "approval-1",
                ["taskIntentId"] = "task-intent-1",
                ["sourceMessageId"] = "message-1",
                ["requesterId"] = "requester-1",
                ["commandName"] = "SendProjectReply",
                ["commandAllowlistVersion"] = "allowlist-v1",
                ["expectedApprovalSourceVersion"] = 3L,
                ["expectedProposalSourceVersion"] = 4L,
                ["commandCorrelationId"] = CorrelationId,
                ["executionId"] = "execution-1",
                ["transitionId"] = "transition-1",
                ["sourceEvidenceReferences"] = new[] { "evidence-1" },
                ["affectedResourceReferences"] = new[] { "resource-1" },
                ["recipientReferences"] = new[] { "recipient-1" },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(toolName), toolName, null),
        };

        foreach ((string key, object? value) in overrides)
        {
            values[key] = value;
        }

        return values;
    }

    private static string[] AssociationCliArgs(string verb)
        => verb switch
        {
            "associate" =>
            [
                "association",
                "associate",
                "--association-id", AssociationId,
                "--intake-id", IntakeId,
                "--project-id", ProjectId,
                "--evidence-fingerprint", EvidenceFingerprint,
                "--source-version", "7",
                "--schema-version", "chatbot.association-decision.v1",
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(verb), verb, null),
        };

    private static string[] CommandCliArgs(string command)
        => command switch
        {
            "operation retry" =>
            [
                "operation",
                "retry",
                "--retry-id", "retry-1",
                "--failed-event-id", "failed-event-1",
                "--failed-operation-class", "projection",
                "--failure-reason-code", "dependency_degraded",
                "--expected-failed-source-version", "9",
            ],
            "approval decide" =>
            [
                "approval",
                "decide",
                "--project-id", ProjectId,
                "--approval-id", "approval-1",
                "--proposal-id", "proposal-1",
                "--source-message-id", "message-1",
                "--decision", "approve",
                "--expected-approval-source-version", "3",
                "--command-correlation-id", CorrelationId,
                "--decision-id", "decision-1",
            ],
            "ai-action execute" =>
            [
                "ai-action",
                "execute",
                "--project-id", ProjectId,
                "--proposal-id", "proposal-1",
                "--approval-id", "approval-1",
                "--task-intent-id", "task-intent-1",
                "--source-message-id", "message-1",
                "--requester-id", "requester-1",
                "--command-name", "SendProjectReply",
                "--command-allowlist-version", "allowlist-v1",
                "--expected-approval-source-version", "3",
                "--expected-proposal-source-version", "4",
                "--command-correlation-id", CorrelationId,
                "--execution-id", "execution-1",
                "--transition-id", "transition-1",
                "--source-evidence", "evidence-1",
                "--affected-resource", "resource-1",
                "--recipient", "recipient-1",
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
        };

    private static HexalithChatBotApiException RestrictedPayloadException(int statusCode, string scenario)
        => new(
            $"raw server payload containing restricted project for {scenario}",
            statusCode,
            response: "restricted project secret bearer-token raw-claim provider-payload",
            headers: new Dictionary<string, IEnumerable<string>>(),
            innerException: null);

    private static HexalithChatBotApiException<ProblemDetails> TypedProblemException()
        => new(
            "raw server payload containing restricted project",
            403,
            response: "restricted project secret bearer-token raw-claim provider-payload",
            headers: new Dictionary<string, IEnumerable<string>>(),
            result: new ProblemDetails
            {
                Status = 403,
                Category = ProblemDetailsCategory.Authorization_denied,
                Code = "authorization_denied",
                Message = "The operation is not available to this caller.",
                CorrelationId = CorrelationId,
                TaskId = TaskId,
                Retryable = false,
                ClientAction = ProblemDetailsClientAction.RequestAccess,
                Details = new ProblemDetailsDetails { Visibility = ProblemDetailsDetailsVisibility.Metadata_only },
            },
            innerException: null);

    private static OperationStatus OperationStatus()
        => new()
        {
            OperationId = AssociationId,
            CommandId = "cmd-1",
            CorrelationId = CorrelationId,
            LifecycleState = LifecycleState.Received,
            RetryCount = 1,
            CompletionStatus = OperationCompletionStatus.AcceptedProjectionPending,
            AuditStatus = OperationAuditStatus.Reconciling,
            SafeNextActions = [ChatBotMessageNextAction.RetryLater],
            AcceptedAt = DateTimeOffset.UnixEpoch,
            LastUpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1),
        };

    private static OperationAuditHistory OperationAudit()
        => new()
        {
            OperationId = AssociationId,
            AuditStatus = OperationAuditStatus.Committed,
        };

    private static AssociationRoutingStatus AssociationStatus()
        => new()
        {
            AssociationId = AssociationId,
            IntakeId = IntakeId,
            LifecycleState = LifecycleState.NeedsReview,
            CorrelationId = CorrelationId,
            SourceVersion = 7,
            ConfidenceScore = 0.87,
            RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
            ReasonCodes = [AssociationReasonCode.ExplicitProjectIdentifierMatched],
        };

    private static ProjectConversationResponse ProjectConversation()
        => new()
        {
            ProjectId = ProjectId,
            CorrelationId = CorrelationId,
            ConversationState = LifecycleState.Associated,
            RedactionState = ProjectConversationResponseRedactionState.Metadata_only,
        };

    private static TaskIntentReview TaskReview()
        => new()
        {
            ProjectId = ProjectId,
            TaskIntentId = "task-intent-1",
            Available = true,
            ReasonCode = "available",
            CorrelationId = CorrelationId,
            RedactionState = TaskIntentReviewRedactionState.Metadata_only,
        };
}
