using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.EventStore.Contracts.Commands;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Stages;

/// <summary>Checks canonical targets against real dispatcher submissions and post-effect continuation.</summary>
public sealed partial class AcceptedCommandDispatcherTests
{
    private static readonly string[] UnsupportedSdkCommands =
    [
        nameof(AssignTenantAdminRole), nameof(CaptureTaskIntent), nameof(ExecuteAdminQueueOperation),
        nameof(MarkTaskIntentDisposition), nameof(RecordMailboxProviderConnection), nameof(RequestComplianceEscalation),
        nameof(RequestComplianceInvestigation), nameof(SubmitAiActorRateLimit), nameof(SubmitCommandCapabilityRateLimit),
        nameof(SubmitConsentLawfulBasisRecord), nameof(SubmitDataClassInventoryChange), nameof(SubmitDeletionErasureRequest),
        nameof(SubmitEscalationPolicyChange), nameof(SubmitMailboxConfigurationChange), nameof(SubmitMailboxSourceRateLimit),
        nameof(SubmitOutboundChannelRateLimit), nameof(SubmitRetentionConfigurationChange), nameof(SubmitServiceClientRateLimit),
        nameof(SubmitTenantExportRequest),
    ];

    /// <summary>Includes every supported operation and each explicit state-owner override.</summary>
    public static IEnumerable<object[]> CanonicalTargets()
    {
        foreach (ChatBotAuthorityRequirement row in new ChatBotAuthorityCatalog().Requirements.Where(static row => !row.IsQuery && typeof(IChatBotCommand).Assembly.GetType($"Hexalith.ChatBot.Contracts.Commands.{row.Operation}") is not null))
        {
            if (UnsupportedSdkCommands.Contains(row.Operation, StringComparer.Ordinal)) { continue; }
            yield return [row.Operation, false];
            if (row.Operation is nameof(ProposeAIAction) or nameof(ExecuteLowRiskAIAssistance) or nameof(DecideAiActionApproval)
                or nameof(ExecuteApprovedAIAction) or nameof(MarkAiActionProposalInvalidatedByCorrection))
            {
                yield return [row.Operation, true];
            }
        }
    }

    /// <summary>Pins every operation intentionally unsupported by unmarked SDK admission.</summary>
    [Fact]
    public void UnmarkedSdkUnsupportedCommandsAreAnExplicitClosedList()
    {
        string[] unsupported = new ChatBotAuthorityCatalog().Requirements.Where(static row => !row.IsQuery && typeof(IChatBotCommand).Assembly.GetType($"Hexalith.ChatBot.Contracts.Commands.{row.Operation}") is not null)
            .Where(static row => !ChatBotCanonicalDispatchTarget.IsSupported(row.Operation)).Select(static row => row.Operation).Order(StringComparer.Ordinal).ToArray();
        unsupported.ShouldBe(UnsupportedSdkCommands.Order(StringComparer.Ordinal).ToArray());
        foreach (string operation in UnsupportedSdkCommands)
        {
            ChatBotCanonicalDispatchTarget.TryResolve(operation, GenericTargetPayload(), out _).ShouldBeFalse();
        }
    }

