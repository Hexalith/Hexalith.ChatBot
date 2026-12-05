using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

public static partial class OpenApiContractSpineTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string ContractPath = Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml");

    [Fact]
    public static void CanonicalOperationContractShouldDeclareSeparateStatesRevisionGuardAndOptionalLegacyCompatibleMetadata()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode guard = Mapping(schemas, "CommandOperationConcurrency");
        Scalar(guard, "type").ShouldBe("object");
        Scalar(guard, "additionalProperties").ShouldBe("false");
        Scalar(Mapping(Mapping(guard, "properties"), "expectedRevision"), "type").ShouldBe("integer");
        Sequence(guard, "required").Children.OfType<YamlScalarNode>().Select(node => node.Value).ShouldBe(["expectedRevision"]);
        Scalar(Mapping(Mapping(guard, "properties"), "expectedRevision"), "minimum").ShouldBe("0");
        Scalar(Mapping(Mapping(guard, "properties"), "expectedRevision"), "format").ShouldBe("int64");
        YamlMappingNode slot = Mapping(Mapping(guard, "properties"), "decisionSlotId");
        Scalar(slot, "type").ShouldBe("string");
        Scalar(slot, "minLength").ShouldBe("1");
        Scalar(slot, "pattern").ShouldBe("^[a-zA-Z0-9:._-]+$");
        Scalar(slot, "maxLength").ShouldBe("240");
        Sequence(Mapping(schemas, "CommandExecutionState"), "enum").Children.OfType<YamlScalarNode>().Select(node => node.Value)
            .ShouldBe(["Received", "Admitted", "Committed", "Rejected", "Failed"]);
        Sequence(Mapping(schemas, "CommandProjectionState"), "enum").Children.OfType<YamlScalarNode>().Select(node => node.Value)
            .ShouldBe(["ProjectionPending", "Projected", "ProjectionLagging"]);
        Sequence(Mapping(schemas, "CommandExecutionState"), "enum").Children.OfType<YamlScalarNode>().Select(node => node.Value)
            .ShouldBe(Enum.GetNames<Hexalith.ChatBot.Contracts.Enums.CommandExecutionState>());
        Sequence(Mapping(schemas, "CommandProjectionState"), "enum").Children.OfType<YamlScalarNode>().Select(node => node.Value)
            .ShouldBe(Enum.GetNames<Hexalith.ChatBot.Contracts.Enums.CommandProjectionState>());
        YamlMappingNode status = Mapping(schemas, "OperationStatus");
        string[] canonical = ["executionState", "projectionState", "canonicalRevision", "origin", "resourceIds", "createdAt",
            "expectedRevision", "committedRevision", "equivalenceVersion", "predecessorOperationId", "lastTransition", "hasPartialOutputs"];
        ShouldContainAll(RequiredKeys(Mapping(status, "properties")), canonical);
        string[] required = Sequence(status, "required").Children.OfType<YamlScalarNode>().Select(node => node.Value!).ToArray();
        required.Intersect(canonical).ShouldBeEmpty();
        ShouldContainAll(Sequence(Mapping(schemas, "CommandOperationTransition"), "required").Children.OfType<YamlScalarNode>().Select(node => node.Value!).ToArray(),
            ["revision", "state", "projectionState", "occurredAt", "reasonCode", "correlationId"]);
        RequiredKeys(Mapping(Mapping(schemas, "CommandOperationTransition"), "properties")).ShouldNotContain("actorId");
        Scalar(Mapping(Mapping(status, "properties"), "completionStatus"), "description").ShouldContain("Compatibility");
        Scalar(Mapping(Mapping(status, "properties"), "auditStatus"), "description").ShouldContain("compatibility");
        Scalar(Mapping(Mapping(status, "properties"), "retryEligible"), "description").ShouldContain("approved retry profile");
    }

    [Fact]
    public static void ContractSpineShouldDeclareOpenApiFoundation()
    {
        YamlMappingNode root = LoadContract();

        Scalar(root, "openapi").ShouldBe("3.1.0");
        Mapping(root, "info").Children.Keys.Select(static key => ((YamlScalarNode)key).Value).ShouldContain("title");
        Sequence(root, "servers").Children.OfType<YamlMappingNode>().Select(static server => Scalar(server, "url")).ShouldContain("/api/v1");
        ShouldContainAll(
            Mapping(root, "components").Children.Keys.Select(static key => ((YamlScalarNode)key).Value.ShouldNotBeNull()).ToArray(),
            ["securitySchemes", "headers", "parameters", "responses", "schemas"]);
    }

    [Fact]
    public static void ContractSpineShouldExposeCommandSubmissionOperationStatusAndProjectConversation()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode commandOperation = Operation(root, "/api/v1/commands", "post");
        YamlMappingNode statusOperation = Operation(root, "/api/v1/operations/{operationId}", "get");
        YamlMappingNode conversationOperation = Operation(root, "/api/v1/projects/{projectId}/conversation", "get");

        Scalar(commandOperation, "operationId").ShouldBe("SubmitCommand");
        Scalar(statusOperation, "operationId").ShouldBe("GetOperationStatus");
        Scalar(conversationOperation, "operationId").ShouldBe("GetProjectConversation");
        commandOperation.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value).ShouldContain("x-hexalith-command-submission");
        statusOperation.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value).ShouldContain("x-hexalith-operation-status");
        conversationOperation.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value).ShouldContain("x-hexalith-project-conversation");
        commandOperation.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value).ShouldNotContain("x-hexalith-command-gateway-stage");

        string contractText = File.ReadAllText(ContractPath);
        contractText.ShouldNotContain("CommandGateway", Case.Insensitive);
        contractText.ShouldNotContain("Dapr", Case.Insensitive);
        contractText.ShouldNotContain("EventStore envelope", Case.Insensitive);
    }

    [Fact]
    public static void CommandSubmissionOperationShouldCoverHappyPathAndCriticalFailures()
    {
        YamlMappingNode operation = Operation(LoadContract(), "/api/v1/commands", "post");
        string description = Scalar(operation, "description");
        description.ShouldContain(
            "After earlier admission checks, including authorization and the policy persistence gate, " +
            "every mutation and bookkeeping write, with or without caller concurrency, fails closed with HTTP 503 " +
            "and the non-retryable canonical_execution_unavailable catalog code until accepted atomic owner participation " +
            "is available; callers must not automatically retry that refusal.");
        description.ShouldContain(
            "The policy persistence gate takes precedence for all eight policy snapshot commands, " +
            "returning HTTP 503 dependency_degraded with retryable: true and clientAction: retry-later even when concurrency is present.");
        string[] responseCodes = RequiredKeys(Mapping(operation, "responses"));

        ShouldContainAll(responseCodes, ["202", "400", "401", "403", "409", "422", "500", "503"]);
    }

    [Fact]
    public static void AcceptedReplayAndStatusSchemasShouldShareTheCompleteSafeOutcome()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        string[] safeFields = ["commandId", "correlationId", "operationId", "lifecycleState", "acceptedAt", "reasonCode", "retryEligible"];
        YamlMappingNode accepted = Mapping(schemas, "AcceptedCommand");
        YamlMappingNode prior = Mapping(schemas, "PriorCommandOutcome");
        YamlMappingNode status = Mapping(schemas, "OperationStatus");

        foreach (YamlMappingNode schema in new[] { accepted, prior })
        {
            string[] required = Sequence(schema, "required").Children.OfType<YamlScalarNode>()
                .Select(static value => value.Value.ShouldNotBeNull()).ToArray();
            ShouldContainAll(required, safeFields);
            required.ShouldNotContain("taskId");
            required.ShouldNotContain("priorOutcome");
            RequiredKeys(Mapping(schema, "properties")).ShouldContain("taskId");
            Mapping(Mapping(schema, "properties"), "acceptedAt").Children[new YamlScalarNode("format")]
                .ShouldBeOfType<YamlScalarNode>().Value.ShouldBe("date-time");
        }

        string[] statusRequired = Sequence(status, "required").Children.OfType<YamlScalarNode>()
            .Select(static value => value.Value.ShouldNotBeNull()).ToArray();
        ShouldContainAll(statusRequired, ["operationId", "commandId", "correlationId", "lifecycleState", "retryCount",
            "completionStatus", "auditStatus", "partialOutputs", "safeNextActions", "operationClass", "maxAttempts",
            "acceptedAt", "lastUpdatedAt", "reasonCode", "retryEligible"]);
        statusRequired.ShouldNotContain("priorOutcome");
        ShouldContainAll(Sequence(Mapping(schemas, "OperationStatusPartialOutputs"), "required").Children.OfType<YamlScalarNode>()
            .Select(static value => value.Value.ShouldNotBeNull()).ToArray(), ["acceptedAt", "completionStatus", "auditStatus"]);
        Scalar(Mapping(Mapping(status, "properties"), "priorOutcome"), "$ref")
            .ShouldBe("#/components/schemas/PriorCommandOutcome");
    }

    [Fact]
    public static void PriorOperationOutcomeShouldRoundTripWithThePublishedWireContract()
    {
        OperationPriorOutcome outcome = new(
            CommandId: "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId: "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            LifecycleState: Enums.LifecycleState.CorrectionDelayed,
            AcceptedAt: new DateTimeOffset(2026, 10, 15, 11, 59, 55, TimeSpan.Zero),
            ReasonCode: Messages.ChatBotMessageCodes.CommandAccepted,
            RetryEligible: true,
            TaskId: "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        string json = JsonSerializer.Serialize(outcome, JsonSerializerOptions.Web);

        JsonSerializer.Deserialize<OperationPriorOutcome>(json, JsonSerializerOptions.Web).ShouldBe(outcome);

        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = Mapping(Mapping(Mapping(root, "components"), "schemas"), "PriorCommandOutcome");
        YamlMappingNode value = LoadMapping(json);
        RequiredKeys(value).Order(StringComparer.Ordinal)
            .ShouldBe(RequiredKeys(Mapping(schema, "properties")).Order(StringComparer.Ordinal));
        Sequence(schema, "required").Children.OfType<YamlScalarNode>().Select(node => node.Value)
            .Order(StringComparer.Ordinal).ShouldBe(RequiredKeys(value).Where(static key => key != "taskId").Order(StringComparer.Ordinal));
        ValidateExampleNode(root, value, schema, "PriorCommandOutcome");
    }

    [Theory]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAY", true)]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAZ", true)]
    [InlineData("", false)]
    [InlineData("not-an-operation", false)]
    [InlineData("01arz3ndektsv4rrffq69g5fay", false)]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAI", false)]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAY0", false)]
    public static void OperationIdentifiersShouldValidateTheirCommonUlidShapeAtEveryHistoricalLocation(string identifier, bool valid)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");
        YamlMappingNode statusProperties = Mapping(Mapping(schemas, "OperationStatus"), "properties");
        YamlMappingNode[] locations = [
            Mapping(Sequence(Operation(root, "/api/v1/operations/{operationId}", "get"), "parameters").Children[0].ShouldBeOfType<YamlMappingNode>(), "schema"),
            Mapping(Sequence(Operation(root, "/api/v1/operations/{operationId}/audit-history", "get"), "parameters").Children[0].ShouldBeOfType<YamlMappingNode>(), "schema"),
            Mapping(statusProperties, "operationId"),
            Mapping(statusProperties, "originalOperationId"),
            Mapping(statusProperties, "predecessorOperationId"),
            Mapping(Mapping(Mapping(schemas, "OperationAuditHistory"), "properties"), "operationId"),
            Mapping(Mapping(Mapping(schemas, "AcceptedCommand"), "properties"), "operationId"),
            Mapping(Mapping(Mapping(schemas, "PriorCommandOutcome"), "properties"), "operationId"),
        ];
        foreach (YamlMappingNode schema in locations)
        {
            Scalar(schema, "$ref").ShouldBe("#/components/schemas/CommandId");
            if (valid) { ValidateExampleNode(root, new YamlScalarNode(identifier), schema, "operation-identifier"); }
            else { Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, new YamlScalarNode(identifier), schema, "operation-identifier")); }
        }
    }

    [Theory]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAY", true)]
    [InlineData("invalid", false)]
    public static void ExampleValidationMustRejectBothOverlappingAndUnmatchedOneOfBranches(string identifier, bool overlaps)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = LoadMapping("""
            oneOf:
              - $ref: '#/components/schemas/TaskId'
              - $ref: '#/components/schemas/CommandId'
            """);
        Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, new YamlScalarNode(identifier), schema, "overlap"))
            .Message.ShouldContain("exactly one");
        if (overlaps)
        {
            foreach (YamlMappingNode branch in Sequence(schema, "oneOf").Children.OfType<YamlMappingNode>())
            {
                ValidateExampleNode(root, new YamlScalarNode(identifier), branch, "valid-branch");
            }
        }
    }

    [Fact]
    public static void ExampleValidationMustAcceptExactlyOneMatchingOneOfBranch()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = LoadMapping("""
            oneOf:
              - $ref: '#/components/schemas/TaskId'
              - type: integer
            """);
        ValidateExampleNode(root, new YamlScalarNode("01ARZ3NDEKTSV4RRFFQ69G5FAY"), schema, "one-match");
    }

    [Theory]
    [InlineData("true", true, false)]
    [InlineData("true", false, true)]
    [InlineData("false", true, true)]
    [InlineData("false", false, false)]
    [InlineData("!!bool 'true'", false, true)]
    [InlineData("!!bool \"false\"", true, true)]
    public static void ExampleValidationMustCountBooleanOneOfBranches(string booleanBranch, bool stringValue, bool valid)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = LoadMapping($"""
            oneOf:
              - type: string
              - {booleanBranch}
            """);
        YamlNode value = stringValue ? new YamlScalarNode("value") : new YamlMappingNode();
        if (valid)
        {
            ValidateExampleNode(root, value, schema, "boolean-branch");
        }
        else
        {
            Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, value, schema, "boolean-branch"))
                .Message.ShouldContain("exactly one");
        }
    }

    [Theory]
    [InlineData("'true'")]
    [InlineData("\"false\"")]
    [InlineData("!!str true")]
    [InlineData("!!str false")]
    [InlineData("True")]
    [InlineData("fAlSe")]
    public static void ExampleValidationMustRejectNonBooleanScalarOneOfBranches(string scalarBranch)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = LoadMapping($"""
            oneOf:
              - {scalarBranch}
            """);

        Should.Throw<InvalidDataException>(() => ValidateExampleNode(root, new YamlScalarNode("value"), schema, "scalar-branch"))
            .Message.ShouldContain("must be a boolean or schema object");
    }

    [Theory]
    [InlineData("[]", "must be a boolean or schema object")]
    [InlineData("{ $ref: [] }", "expected YamlScalarNode")]
    [InlineData("{ $ref: 'invalid-reference' }", "must be a local reference")]
    [InlineData("{ $ref: '#/missing' }", "does not resolve")]
    public static void ExampleValidationMustRejectDefectiveNestedOneOfBranches(string propertySchema, string diagnostic)
    {
        YamlMappingNode schema = LoadMapping($"""
            oneOf:
              - type: object
              - type: object
                properties:
                  value: {propertySchema}
            """);

        Should.Throw<InvalidDataException>(() => ValidateExampleNode(new YamlMappingNode(), LoadMapping("value: example"), schema, "nested"))
            .Message.ShouldContain(diagnostic);
    }

    [Theory]
    [InlineData("{ value: safe-token }", true)]
    [InlineData("{ unrelated: safe-token }", false)]
    [InlineData("{ value: wrong-pattern }", false)]
    [InlineData("{ value: [safe-token] }", false)]
    public static void ExampleValidationMustApplySiblingConstraintsAfterOneOf(string example, bool valid)
    {
        YamlMappingNode schema = LoadMapping("""
            oneOf:
              - true
              - false
            type: object
            required: [value]
            properties:
              value:
                oneOf:
                  - true
                  - false
                type: string
                pattern: '^safe-'
            """);
        YamlMappingNode value = LoadMapping(example);

        if (valid)
        {
            ValidateExampleNode(new YamlMappingNode(), value, schema, "siblings");
        }
        else
        {
            Should.Throw<ShouldAssertException>(() => ValidateExampleNode(new YamlMappingNode(), value, schema, "siblings"))
                .Message.ShouldContain("siblings.value");
        }
    }

    [Fact]
    public static void ExampleValidationMustRejectEmptyDeclaredSafeNextActions()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");
        YamlMappingNode actions = Mapping(Mapping(Mapping(schemas, "OperationStatus"), "properties"), "safeNextActions");
        Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, new YamlSequenceNode(), actions, "OperationStatus.safeNextActions"))
            .Message.ShouldContain("OperationStatus.safeNextActions");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public static void ExampleValidationMustEnforceDeclaredArrayCardinality(int count, bool valid)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode schema = new()
        {
            { new YamlScalarNode("type"), new YamlScalarNode("array") },
            { new YamlScalarNode("minItems"), new YamlScalarNode("1") },
            { new YamlScalarNode("maxItems"), new YamlScalarNode("2") },
            { new YamlScalarNode("items"), new YamlMappingNode { { new YamlScalarNode("type"), new YamlScalarNode("string") } } },
        };
        YamlSequenceNode values = new();
        for (int index = 0; index < count; index++)
        {
            values.Children.Add(new YamlScalarNode("none"));
        }
        if (valid)
        {
            ValidateExampleNode(root, values, schema, "bounded-array");
        }
        else
        {
            Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, values, schema, "bounded-array"));
        }
    }

    [Fact]
    public static void PublishedAcceptedStatusAndProblemExamplesShouldMatchTheirReferencedSchemas()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode responses = Mapping(Mapping(root, "components"), "responses");
        foreach (string responseName in new[]
        {
            "AcceptedCommand", "OperationStatus", "ValidationFailure", "SafeAuthorizationDenial401",
            "SafeAuthorizationDenial403", "Conflict", "InternalFailure",
        })
        {
            YamlMappingNode content = Mapping(Mapping(responses, responseName), "content");
            YamlMappingNode media = content.Children.Values.OfType<YamlMappingNode>().ShouldHaveSingleItem();
            YamlMappingNode schema = Mapping(media, "schema");
            foreach (YamlNode exampleNode in Mapping(media, "examples").Children.Values)
            {
                YamlMappingNode exampleRef = exampleNode.ShouldBeOfType<YamlMappingNode>();
                YamlMappingNode example = ResolveLocalReference(root, Scalar(exampleRef, "$ref")).ShouldBeOfType<YamlMappingNode>();
                ValidateExampleNode(root, example.Children[new YamlScalarNode("value")], schema, responseName);
            }
        }
    }

    /// <summary>
    /// Validates representative catalog spellings and rejects malformed alternatives.
    /// </summary>
    [Theory]
    [InlineData("approval-required", true)]
    [InlineData("classifier-indeterminate", true)]
    [InlineData("authentication_denied", true)]
    [InlineData("project_ai_context_package_unavailable", true)]
    [InlineData("Approval-required", false)]
    [InlineData("-approval", false)]
    [InlineData("_approval", false)]
    [InlineData("approval required", false)]
    [InlineData("approval/required", false)]
    [InlineData("", false)]
    public static void ProblemDetailsCodeSchemaShouldValidateRepresentativeSpellings(string code, bool valid)
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode codeSchema = ProblemDetailsCodeSchema(root);
        if (valid)
        {
            ValidateExampleNode(root, new YamlScalarNode(code), codeSchema, "ProblemDetails.code");
        }
        else
        {
            Should.Throw<ShouldAssertException>(() => ValidateExampleNode(root, new YamlScalarNode(code), codeSchema, "ProblemDetails.code"));
        }
    }

    [Fact]
    public static void ProblemDetailsCodeSchemaShouldAcceptEveryPublishedCatalogSpelling()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode codeSchema = ProblemDetailsCodeSchema(root);
        foreach (string catalogCode in Messages.ChatBotMessageCodes.All)
        {
            ValidateExampleNode(root, new YamlScalarNode(catalogCode), codeSchema, "ProblemDetails.code:" + catalogCode);
        }
    }

    [Fact]
    public static void CommandRequestShouldRequireJsonAndBoundCommandTypeBeforeAdmission()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode operation = Operation(root, "/api/v1/commands", "post");
        RequiredKeys(Mapping(Mapping(operation, "requestBody"), "content")).ShouldBe(["application/json"]);

        YamlMappingNode request = Mapping(Mapping(Mapping(root, "components"), "schemas"), "CommandSubmissionRequest");
        YamlMappingNode commandType = Mapping(Mapping(request, "properties"), "commandType");
        Scalar(commandType, "maxLength").ShouldBe("160");
        Scalar(commandType, "pattern").ShouldBe("^[A-Z][A-Za-z0-9]*$");
    }

    [Fact]
    public static void ContractSpineShouldDeclareRequiredSharedSchemasHeadersAndResponses()
    {
        YamlMappingNode components = Mapping(LoadContract(), "components");

        ShouldContainAll(RequiredKeys(Mapping(components, "headers")), [
            "CorrelationId",
            "TaskId",
            "RetryAfter",
        ]);

        ShouldContainAll(RequiredKeys(Mapping(components, "responses")), [
            "AcceptedCommand",
            "OperationStatus",
            "ValidationFailure",
            "SafeAuthorizationDenial401",
            "SafeAuthorizationDenial403",
            "Conflict",
            "InternalFailure",
        ]);

        ShouldContainAll(RequiredKeys(Mapping(components, "schemas")), [
            "AcceptedCommand",
            "ProblemDetails",
            "ProblemDetailsDetails",
            "CommandSubmissionRequest",
            "CommandSubmissionResponse",
            "CaptureTaskIntent",
            "OperationStatus",
            "OperationCompletionStatus",
            "OperationAuditStatus",
            "LifecycleState",
            "ChatBotHealthStatus",
            "RiskClass",
            "ActorType",
            "ThresholdBand",
            "ProjectConversationResponse",
            "ProjectConversationItem",
            "ProjectConversationItemClassification",
            "ProjectConversationDetectedIntent",
            "TaskIntentRecord",
            "TaskIntentSourceEvidenceOffset",
            "TaskIntentState",
            "ProjectConversationAiSummaryProvenance",
            "ProjectConversationReviewHistoryEntry",
            "ProjectConversationItemStatusSummary",
            "ProjectConversationItemStatusFacet",
            "ProjectConversationClassificationKind",
            "ProjectConversationDetectedActionKind",
            "ProjectConversationCursorPage",
            "ProjectConversationReadStatus",
            "ProjectConversationItemKind",
            "ProjectConversationActorKind",
            "ApprovalEventKind",
            "ApprovalStatus",
            "ApprovalDecisionKind",
            "ApprovalEvidenceFreshness",
            "DecideAiActionApproval",
            "ExecuteLowRiskAIAssistance",
            "ExecuteApprovedAIAction",
            "CreateOutboundDraft",
            "OutboundDraftContent",
            "SubmitTenantPolicyChange",
            "ApproveTenantPolicyChange",
            "TenantPolicyChangeSet",
            "TenantPolicyValue",
            "ComplianceAuditFilterRef",
            "ComplianceAuditQueryFilters",
            "ComplianceAuditResultRow",
            "ComplianceAuditDetail",
            "ComplianceAuditSearchResult",
            "SearchComplianceAuditRecords",
            "GetComplianceAuditDetail",
            "RequestComplianceInvestigation",
            "RequestComplianceEscalation",
            "SubmitRetentionConfigurationChange",
            "RetentionConfigurationChangeSet",
            "RetentionWindow",
            "RetentionSnapshotMetadata",
            "ApprovedAiActionExecutionRecord",
            "LowRiskAiAssistanceKind",
            "LowRiskAiAssistanceExecutionRecord",
        ]);
    }

    [Fact]
    public static void ApprovalDecisionSchemaShouldKeepTenantAndAuthorityServerOwned()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode decision = Mapping(schemas, "DecideAiActionApproval");
        string contract = decision.ToString();

        ShouldContainAll(RequiredKeys(Mapping(decision, "properties")), [
            "projectId",
            "approvalId",
            "proposalId",
            "sourceMessageId",
            "decision",
            "expectedApprovalSourceVersion",
            "correlationId",
            "decisionId",
            "rationaleRedactionState",
        ]);
        contract.ShouldNotContain("tenantId", Case.Insensitive);
        contract.ShouldNotContain("actorIdentity", Case.Insensitive);
        contract.ShouldNotContain("authority", Case.Insensitive);
    }

    [Fact]
    public static void LowRiskAiExecutionSchemasShouldBeMetadataOnly()
    {
        string contract = File.ReadAllText(ContractPath);
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        RequiredKeys(Mapping(schemas, "ExecuteLowRiskAIAssistance")).ShouldNotBeEmpty();
        RequiredKeys(Mapping(schemas, "LowRiskAiAssistanceExecutionRecord")).ShouldNotBeEmpty();

        contract.ShouldContain("ExecuteLowRiskAIAssistance");
        contract.ShouldContain("LowRiskAiAssistanceExecutionRecord");
        contract.ShouldContain("summarize-visible-context");
        contract.ShouldNotContain("prompt:");
        contract.ShouldNotContain("completion:");
        contract.ShouldNotContain("providerPayload");
        contract.ShouldNotContain("rawFileContent");
        contract.ShouldNotContain("localPath");
    }

    [Fact]
    public static void ApprovedAiExecutionSchemasShouldBeMetadataOnlyAndServerAuthorityOwned()
    {
        string contract = File.ReadAllText(ContractPath);
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode execution = Mapping(schemas, "ExecuteApprovedAIAction");

        ShouldContainAll(RequiredKeys(Mapping(execution, "properties")), [
            "projectId",
            "proposalId",
            "approvalId",
            "taskIntentId",
            "sourceMessageId",
            "requesterId",
            "commandName",
            "commandAllowlistVersion",
            "expectedApprovalSourceVersion",
            "expectedProposalSourceVersion",
            "correlationId",
            "executionId",
            "transitionId",
        ]);

        contract.ShouldContain("ExecuteApprovedAIAction");
        contract.ShouldContain("ApprovedAiActionExecutionRecord");
        contract.ShouldContain("Project.AppendConversationMessage");
        execution.ToString().ShouldNotContain("tenantId", Case.Insensitive);
        execution.ToString().ShouldNotContain("actorIdentity", Case.Insensitive);
        contract.ShouldNotContain("rawPrompt", Case.Insensitive);
        contract.ShouldNotContain("providerPayload", Case.Insensitive);
        contract.ShouldNotContain("rawFileContent", Case.Insensitive);
        contract.ShouldNotContain("rawEmailBody", Case.Insensitive);
    }

    [Fact]
    public static void LifecycleStateSchemaShouldUseCanonicalValuesOnly()
    {
        YamlMappingNode lifecycleState = Mapping(Mapping(Mapping(LoadContract(), "components"), "schemas"), "LifecycleState");

        Sequence(lifecycleState, "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "Received",
                    "Proposed",
                    "Associated",
                    "Rejected",
                    "Deferred",
                    "NeedsReview",
                    "Failed",
                    "Skipped",
                    "Corrected",
                    "Correcting",
                    "Correction-delayed",
                ],
                ignoreOrder: false);

        string contractText = lifecycleState.ToString();
        foreach (string legacyState in new[] { "pending", "accepted", "running", "succeeded", "cancelled" })
        {
            Regex.IsMatch(contractText, $"^\\s*- {Regex.Escape(legacyState)}\\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)
                .ShouldBeFalse();
            contractText.ShouldNotContain($"lifecycleState: {legacyState}", Case.Sensitive);
        }
    }

    [Fact]
    public static void ChatBotHealthStatusSchemaShouldUseStableLowercaseValues()
    {
        YamlMappingNode healthStatus = Mapping(Mapping(Mapping(LoadContract(), "components"), "schemas"), "ChatBotHealthStatus");

        Sequence(healthStatus, "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["healthy", "degraded", "failed", "unknown"], ignoreOrder: false);
    }

    [Fact]
    public static void ProjectConversationClassificationSchemasShouldUseStableSafeWireValues()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        Sequence(Mapping(schemas, "ProjectConversationClassificationKind"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["informational", "actionable"], ignoreOrder: false);
        Sequence(Mapping(schemas, "ProjectConversationDetectedActionKind"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["request-information", "request-action", "request-decision", "inform-only"], ignoreOrder: false);

        string contract = File.ReadAllText(ContractPath);
        contract.ShouldContain("classification:");
        contract.ShouldContain("aiSummaryProvenance:");
        contract.ShouldContain("reviewHistory:");
        contract.ShouldNotContain("rawEmailBody", Case.Insensitive);
        contract.ShouldNotContain("auditEnvelope", Case.Insensitive);
    }

    [Fact]
    public static void OperationStatusSchemaShouldExposeFr80MetadataAndNeverFalseDone()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode status = Mapping(schemas, "OperationStatus");
        string[] required = Sequence(status, "required").Children.OfType<YamlScalarNode>().Select(static value => value.Value.ShouldNotBeNull()).ToArray();

        ShouldContainAll(
            required,
            [
                "operationId",
                "commandId",
                "correlationId",
                "lifecycleState",
                "retryCount",
                "completionStatus",
                "auditStatus",
                "partialOutputs",
                "safeNextActions",
                "acceptedAt",
                "lastUpdatedAt",
            ]);

        Sequence(Mapping(schemas, "OperationCompletionStatus"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["accepted-projection-pending", "completed", "failed"], ignoreOrder: false);
        Sequence(Mapping(schemas, "OperationAuditStatus"), "enum").Children
            .OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["committed", "reconciling"], ignoreOrder: false);
    }

    [Fact]
    public static void LocalReferencesShouldResolveWithinContractSpine()
    {
        YamlMappingNode root = LoadContract();
        string text = File.ReadAllText(ContractPath);
        string[] references = LocalReferencePattern().Matches(text).Select(static match => match.Groups["ref"].Value).Distinct(StringComparer.Ordinal).ToArray();

        references.ShouldNotBeEmpty();
        foreach (string reference in references)
        {
            ResolveLocalReference(root, reference).ShouldNotBeNull(reference);
        }
    }

    [Fact]
    public static void ClientControlledInputsShouldNotCarryTenantAuthority()
    {
        YamlMappingNode root = LoadContract();
        YamlMappingNode operation = Operation(root, "/api/v1/commands", "post");

        Sequence(operation, "parameters").Children.OfType<YamlMappingNode>()
            .Select(ResolveParameterName)
            .ShouldNotContain(static name => TenantAuthorityPattern().IsMatch(name));

        YamlMappingNode requestSchema = Mapping(Mapping(Mapping(Mapping(operation, "requestBody"), "content"), "application/json"), "schema");
        string schemaName = requestSchema.Children[new YamlScalarNode("$ref")].ToString().Split('/').Last();
        AllSchemaPropertyNames(root, schemaName).ShouldNotContain(static name => TenantAuthorityPattern().IsMatch(name));
    }

    [Fact]
    public static void HexalithExtensionsShouldUseOnlyHexalithPrefix()
    {
        string[] extensionKeys = ExtensionKeyPattern()
            .Matches(File.ReadAllText(ContractPath))
            .Select(static match => match.Groups["key"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        extensionKeys.ShouldNotBeEmpty();
        extensionKeys.ShouldAllBe(static key => key.StartsWith("x-hexalith-", StringComparison.Ordinal));
    }

    [Fact]
    public static void ExamplesShouldConformToContractIdentifierAndProblemStatusShape()
    {
        YamlMappingNode examples = Mapping(Mapping(LoadContract(), "components"), "examples");

        foreach (YamlMappingNode example in examples.Children.Values.OfType<YamlMappingNode>())
        {
            YamlMappingNode value = Mapping(example, "value");
            AssertUlidPropertyIfPresent(value, "commandId");
            AssertUlidPropertyIfPresent(value, "correlationId");
            AssertUlidPropertyIfPresent(value, "taskId");

            if (value.Children.TryGetValue(new YamlScalarNode("status"), out YamlNode? statusNode))
            {
                int status = int.Parse(statusNode.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull(), System.Globalization.CultureInfo.InvariantCulture);
                status.ShouldBeOneOf(400, 401, 403, 409, 500, 503);
                Scalar(Mapping(value, "details"), "visibility").ShouldBe("metadata_only");
            }
        }
    }

    private static YamlMappingNode ProblemDetailsCodeSchema(YamlMappingNode root)
        => Mapping(Mapping(Mapping(Mapping(Mapping(root, "components"), "schemas"), "ProblemDetails"), "properties"), "code");

    private static YamlMappingNode LoadContract()
    {
        File.Exists(ContractPath).ShouldBeTrue("The OpenAPI Contract Spine must be checked in at the story-owned path.");
        return LoadMapping(File.ReadAllText(ContractPath));
    }

    private static YamlMappingNode LoadMapping(string yaml)
    {
        using StringReader reader = new(yaml);
        YamlStream stream = new();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlMappingNode Operation(YamlMappingNode root, string path, string method)
        => Mapping(Mapping(Mapping(root, "paths"), path), method);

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

    private static string[] RequiredKeys(YamlMappingNode node)
        => node.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value.ShouldNotBeNull()).ToArray();

    private static void AssertUlidPropertyIfPresent(YamlMappingNode node, string propertyName)
    {
        if (!node.Children.TryGetValue(new YamlScalarNode(propertyName), out YamlNode? value))
        {
            return;
        }

        UlidPattern().IsMatch(value.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull()).ShouldBeTrue(propertyName);
    }

    private static void ShouldContainAll(string[] actual, string[] expected)
    {
        foreach (string item in expected)
        {
            actual.ShouldContain(item);
        }
    }

    private static YamlNode ResolveLocalReference(YamlMappingNode root, string reference)
    {
        if (!reference.StartsWith("#/", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"'{reference}' must be a local reference.");
        }

        YamlNode current = root;
        foreach (string segment in reference[2..].Split('/'))
        {
            if (current is not YamlMappingNode mapping || !mapping.Children.TryGetValue(new YamlScalarNode(segment), out YamlNode? target))
            {
                throw new InvalidDataException($"Local reference '{reference}' does not resolve at '{segment}'.");
            }

            current = target;
        }

        return current;
    }

    private static T SchemaNode<T>(YamlNode node, string path)
        where T : YamlNode
        => node is T expected
            ? expected
            : throw new InvalidDataException($"Invalid schema for {path}: expected {typeof(T).Name}.");

    private static string SchemaScalar(YamlNode node, string path)
        => SchemaNode<YamlScalarNode>(node, path).Value
            ?? throw new InvalidDataException($"Invalid schema for {path}: expected a scalar value.");

    private static void ValidateExampleNode(YamlMappingNode root, YamlNode value, YamlNode schemaNode, string path)
    {
        if (schemaNode is YamlScalarNode { Value: "true" or "false" } literal &&
            (literal.Tag == "tag:yaml.org,2002:bool" || (literal.Tag.IsEmpty && literal.Style == ScalarStyle.Plain)))
        {
            literal.Value.ShouldBe("true", $"{path} must match the boolean schema");
            return;
        }

        if (schemaNode is not YamlMappingNode schema)
        {
            throw new InvalidDataException($"Invalid schema for {path}: must be a boolean or schema object.");
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? reference))
        {
            ValidateExampleNode(root, value, ResolveLocalReference(root, SchemaScalar(reference, path + ".$ref")), path);
            return;
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("allOf"), out YamlNode? allOf))
        {
            foreach (YamlNode branch in SchemaNode<YamlSequenceNode>(allOf, path + ".allOf").Children)
            {
                ValidateExampleNode(root, value, branch, path);
            }

            return;
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("oneOf"), out YamlNode? oneOf))
        {
            int matches = 0;
            foreach (YamlNode branch in SchemaNode<YamlSequenceNode>(oneOf, path + ".oneOf").Children)
            {
                try
                {
                    ValidateExampleNode(root, value, branch, path);
                    matches++;
                }
                catch (ShouldAssertException)
                {
                    // This example did not match the branch. Schema-definition errors must propagate.
                }
            }

            matches.ShouldBe(1, $"{path} must match exactly one oneOf branch");
        }

        if (!schema.Children.TryGetValue(new YamlScalarNode("type"), out YamlNode? typeNode))
        {
            return;
        }

        string type = SchemaScalar(typeNode, path + ".type");
        if (type == "object")
        {
            YamlMappingNode objectValue = value.ShouldBeOfType<YamlMappingNode>($"{path} must be an object");
            if (schema.Children.TryGetValue(new YamlScalarNode("required"), out YamlNode? required))
            {
                foreach (YamlNode member in SchemaNode<YamlSequenceNode>(required, path + ".required").Children)
                {
                    string name = SchemaScalar(member, path + ".required");
                    objectValue.Children.ContainsKey(new YamlScalarNode(name)).ShouldBeTrue($"{path}.{name}");
                }
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("properties"), out YamlNode? propertiesNode))
            {
                YamlMappingNode properties = SchemaNode<YamlMappingNode>(propertiesNode, path + ".properties");
                foreach ((YamlNode memberName, YamlNode memberValue) in objectValue.Children)
                {
                    string name = memberName.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull();
                    if (properties.Children.TryGetValue(new YamlScalarNode(name), out YamlNode? propertySchema))
                    {
                        ValidateExampleNode(root, memberValue, propertySchema, path + "." + name);
                    }
                    else if (schema.Children.TryGetValue(new YamlScalarNode("additionalProperties"), out YamlNode? additional))
                    {
                        SchemaScalar(additional, path + ".additionalProperties").ShouldNotBe("false", $"{path}.{name}");
                    }
                }
            }

            return;
        }

        if (type == "array")
        {
            YamlSequenceNode array = value.ShouldBeOfType<YamlSequenceNode>($"{path} must be an array");
            if (schema.Children.TryGetValue(new YamlScalarNode("minItems"), out YamlNode? minimumItems))
            {
                array.Children.Count.ShouldBeGreaterThanOrEqualTo(int.Parse(
                    SchemaScalar(minimumItems, path + ".minItems"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("maxItems"), out YamlNode? maximumItems))
            {
                array.Children.Count.ShouldBeLessThanOrEqualTo(int.Parse(
                    SchemaScalar(maximumItems, path + ".maxItems"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("items"), out YamlNode? items))
            {
                foreach (YamlNode item in array.Children)
                {
                    ValidateExampleNode(root, item, items, path + "[]");
                }
            }

            return;
        }

        string scalar = value.ShouldBeOfType<YamlScalarNode>($"{path} must be scalar").Value.ShouldNotBeNull();
        if (type == "boolean")
        {
            bool.TryParse(scalar, out _).ShouldBeTrue(path);
        }
        else if (type == "integer")
        {
            long.TryParse(scalar, out long number).ShouldBeTrue(path);
            if (schema.Children.TryGetValue(new YamlScalarNode("minimum"), out YamlNode? minimum))
            {
                number.ShouldBeGreaterThanOrEqualTo(long.Parse(
                    SchemaScalar(minimum, path + ".minimum"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("maximum"), out YamlNode? maximum))
            {
                number.ShouldBeLessThanOrEqualTo(long.Parse(
                    SchemaScalar(maximum, path + ".maximum"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }
        }
        else if (type == "string" && schema.Children.TryGetValue(new YamlScalarNode("format"), out YamlNode? format) &&
            SchemaScalar(format, path + ".format") == "date-time")
        {
            DateTimeOffset.TryParse(scalar, out DateTimeOffset timestamp).ShouldBeTrue(path);
            timestamp.Offset.ShouldBe(TimeSpan.Zero, path);
        }

        if (type == "string")
        {
            int length = scalar.EnumerateRunes().Count();
            if (schema.Children.TryGetValue(new YamlScalarNode("minLength"), out YamlNode? minimumLength))
            {
                length.ShouldBeGreaterThanOrEqualTo(int.Parse(
                    SchemaScalar(minimumLength, path + ".minLength"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("maxLength"), out YamlNode? maximumLength))
            {
                length.ShouldBeLessThanOrEqualTo(int.Parse(
                    SchemaScalar(maximumLength, path + ".maxLength"),
                    System.Globalization.CultureInfo.InvariantCulture), path);
            }
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("const"), out YamlNode? constant))
        {
            scalar.ShouldBe(SchemaScalar(constant, path + ".const"), path);
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("enum"), out YamlNode? enumNode))
        {
            SchemaNode<YamlSequenceNode>(enumNode, path + ".enum").Children
                .Select(item => SchemaScalar(item, path + ".enum")).ToArray().ShouldContain(scalar, path);
        }

        if (schema.Children.TryGetValue(new YamlScalarNode("pattern"), out YamlNode? pattern))
        {
            Regex.IsMatch(scalar, SchemaScalar(pattern, path + ".pattern")).ShouldBeTrue(path);
        }
    }

    private static string ResolveParameterName(YamlMappingNode parameter)
    {
        if (parameter.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode))
        {
            string reference = ((YamlScalarNode)referenceNode).Value.ShouldNotBeNull();
            parameter = ResolveLocalReference(LoadContract(), reference).ShouldBeOfType<YamlMappingNode>();
        }

        return Scalar(parameter, "name");
    }

    private static string[] AllSchemaPropertyNames(YamlMappingNode root, string schemaName)
    {
        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");
        YamlMappingNode schema = Mapping(schemas, schemaName);
        YamlMappingNode properties = Mapping(schema, "properties");
        return properties.Children.Keys.OfType<YamlScalarNode>().Select(static key => key.Value.ShouldNotBeNull()).ToArray();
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

    [GeneratedRegex(@"['""](?<ref>#/[^'""]+)['""]")]
    private static partial Regex LocalReferencePattern();

    [GeneratedRegex(@"^\s*(?<key>x-[A-Za-z0-9-]+):", RegexOptions.Multiline)]
    private static partial Regex ExtensionKeyPattern();

    [GeneratedRegex("tenant|organization|principal|user", RegexOptions.IgnoreCase)]
    private static partial Regex TenantAuthorityPattern();

    [GeneratedRegex("^[0-9A-HJKMNP-TV-Z]{26}$")]
    private static partial Regex UlidPattern();
}
