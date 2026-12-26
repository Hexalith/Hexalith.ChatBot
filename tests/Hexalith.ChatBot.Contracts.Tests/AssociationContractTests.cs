using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.ChatBot.Contracts.Tests;

public static class AssociationContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string ContractPath = Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml");

    [Fact]
    public static void UnsetRetentionKeepsHistoricalEvidenceDigestInput()
    {
        var reference = new AssociationEvidenceReference("source", "fingerprint", "conversation-thread-identifier",
            "conversation-thread-identifier", "token", "available", "metadata_only", "fresh", 0.6);
        var (source, fingerprint, kind, signal, token, visibility, redaction, freshness, contribution) = reference;
        (source, fingerprint, kind, signal, token, visibility, redaction, freshness, contribution)
            .ShouldBe(("source", "fingerprint", "conversation-thread-identifier", "conversation-thread-identifier",
                "token", "available", "metadata_only", "fresh", (double?)0.6));
        var historical = new
        {
            reference.EvidenceReference, reference.EvidenceFingerprint, reference.EvidenceKind, reference.SignalClass,
            reference.MatchedValueDisplayToken, reference.VisibilityState, reference.RedactionState, reference.FreshnessState,
            reference.ConfidenceContribution,
        };
        JsonSerializer.SerializeToUtf8Bytes(reference).ShouldBe(JsonSerializer.SerializeToUtf8Bytes(historical));
        JsonSerializer.Deserialize<AssociationEvidenceReference>(JsonSerializer.Serialize(historical)).ShouldBe(reference);
        JsonSerializer.SerializeToElement(reference with { RetentionClass = "collaboration_input" }, JsonSerializerOptions.Web)
            .GetProperty("retentionClass").GetString().ShouldBe("collaboration_input");
    }

    [Fact]
    public static void AssociationWorkflowIdShouldBeUlidOnly()
    {
        AssociationWorkflowId.TryParse("01ARZ3NDEKTSV4RRFFQ69G5FAV", out AssociationWorkflowId id).ShouldBeTrue();
        id.Value.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAV");
        AssociationWorkflowId.TryParse(Guid.NewGuid().ToString(), out _).ShouldBeFalse();
    }

    [Fact]
    public static void AssociationResultShouldSerializeCamelCaseWithoutRawPii()
    {
        AssociationScoringResult result = new(
            0.9,
            AssociationThresholdBand.Auto,
            AssociationScoringOutcome.AutoAssociated,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            "controlled-mailbox-001",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "conversation-001",
            "thread-001",
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-scoring-result.v1");

        string json = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"confidenceScore\"");
        json.ShouldContain("\"kernelVersion\"");
        json.ShouldNotContain("ConfidenceScore", Case.Sensitive);
        json.ShouldNotContain("sender@example.test", Case.Insensitive);
        json.ShouldNotContain("Project Alpha", Case.Sensitive);
    }

    [Fact]
    public static void AssociationRoutingStatusShouldExposeNeedsReviewContractSafely()
    {
        AssociationRoutingStatus status = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            LifecycleState.NeedsReview,
            AssociationScoringOutcome.FailedClosed,
            AssociationThresholdBand.FailClosed,
            0.0,
            [AssociationReasonCode.ScorerError],
            [],
            [],
            "association-thresholds.m0.default.v1",
            [],
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            [ChatBotDisabledActionReasons.AwaitingOtherActor],
            [ChatBotMessageCodes.AssociationScorerFailedClosed]);

        string json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"lifecycleState\"");
        json.ShouldContain("\"NeedsReview\"");
        json.ShouldContain("\"outcome\":\"failed-closed\"");
        json.ShouldContain("\"thresholdBand\":\"fail-closed\"");
        json.ShouldContain("\"reasonCodes\":[\"scorer-error\"]");
        json.ShouldContain("\"candidates\":[]");
        json.ShouldContain("\"reasonCodes\"");
        json.ShouldNotContain("FailedClosed", Case.Sensitive);
        json.ShouldNotContain("FailClosed", Case.Sensitive);
        json.ShouldNotContain("ScorerError", Case.Sensitive);
        json.ShouldNotContain("sender@example.test", Case.Insensitive);
        json.ShouldNotContain("raw-body", Case.Insensitive);
        json.ShouldNotContain("Project Alpha", Case.Sensitive);
    }

    [Fact]
    public static void AssociationRoutingStatusShouldExposeCorrectionPropagationContractSafely()
    {
        AssociationRoutingStatus status = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            LifecycleState.Correcting,
            AssociationScoringOutcome.CandidatesGenerated,
            AssociationThresholdBand.Ambiguous,
            0.72,
            [AssociationReasonCode.MultipleAuthorizedCandidates],
            [],
            [],
            "association-thresholds.m0.default.v1",
            [],
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            3,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            ["corrected-context-stale"],
            [ChatBotMessageCodes.AssociationCorrectionPropagationPending, ChatBotMessageCodes.AssociationAiContextBlocked],
            CorrectedProjectId: "project-002",
            PriorProjectId: "project-001",
            PredecessorAssociationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            CorrectionKind: AssociationCorrectionKind.ProjectReassignment,
            DownstreamImpactStatus: "correcting",
            PropagationStatus: "correcting",
            PropagationProgressNumerator: 2,
            PropagationProgressDenominator: 4,
            PropagationEstimatedCompletionAtUtc: new DateTimeOffset(2026, 5, 31, 9, 40, 0, TimeSpan.Zero),
            IsCorrectedContextStale: true,
            ResponsibleOwnerRole: "project-owner",
            SafeNextAction: "wait-for-propagation",
            WorkflowInstanceId: "workflow-correction-001",
            RequiredStoreKeys: ["association-routing", "evidence-snapshot", "operational-status", "ai-context-readiness"],
            CompletedStoreKeys: ["association-routing", "evidence-snapshot"],
            FailedStoreKeys: []);

        string json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"lifecycleState\":\"Correcting\"");
        json.ShouldNotContain("\"correctionProgress\"");
        json.ShouldNotContain("\"correctionHistory\"");
        json.ShouldContain("\"correctionKind\":\"project-reassignment\"");
        json.ShouldContain("\"downstreamImpactStatus\":\"correcting\"");
        json.ShouldContain("\"propagationStatus\":\"correcting\"");
        json.ShouldContain("\"propagationProgressNumerator\":2");
        json.ShouldContain("\"propagationProgressDenominator\":4");
        json.ShouldContain("\"isCorrectedContextStale\":true");
        json.ShouldContain("\"responsibleOwnerRole\":\"project-owner\"");
        json.ShouldContain("\"safeNextAction\":\"wait-for-propagation\"");
        json.ShouldContain("\"workflowInstanceId\":\"workflow-correction-001\"");
        json.ShouldContain("\"requiredStoreKeys\":[\"association-routing\",\"evidence-snapshot\",\"operational-status\",\"ai-context-readiness\"]");
        json.ShouldContain("\"completedStoreKeys\":[\"association-routing\",\"evidence-snapshot\"]");
        json.ShouldContain("association_correction_propagation_pending");
        json.ShouldContain("association_ai_context_blocked");
        json.ShouldNotContain("restricted@example.com", Case.Insensitive);
        json.ShouldNotContain("raw provider payload", Case.Insensitive);
        json.ShouldNotContain("Secret Project", Case.Sensitive);
        json.ShouldNotContain("raw exception", Case.Insensitive);

        DateTimeOffset start = status.DetectedAt;
        AssociationCorrectionHistoryEntry prior = new(
            status.AssociationId, $"{status.AssociationId}:correction:3", "project-000", "project-001",
            "01ARZ3NDEKTSV4RRFFQ69G5FB1", "01ARZ3NDEKTSV4RRFFQ69G5FB2", start.AddMinutes(10),
            new(3, start,
                [new(new string('e', 64), "folder-record", "Folders", 12, "repair", "success",
                    [new(5, start, start.AddMinutes(1), 12, 13, "success")])], [], start.AddMinutes(2)));
        var later = status with { SourceVersion = 7, CorrectionHistory = [prior] };
        JsonElement routing = JsonSerializer.SerializeToElement(later, JsonSerializerOptions.Web);
        JsonElement history = routing.GetProperty("correctionHistory");
        history.GetArrayLength().ShouldBe(1);
        JsonElement.DeepEquals(history[0], JsonSerializer.SerializeToElement(prior, JsonSerializerOptions.Web)).ShouldBeTrue();
    }

    [Fact]
    public static void CorrectionProgressShouldExposeOnlyAuthorizedMetadataInTheRoutingContract()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode routing = Mapping(schemas, nameof(AssociationRoutingStatus));
        Sequence(routing, "required").Children.Select(node => node.ToString()).ShouldNotContain("correctionProgress");
        Mapping(Mapping(routing, "properties"), "correctionProgress")["$ref"].ToString()
            .ShouldBe("#/components/schemas/AssociationCorrectionProgress");
        Sequence(routing, "required").Children.Select(node => node.ToString()).ShouldNotContain("correctionHistory");
        YamlMappingNode history = Mapping(Mapping(routing, "properties"), "correctionHistory");
        history["type"].ToString().ShouldBe("array");
        Mapping(history, "items")["$ref"].ToString().ShouldBe("#/components/schemas/AssociationCorrectionHistoryEntry");

        CheckSchema<AssociationCorrectionHistoryEntry>(["associationId", "correctionId", "priorProjectId", "correctedProjectId",
            "operationId", "correlationId", "estimatedCompletionAtUtc", "progress"]);
        CheckSchema<AssociationCorrectionProgress>(["sourceVersion", "startedAtUtc", "items", "incidents"], ["completedAtUtc"]);
        CheckSchema<AssociationCorrectionItem>(["itemId", "kind", "owner", "sourceVersion", "requiredOutcome", "state", "attempts"]);
        CheckSchema<AssociationCorrectionAttempt>(["revision", "startedAtUtc", "completedAtUtc", "oldSourceVersion", "newSourceVersion", "outcome"]);
        CheckSchema<AssociationCorrectionIncident>(["incidentId", "severity", "revision", "delayedAtUtc", "responsibleOwnerRole", "safeNextAction"]);

        void CheckSchema<T>(string[] required, string[]? optional = null)
        {
            YamlMappingNode schema = Mapping(schemas, typeof(T).Name);
            schema["additionalProperties"].ToString().ShouldBe("false");
            string[] fields = [.. required, .. optional ?? []];
            Sequence(schema, "required").Children.Select(node => node.ToString()).ShouldBe(required, ignoreOrder: true);
            Mapping(schema, "properties").Children.Keys.Select(node => node.ToString()).ShouldBe(fields, ignoreOrder: true);
            typeof(T).GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ShouldBe(fields, ignoreOrder: true);
        }
    }

    [Fact]
    public static void AssociationRoutingStatusShouldUseEnumMemberWireTokensInNestedCollections()
    {
        AssociationRoutingStatus status = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "conversation-001",
            null,
            LifecycleState.NeedsReview,
            AssociationScoringOutcome.CandidatesGenerated,
            AssociationThresholdBand.Ambiguous,
            0.75,
            [AssociationReasonCode.MultipleAuthorizedCandidates],
            [
                new AssociationCandidate(
                    "project-001",
                    null,
                    0.75,
                    1,
                    [AssociationReasonCode.ConversationThreadMatched],
                    [new AssociationEvidenceReference("mailbox:thread", "hash-thread", "conversation-thread-identifier")],
                    [
                        new AssociationConfidenceInput(
                            AssociationSignalClass.ConversationThreadIdentifier,
                            AssociationReasonCode.ConversationThreadMatched,
                            0.75,
                            "mailbox:thread",
                            "hash-thread"),
                    ],
                    false),
            ],
            [
                new AssociationExclusion(
                    "suppressed",
                    AssociationExclusionState.TenantMismatch,
                    AssociationReasonCode.UnauthorizedCandidateSuppressed,
                    "mailbox:hidden",
                    "hash-hidden"),
            ],
            "association-thresholds.m0.default.v1",
            [],
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            [ChatBotDisabledActionReasons.AwaitingOtherActor],
            [ChatBotMessageCodes.AssociationAmbiguousRouted]);

        string json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"outcome\":\"candidates-generated\"");
        json.ShouldContain("\"thresholdBand\":\"ambiguous\"");
        json.ShouldContain("\"multiple-authorized-candidates\"");
        json.ShouldContain("\"conversation-thread-identifier\"");
        json.ShouldContain("\"conversation-thread-matched\"");
        json.ShouldContain("\"tenant-mismatch\"");
        json.ShouldContain("\"unauthorized-candidate-suppressed\"");
        json.ShouldNotContain("CandidatesGenerated", Case.Sensitive);
        json.ShouldNotContain("ConversationThreadIdentifier", Case.Sensitive);
        json.ShouldNotContain("TenantMismatch", Case.Sensitive);
    }

    [Fact]
    public static void AssociationRoutingStatusShouldExposeWhyPanelMetadataWithoutRawEvidenceFields()
    {
        AssociationRoutingStatus status = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            LifecycleState.Associated,
            AssociationScoringOutcome.AutoAssociated,
            AssociationThresholdBand.Auto,
            0.91,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            [],
            [],
            "association-thresholds.m0.default.v1",
            [
                new AssociationEvidenceReference(
                    "mailbox:project-id",
                    "hash-project",
                    "project-identifier",
                    "explicit-project-identifier",
                    "mailbox:metadata",
                    "available",
                    "metadata_only",
                    "fresh",
                    0.42),
            ],
            "association-deterministic.kernel.m0.v1",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
            "m365-mailbox-intake",
            "metadata_only",
            "collaboration_input",
            "chatbot.association-routing-status.v1",
            7,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            [],
            [ChatBotMessageCodes.AssociationAmbiguousRouted],
            DecidedAt: new DateTimeOffset(2026, 6, 1, 0, 1, 0, TimeSpan.Zero),
            DecisionActorId: "actor-safe",
            DecisionActorType: "human",
            SupersededByAssociationId: "01ARZ3NDEKTSV4RRFFQ69G5FBC",
            SupersedingCorrectionId: "correction-002",
            SupersedingCorrectionLink: "association:01ARZ3NDEKTSV4RRFFQ69G5FBC",
            CorrectionPanelAvailable: true);

        string json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"matchedValueDisplayToken\":\"mailbox:metadata\"");
        json.ShouldContain("\"confidenceContribution\":0.42");
        json.ShouldContain("\"decisionActorId\":\"actor-safe\"");
        json.ShouldContain("\"supersedingCorrectionId\":\"correction-002\"");
        json.ShouldContain("\"correctionPanelAvailable\":true");
        json.ShouldNotContain("\"decisionNote\":", Case.Sensitive);
        json.ShouldNotContain("\"correctionRationale\":", Case.Sensitive);
        json.ShouldNotContain("sourceContext", Case.Sensitive);
        json.ShouldNotContain("providerPayload", Case.Sensitive);
        json.ShouldNotContain("policyBody", Case.Sensitive);
        json.ShouldNotContain("auditEnvelope", Case.Sensitive);
        json.ShouldNotContain("raw-body", Case.Insensitive);
        json.ShouldNotContain("/home/", Case.Insensitive);
    }

    [Fact]
    public static void AssociationReasonCodesShouldHaveStableWireTokens()
    {
        WireValue(AssociationReasonCode.ExplicitProjectIdentifierMatched).ShouldBe("explicit-project-identifier-matched");
        WireValue(AssociationReasonCode.UnauthorizedCandidateSuppressed).ShouldBe("unauthorized-candidate-suppressed");
        WireValue(AssociationReasonCode.AuthenticityStrictReview).ShouldBe("authenticity-strict-review");
        WireValue(AssociationReasonCode.AuthenticityParanoidFailClosed).ShouldBe("authenticity-paranoid-fail-closed");
        WireValue(AssociationThresholdBand.FailClosed).ShouldBe("fail-closed");
        WireValue(AssociationDecisionKind.NeedsReview).ShouldBe("needs-review");
    }

    [Fact]
    public static void AssociationDecisionCommandsShouldSerializeCamelCaseWithoutEnvelopeAuthority()
    {
        AssociateEmailToProject command = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "project-001",
            AssociationDecisionKind.Associate,
            "Reviewed against safe evidence.",
            "hash-project",
            3,
            "chatbot.association-decision-command.v1");

        string json = JsonSerializer.Serialize(command, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"associationId\"");
        json.ShouldContain("\"decisionKind\":\"associate\"");
        json.ShouldContain("\"candidateEvidenceFingerprint\"");
        json.ShouldNotContain("\"AssociationId\"", Case.Sensitive);
        json.ShouldNotContain("tenant", Case.Insensitive);
        json.ShouldNotContain("actor", Case.Insensitive);
        json.ShouldNotContain("surfaceOrigin", Case.Sensitive);
        json.ShouldNotContain("sender@example.test", Case.Insensitive);
    }

    [Fact]
    public static void AssociationCorrectionCommandShouldSerializeMetadataOnlyWithoutEnvelopeAuthority()
    {
        CorrectEmailProjectAssociation command = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "project-001",
            "project-002",
            AssociationCorrectionKind.ProjectReassignment,
            "Wrong project selected from safe metadata.",
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "hash-project-002",
            2,
            "chatbot.association-correction-command.v1");

        string json = JsonSerializer.Serialize(command, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldContain("\"associationId\"");
        json.ShouldContain("\"priorProjectId\":\"project-001\"");
        json.ShouldContain("\"targetProjectId\":\"project-002\"");
        json.ShouldContain("\"correctionKind\":\"project-reassignment\"");
        json.ShouldContain("\"predecessorAssociationId\"");
        json.ShouldContain("\"candidateEvidenceFingerprint\"");
        json.ShouldNotContain("\"AssociationId\"", Case.Sensitive);
        json.ShouldNotContain("tenant", Case.Insensitive);
        json.ShouldNotContain("actor", Case.Insensitive);
        json.ShouldNotContain("surfaceOrigin", Case.Sensitive);
        json.ShouldNotContain("sender@example.test", Case.Insensitive);
        json.ShouldNotContain("raw-body", Case.Insensitive);
    }

    /// <summary>Independent SHA-256 and Crockford Base32 vectors for the published round algorithm.</summary>
    [Theory]
    [InlineData(0, "6Z1PMGEPB0D0GDP8389V6QYDTX")]
    [InlineData(3, "7FZZYHG250VEE92F97014DMBTD")]
    public static void DecisionSlotMatchesPublishedExamples(long revision, string slot)
    {
        AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", revision).ShouldBe(slot);
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        Mapping(schemas, "AssociationDecisionSlotId")["description"].ToString().ShouldContain(slot);
    }

    /// <summary>Decision, disposition and annotation commands carry explicit revision and slot bindings.</summary>
    [Theory]
    [InlineData(nameof(AssociateEmailToProject), "projectId,decisionKind", "associate")]
    [InlineData(nameof(RejectEmailProjectAssociation), "reason,decisionKind", "reject")]
    [InlineData(nameof(DeferEmailProjectAssociation), "reason,ownerId,revisitAt,decisionKind", "defer")]
    [InlineData(nameof(MarkEmailAssociationNeedsReview), "decisionKind", "needs-review")]
    [InlineData(nameof(ResumeEmailAssociationReview), "", null)]
    [InlineData(nameof(SkipEmailAssociation), "reason,evidenceReference", null)]
    [InlineData(nameof(AddWorkflowResolutionAnnotation), "envelopeId,noteReference", null)]
    public static void DecisionInputsRequireRoundAndDispositionFields(string operation, string disposition, string? kind)
    {
        ArgumentNullException.ThrowIfNull(disposition);
        const string association = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string intake = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string version = "chatbot.association-decision-command.v1";
        long revision = operation is nameof(MarkEmailAssociationNeedsReview) or nameof(SkipEmailAssociation) ? 0 : 3;
        string slot = AssociationDecisionSlot.ForRound(association, revision);
        IChatBotCommand command = operation switch
        {
            nameof(AssociateEmailToProject) => new AssociateEmailToProject(association, intake, "project", AssociationDecisionKind.Associate,
                "note", "hash", 3, version) { DecisionSlotId = slot, ExpectedRevision = revision },
            nameof(RejectEmailProjectAssociation) => new RejectEmailProjectAssociation(association, intake, AssociationDecisionKind.Reject,
                "note", "hash", 3, version) { DecisionSlotId = slot, ExpectedRevision = revision, Reason = "other" },
            nameof(DeferEmailProjectAssociation) => new DeferEmailProjectAssociation(association, intake, AssociationDecisionKind.Defer,
                "note", "hash", 3, version) { DecisionSlotId = slot, ExpectedRevision = revision, Reason = "other", OwnerId = "reviewer", RevisitAt = DateTimeOffset.MaxValue },
            nameof(MarkEmailAssociationNeedsReview) => new MarkEmailAssociationNeedsReview(association, intake, AssociationDecisionKind.NeedsReview,
                null, "hash", 3, version) { DecisionSlotId = slot, ExpectedRevision = revision },
            nameof(ResumeEmailAssociationReview) => new ResumeEmailAssociationReview(association, intake, "hash", 3, version, slot, revision),
            nameof(SkipEmailAssociation) => new SkipEmailAssociation(association, intake, "hash", 3, version, slot, revision, "duplicate", "proof"),
            nameof(AddWorkflowResolutionAnnotation) => new AddWorkflowResolutionAnnotation(association, intake, "01ARZ3NDEKTSV4RRFFQ69G5FAW", "note", slot, revision, version),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode schema = Mapping(schemas, operation);
        schema["additionalProperties"].ToString().ShouldBe("false");
        YamlMappingNode properties = Mapping(schema, "properties");
        Mapping(properties, "decisionSlotId")["$ref"].ToString().ShouldBe("#/components/schemas/AssociationDecisionSlotId");
        string[] required = Sequence(schema, "required").Children.Select(node => node.ToString()).ToArray();
        string[] evidence = command is AddWorkflowResolutionAnnotation ? [] : ["candidateEvidenceFingerprint", "sourceVersion"];
        string[] expected = ["associationId", "intakeId", "schemaVersion", "decisionSlotId", "expectedRevision",
            .. evidence, .. disposition.Split(',', StringSplitOptions.RemoveEmptyEntries)];
        required.ShouldBe(expected, ignoreOrder: true);

        JsonElement payload = JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web);
        string[] wireFields = payload.EnumerateObject().Select(field => field.Name).ToArray();
        string[] schemaFields = properties.Children.Keys.Select(node => node.ToString()).ToArray();
        string[] clrFields = command.GetType().GetProperties().Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name)).ToArray();
        string[] optional = kind is "associate" or "reject" or "defer" ? ["decisionNote"] : [];
        string[] permitted = [.. expected, .. optional];
        schemaFields.ShouldBe(permitted, ignoreOrder: true);
        wireFields.ShouldBe(permitted, ignoreOrder: true);
        clrFields.ShouldBe(command is MarkEmailAssociationNeedsReview ? [.. permitted, "decisionNote"] : permitted, ignoreOrder: true);
        if (kind is not null)
        {
            Sequence(Mapping(properties, "decisionKind"), "enum").Children.ShouldHaveSingleItem().ToString().ShouldBe(kind);
            payload.GetProperty("decisionKind").GetString().ShouldBe(kind);
        }
    }

    [Fact]
    public static void OpenApiShouldDeclareAssociationRequiredFieldsAndEnums()
    {
        YamlMappingNode schemas = Mapping(Mapping(LoadContract(), "components"), "schemas");
        YamlMappingNode command = Mapping(schemas, nameof(ScoreMailboxMessageAssociation));
        YamlMappingNode decisionCommand = Mapping(schemas, nameof(AssociateEmailToProject));
        YamlMappingNode correctionCommand = Mapping(schemas, nameof(CorrectEmailProjectAssociation));

        Sequence(command, "required").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "associationId",
                    "intakeId",
                    "sourceMailboxId",
                    "sourceConversationId",
                    "deterministicSignals",
                    "thresholdPolicy",
                    "candidates",
                    "exclusions",
                    "result",
                    "scoringKernelVersion",
                ],
                ignoreOrder: false);

        Sequence(Mapping(schemas, nameof(AssociationThresholdBand)), "enum").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["auto", "ambiguous", "fail-closed"], ignoreOrder: false);
        Sequence(Mapping(schemas, nameof(AssociationSignalClass)), "enum").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "explicit-project-identifier",
                    "mailbox-routing-rule",
                    "conversation-thread-identifier",
                    "human-selection",
                    "correction",
                ],
                ignoreOrder: false);
        Sequence(Mapping(schemas, nameof(AssociationReasonCode)), "enum").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("authorization-evidence-unavailable");

        YamlMappingNode routingStatus = Mapping(schemas, nameof(AssociationRoutingStatus));
        YamlMappingNode routingProperties = Mapping(routingStatus, "properties");
        Mapping(routingProperties, "currentProjectId")["type"].ToString().ShouldBe("string");
        Mapping(Mapping(routingProperties, "correctionTargetProjectIds"), "items")["type"].ToString().ShouldBe("string");
        Mapping(routingProperties, "correctionTargetProjectIds")["uniqueItems"].ToString().ShouldBe("true");
        foreach (var (schema, field) in new[]
        {
            (routingStatus, "routingReason"),
            (Mapping(schemas, nameof(RejectEmailProjectAssociation)), "reason"),
            (Mapping(schemas, nameof(DeferEmailProjectAssociation)), "reason"),
        })
        {
            Mapping(Mapping(schema, "properties"), field)["maxLength"].ToString().ShouldBe("200");
        }
        Sequence(routingStatus, "required").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("lifecycleState");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("evidenceRefs");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("externalSender");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("strictnessPolicy");
        Mapping(command, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("authenticity");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldNotContain("decisionNote");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldNotContain("correctionRationale");
        Mapping(routingStatus, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("decisionActorId");
        Sequence(decisionCommand, "required").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("candidateEvidenceFingerprint");
        Sequence(correctionCommand, "required").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldContain("priorProjectId");
        Mapping(decisionCommand, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldNotContain("tenantId");
        Sequence(Mapping(schemas, nameof(AssociationDecisionKind)), "enum").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["associate", "reject", "defer", "needs-review", "resume", "skip"], ignoreOrder: false);
        Sequence(correctionCommand, "required").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(
                [
                    "associationId",
                    "intakeId",
                    "priorProjectId",
                    "targetProjectId",
                    "correctionKind",
                    "predecessorAssociationId",
                    "candidateEvidenceFingerprint",
                    "sourceVersion",
                    "decisionSlotId",
                    "expectedRevision",
                    "schemaVersion",
                ],
                ignoreOrder: false);
        Mapping(correctionCommand, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldNotContain("tenantId");
        Mapping(correctionCommand, "properties").Children.Keys.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldNotContain("actorId");
        Sequence(Mapping(schemas, nameof(AssociationCorrectionKind)), "enum").Children.OfType<YamlScalarNode>()
            .Select(static node => node.Value.ShouldNotBeNull())
            .ShouldBe(["project-reassignment"], ignoreOrder: false);
    }

    [Fact]
    public static void LearnedSignalProvenanceShouldOmitNullCalibrationRunReferenceAndRoundTripNonNull()
    {
        DateTimeOffset recorded = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        AssociationLearnedSignalProvenance uncalibrated = new(
            "association-learned.dataset.m1.v1",
            "01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3",
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "policy-m1-v1",
            "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB1",
            "conversation-thread-correction",
            "thread-001",
            "bounded-m1-candidate",
            0.15,
            0.0,
            null,
            "metadata_only",
            AssociationReasonCode.CorrectionLearnedSignalUncalibrated,
            recorded,
            recorded.AddDays(30));

        string nullJson = JsonSerializer.Serialize(uncalibrated, JsonSerializerOptions.Web);
        nullJson.ShouldNotContain("calibrationRunReference", Case.Insensitive);
        nullJson.ShouldContain("\"reasonCode\":\"correction-learned-signal-uncalibrated\"");

        AssociationLearnedSignalProvenance calibrated = uncalibrated with
        {
            AppliedContribution = 0.15,
            CalibrationRunReference = "eval-run-m1-2026-06",
            ReasonCode = AssociationReasonCode.CorrectionLearnedSignalApplied,
        };
        string calibratedJson = JsonSerializer.Serialize(calibrated, JsonSerializerOptions.Web);
        calibratedJson.ShouldContain("\"calibrationRunReference\":\"eval-run-m1-2026-06\"");
        calibratedJson.ShouldContain("\"reasonCode\":\"correction-learned-signal-applied\"");
    }

    [Fact]
    public static void Story213RecoveryCommandsAndStatusContractShouldSerializeCamelCaseAndMatchOpenApi()
    {
        RetryMailboxIntake retry = new(
            "01ARZ3NDEKTSV4RRFFQ69G5F01",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "controlled-mailbox-001",
            "graph-msg-001",
            ChatBotMessageCodes.GraphThrottled,
            1,
            "retry-profile.v1");
        string retryJson = JsonSerializer.Serialize(retry, JsonSerializerOptions.Web);
        retryJson.ShouldContain("\"retryIntakeId\":\"01ARZ3NDEKTSV4RRFFQ69G5F01\"");
        retryJson.ShouldContain("\"sourceIntakeId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAY\"");
        retryJson.ShouldContain("\"retryProfileVersion\":\"retry-profile.v1\"");

        ReprocessEmailAssociation reprocess = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5F99",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            new string('a', 64),
            1,
            "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", 0),
            1,
            "policy-updated",
            "01ARZ3NDEKTSV4RRFFQ69G5F88");
        string reprocessJson = JsonSerializer.Serialize(reprocess, JsonSerializerOptions.Web);
        reprocessJson.ShouldContain("\"predecessorAssociationId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAV\"");
        reprocessJson.ShouldContain("\"successorAssociationId\":\"01ARZ3NDEKTSV4RRFFQ69G5F99\"");
        reprocessJson.ShouldContain("\"predecessorDecisionEnvelopeId\":\"01ARZ3NDEKTSV4RRFFQ69G5F88\"");

        MarkEmailAssociationFailed failed = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            new string('a', 64),
            1,
            "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", 0),
            0,
            ChatBotMessageCodes.AssociationScorerUnavailable,
            4,
            "retry-profile.v1");
        string failedJson = JsonSerializer.Serialize(failed, JsonSerializerOptions.Web);
        failedJson.ShouldContain("\"failureReasonCode\":\"association_scorer_unavailable\"");
        failedJson.ShouldContain("\"attemptCount\":4");

        YamlMappingNode contract = LoadContract();
        YamlMappingNode schemas = Mapping(Mapping(contract, "components"), "schemas");
        Mapping(schemas, "RetryMailboxIntake").ShouldNotBeNull();
        Mapping(schemas, "ReprocessEmailAssociation").ShouldNotBeNull();
        Mapping(schemas, "MarkEmailAssociationFailed").ShouldNotBeNull();
        Mapping(schemas, "RecoveryFailureClassificationState").ShouldNotBeNull();
        Mapping(schemas, "OperationalStatusIndicator").ShouldNotBeNull();
    }

    private static string WireValue<T>(T enumValue)
        where T : struct, Enum
    {
        MemberInfo member = typeof(T).GetMember(enumValue.ToString()).Single();
        string? wireValue = member.GetCustomAttribute<EnumMemberAttribute>()?.Value;
        wireValue.ShouldNotBeNull();
        return wireValue;
    }

    private static YamlMappingNode LoadContract()
    {
        using StringReader reader = new(File.ReadAllText(ContractPath));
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

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
    }
}