    /// <summary>Each canonical target equals the actual SDK aggregate after plan enrichment.</summary>
    [Theory]
    [MemberData(nameof(CanonicalTargets))]
    public async Task CanonicalTargetEqualsEveryActualSdkAggregate(string operation, bool stateOwnerOverride)
    {
        JsonElement payload = TargetPayload(operation);
        if (stateOwnerOverride)
        {
            Dictionary<string, JsonElement> fields = payload.EnumerateObject().ToDictionary(static field => field.Name, static field => field.Value.Clone(), StringComparer.OrdinalIgnoreCase);
            fields["StateOwnerAggregateId"] = JsonSerializer.SerializeToElement("conversation-owner-target");
            payload = JsonSerializer.SerializeToElement(fields);
        }
        ChatBotCanonicalDispatchTarget.TryResolve(operation, payload, out string? canonical).ShouldBeTrue(operation);
        ChatBotGatewayContext context = operation switch
        {
            nameof(CreateOutboundDraft) => OutboundDraftContext(OutboundDraft("draft-target")),
            nameof(ExecuteApprovedOutboundDraft) => OutboundSendContext(OutboundSend("send-target")),
            _ => Context(payload, commandType: operation),
        };
        context.SetRiskClassification(ChatBotRiskClassification.Classified(LowRiskClassification()));
        context.SetApprovalResult(ChatBotApprovalResult.AllowedLowRiskExecution("policy-snap-001", "low-risk-execute-allowed"));
        RecordingEventStoreGatewayClient sdk = new();
        AcceptedCommandDispatcher dispatcher = new(sdk, new NoOpParticipantResolutionOrchestrator(), new NoOpAssociationScoringOrchestrator(), new FixedClock(),
            conversationWriter: new RecordingConversationWriter(), outboundMailboxSender: new SpyOutboundMailboxSender());
        if (operation is nameof(ScoreMailboxMessageAssociation) or nameof(ReprocessEmailAssociation) ||
            Hexalith.ChatBot.Server.Association.AssociationDecisionInput.Supports(operation))
        {
            // The no-op scorer has no verified source. It must bind the canonical target but never submit.
            await Should.ThrowAsync<AssociationCommitRefusedException>(() => dispatcher.DispatchAsync(context, TestContext.Current.CancellationToken).AsTask());
            context.PreparedAggregateId.ShouldBe(canonical);
            sdk.Submitted.ShouldBeEmpty();
            return;
        }
        ChatBotDispatchResult result = await dispatcher.DispatchAsync(context, TestContext.Current.CancellationToken);
        SubmitCommandRequest submitted = sdk.Submitted.ShouldHaveSingleItem();
        submitted.CommandType.ShouldBe(operation);
        submitted.AggregateId.ShouldBe(canonical);
        result.ResourceId.ShouldBe(canonical);
        if (stateOwnerOverride) { canonical.ShouldBe("conversation-owner-target"); }
    }

    /// <summary>Expiry after an external effect does not prevent its receipt or workflow startup.</summary>
    [Theory]
    [InlineData("sdk-correction")]
    [InlineData("conversation-writer")]
    public async Task AuthorityLapseAfterIrreversibleEffectStillCompletesSubmissionAndWorkflow(string effect)
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock) { Transform = evidence => evidence with { ExpiresAt = clock.UtcNow.AddSeconds(1) } };
        string operation = effect switch
        {
            "sdk-correction" => nameof(CorrectEmailProjectAssociation),
            _ => nameof(ExecuteApprovedAIAction),
        };
        JsonElement payload = TargetPayload(operation);
        var reviewer = TrustedAuthorityFixture.Principal();
        ((System.Security.Claims.ClaimsIdentity)reviewer.Identity!).AddClaim(new("eventstore:surface", "ui"));
        ChatBotRequestContext bound = new("actor-alpha", "tenant-alpha", "human", null, ChatBotSurfaceOrigin.Ui, reviewer);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotAuthorityDecision decision = await authorizer.AuthorizeAsync(bound, operation, false, payload, TestContext.Current.CancellationToken);
        decision.IsAllowed.ShouldBeTrue();
        ChatBotGatewayContext context = Context(payload, commandType: operation) with { Actor = new(bound.SubjectId, decision.Principal!, bound.ActorClass, bound.ServiceClientId, bound) };
        AssociationCorrectionTestFixture? correctionFixture = effect == "sdk-correction"
            ? new AssociationCorrectionTestFixture(
                clock,
                "tenant-alpha",
                "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                "project-001",
                "project-002",
                "hash-project-002",
                currentSourceVersion: 2,
                authorizer: authorizer)
            : null;
        if (correctionFixture is not null)
        {
            context.SetAdmissionEnvelope(AssociationCorrectionTestFixture.PreCommitEnvelope(context, clock.UtcNow));
        }

        RecordingEventStoreGatewayClient sdk = new() { OnSubmission = effect.StartsWith("sdk-", StringComparison.Ordinal) ? () => clock.UtcNow += TimeSpan.FromSeconds(2) : null };
        RecordingConversationWriter writer = new() { OnPrepared = effect == "conversation-writer" ? () => clock.UtcNow += TimeSpan.FromSeconds(2) : null };
        RecordingCorrectionPropagationCoordinator correction = new();
        AcceptedCommandDispatcher dispatcher = new(sdk, new NoOpParticipantResolutionOrchestrator(), new NoOpAssociationScoringOrchestrator(), clock,
            correctionPropagation: correction, conversationWriter: writer,
            authorizer: correctionFixture?.Authorizer,
            associationPolicy: correctionFixture?.AssociationPolicy,
            associationSource: correctionFixture?.AssociationSource,
            directory: new ActiveProjectDirectory(),
            correctionInventory: new TestCorrectionImpactInventory(),
            admissionEvidence: correctionFixture?.AdmissionEvidence);
        await dispatcher.DispatchAsync(context, TestContext.Current.CancellationToken);
        decision.Principal!.IsCurrent(clock.UtcNow).ShouldBeFalse();
        context.ExternalEffectAttempted.ShouldBeTrue();
        context.SdkSubmissionAccepted.ShouldBeTrue();
        sdk.Submitted.ShouldHaveSingleItem();
        if (effect == "sdk-correction") { correction.Requests.ShouldHaveSingleItem(); }
        if (effect == "conversation-writer") { writer.PrepareCount.ShouldBe(1); }
    }

    private static JsonElement TargetPayload(string operation) => operation switch
    {
        nameof(RecordGovernedNote) => WireCommand(NoteId),
        nameof(GrantChatBotAuthority) => JsonSerializer.SerializeToElement(new GrantChatBotAuthority(
            ChatBotAuthorityGrantKey.For("tenant-alpha", "actor-alpha", NoteId, nameof(RecordGovernedNote),
                "operation", "human", ChatBotSurfaceOrigin.Ui), "grant-001", "actor-alpha", NoteId, nameof(RecordGovernedNote),
            "operation", "human", ChatBotSurfaceOrigin.Ui, new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))),
        nameof(RevokeChatBotAuthority) => JsonSerializer.SerializeToElement(new RevokeChatBotAuthority(
            ChatBotAuthorityGrantKey.For("tenant-alpha", "actor-alpha", NoteId, nameof(RecordGovernedNote),
                "operation", "human", ChatBotSurfaceOrigin.Ui), "grant-001")),
        nameof(CaptureMailboxMessageIntake) => JsonSerializer.SerializeToElement(MailboxIntake()),
        nameof(RetryMailboxIntake) => JsonSerializer.SerializeToElement(new RetryMailboxIntake(
            "01ARZ3NDEKTSV4RRFFQ69G5F01", "01ARZ3NDEKTSV4RRFFQ69G5FAY", "mailbox-001", "provider-msg-001",
            Contracts.Messages.ChatBotMessageCodes.GraphThrottled, 0, Contracts.Recovery.RetryProfileCatalog.VersionV1), JsonSerializerOptions.Web),
        nameof(ReprocessEmailAssociation) => JsonSerializer.SerializeToElement(new ReprocessEmailAssociation(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", "01ARZ3NDEKTSV4RRFFQ69G5F99", "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            new string('a', 64), 1, "chatbot.association-decision-command.v1",
            AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAV", 0), 1, "policy-updated",
            "01ARZ3NDEKTSV4RRFFQ69G5F88"), JsonSerializerOptions.Web),
        nameof(ResolveMailboxMessageParticipants) => WireParticipantResolutionCommand(),
        nameof(MarkParticipantResolutionDisposition) => JsonSerializer.SerializeToElement(new MarkParticipantResolutionDisposition(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", "01ARZ3NDEKTSV4RRFFQ69G5FAY", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "participant-slot", 1, Hexalith.ChatBot.Contracts.Enums.ParticipantResolutionStatus.Quarantined,
            Hexalith.ChatBot.Contracts.Enums.ParticipantResolutionBlockedReason.AmbiguousMatch)),
        nameof(ResumeParticipantResolutionReview) => JsonSerializer.SerializeToElement(new ResumeParticipantResolutionReview(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", "01ARZ3NDEKTSV4RRFFQ69G5FAY", "mailbox-001", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "participant-slot", "01ARZ3NDEKTSV4RRFFQ69G5FAZ", 2)),
        nameof(ScoreMailboxMessageAssociation) => WireAssociationScoringCommand(),
        nameof(AssociateEmailToProject) or nameof(RejectEmailProjectAssociation) or nameof(DeferEmailProjectAssociation) or nameof(MarkEmailAssociationNeedsReview)
            or nameof(MarkEmailAssociationFailed) or nameof(ResumeEmailAssociationReview) or nameof(SkipEmailAssociation) or nameof(AddWorkflowResolutionAnnotation) => WireAssociationDecisionCommand(operation),
        nameof(CorrectEmailProjectAssociation) => WireAssociationCorrectionCommand(),
        nameof(RequestFailedWorkflowRetry) => WireWorkflowRetryCommand(),
        nameof(ExecuteLowRiskAIAssistance) => WireLowRiskExecutionCommand(),
        nameof(ExecuteApprovedAIAction) => WireApprovedAiExecutionCommand(),
        nameof(MarkAiActionProposalInvalidatedByCorrection) => WireProposalInvalidationCommand(),
        nameof(SubmitNotificationRoutingChange) => JsonSerializer.SerializeToElement(NotificationRoutingChange()),
        nameof(CreateOutboundDraft) => JsonSerializer.SerializeToElement(OutboundDraft("draft-target")),
        nameof(RequestOutboundSendApproval) => JsonSerializer.SerializeToElement(OutboundApprovalRequest("approval-target")),
        nameof(DecideOutboundApproval) => JsonSerializer.SerializeToElement(OutboundApprovalDecision("decision-target")),
        nameof(ExecuteApprovedOutboundDraft) => JsonSerializer.SerializeToElement(OutboundSend("send-target")),
        _ => GenericTargetPayload(),
    };

    private static JsonElement GenericTargetPayload() => JsonSerializer.SerializeToElement(new
    {
        ProjectId = "project-001", PolicyId = "policy-target", PolicyVersion = "v1", PolicyChangeId = "policy-change-target",
        DisableChangeId = "disable-target", QuarantineChangeId = "quarantine-target", MailboxSourceRef = "mailbox-target",
        ServiceClientRef = "client-target", AiActorRef = "ai-target", CommandCapabilityRef = "command-target", OutboundChannelRef = "channel-target",
        RequesterRef = "requester", ApproverRef = "approver", RequesterId = "requester", MessageId = "message-target", TextFingerprint = "safe-fingerprint", TextLength = 1,
        CorrelationId, TaskIntentId = "task-intent", SourceMessageId = "source-message", ProposalId = "proposal", ApprovalId = "approval",
        DecisionId = "decision", ExpectedApprovalSourceVersion = 1, RationaleRedactionState = "metadata_only", SchemaVersion = "v1",
        ConversationId = "conversation-target", ResponseId = "response", GenerationId = "generation", CancellationId = "cancellation",
        ChangeSet = new TenantPolicyChangeSet([new TenantPolicyValue(TenantPolicyKnobIds.MailboxRoutingRules, StringListValue: [])]),
    });
}
