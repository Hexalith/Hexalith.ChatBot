using System.Security.Claims;

using Generated = Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Adapters.Folders;
using Hexalith.ChatBot.Server.Adapters.Mailbox;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;

using Shouldly;

using ContractApprovalDecisionKind = Hexalith.ChatBot.Contracts.Enums.ApprovalDecisionKind;
using ContractAssociationCorrectionKind = Hexalith.ChatBot.Contracts.Enums.AssociationCorrectionKind;
using ContractAssociationThresholdBand = Hexalith.ChatBot.Contracts.Enums.AssociationThresholdBand;
using ContractAttachmentStatus = Hexalith.ChatBot.Contracts.Enums.ProjectConversationAttachmentStatus;
using ContractLifecycleState = Hexalith.ChatBot.Contracts.Enums.LifecycleState;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;

/// <summary>
/// Story 2.10 containment tests verifying that all six downstream seams block or mark stale
/// while an association is in <see cref="ContractLifecycleState.Correcting"/> or
/// <see cref="ContractLifecycleState.CorrectionDelayed"/>.
/// </summary>
public sealed class AssociationCorrectionContainmentTests
{
    private const string Tenant = "tenant-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string PriorProject = "project-001";
    private const string TargetProject = "project-002";
    private const string UnrelatedProject = "project-999";
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ContractLifecycleState.Correcting)]
    [InlineData(ContractLifecycleState.CorrectionDelayed)]
    public async Task Seam1_ReadinessPolicyAndReadMapperBlockBothPriorAndTargetProjectsDuringActiveCorrection(
        ContractLifecycleState activeCorrectionState)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore store = new();
        await store.SaveAsync(ActiveCorrectionView(activeCorrectionState), token);

        ProjectionCorrectedContextReadinessPolicy policy = new(store);

        (await policy.EvaluateProjectAsync(Tenant, PriorProject, token)).IsUsable.ShouldBeFalse();
        (await policy.EvaluateProjectAsync(Tenant, TargetProject, token)).IsUsable.ShouldBeFalse();
        (await policy.EvaluateProjectAsync(Tenant, UnrelatedProject, token)).IsUsable.ShouldBeTrue();
        (await policy.EvaluateAssociationContextAsync(Tenant, AssociationId, token)).IsUsable.ShouldBeFalse();

        ProjectConversationItemView item = AttachmentItem(PriorProject, ContractLifecycleState.Associated);
        ProjectConversationPage page = new([item], null, false, 20, item, [item]);
        Hexalith.ChatBot.Contracts.Queries.ProjectConversationResponse response = ChatBotReadQueryResultMapper.BuildProjectConversationResponse(
            PriorProject,
            Tenant,
            page,
            null,
            CorrelationId,
            null,
            correctedContextBlocked: true);

        response.Items.ShouldHaveSingleItem().IsCorrectedContextStale.ShouldBe(true);
        response.Items[0].AttachmentFileId.ShouldBeNull();
        response.Items[0].AttachmentFolderId.ShouldBeNull();
        response.Items[0].AttachmentAiContextEligibility.ShouldBe("corrected-context-stale");
    }

    [Theory]
    [InlineData(ContractLifecycleState.Correcting)]
    [InlineData(ContractLifecycleState.CorrectionDelayed)]
    public async Task Seam2_AttachmentAuthorizationAndCaptureCoordinatorBlockBeforeContentOrFolderCalls(
        ContractLifecycleState activeCorrectionState)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(activeCorrectionState), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        // Authorization service blocks stale candidate directly.
        ProjectConversationAttachmentStorageCandidate staleCandidate = new(
            Tenant, PriorProject, AssociationId, IntakeId, "mailbox-001", "provider-msg-001", "provider-att-1", 1,
            "file.pdf", "application/pdf", 1024, ContractAttachmentStatus.Pending, null, null, "metadata_only",
            3, CorrelationId, RetryState: "corrected-context-stale");
        new ProjectionAttachmentAuthorizationService().Authorize(staleCandidate).State.ShouldNotBe(AttachmentAuthorizationState.Authorized);

        // Capture coordinator blocks before calling contentSource or folderStore.
        InMemoryProjectConversationProjectionStore projectStore = new();
        await projectStore.UpsertAsync(AttachmentItem(PriorProject, ContractLifecycleState.Associated) with
        {
            Kind = ProjectConversationItemKind.EmailDerived,
            ItemId = "item-email-001",
            ActorKind = ProjectConversationActorKind.Mailbox,
        }, token);
        await projectStore.UpsertAttachmentReferencesAsync(new ProjectConversationAttachmentSetView(
            Tenant,
            IntakeId,
            [
                new ProjectConversationAttachmentReferenceView(
                    Tenant,
                    IntakeId,
                    "provider-att-1",
                    1,
                    "file.pdf",
                    "application/pdf",
                    1024,
                    ContractAttachmentStatus.Captured,
                    ContractAttachmentStatus.Pending,
                    ContractAttachmentStatus.Pending,
                    null,
                    null,
                    "unique",
                    "ready",
                    "pending-scan",
                    [],
                    "wait",
                    "pending",
                    "metadata_only",
                    "collaboration_input",
                    2,
                    CorrelationId),
            ],
            2,
            CorrelationId), token);
        SpyMailboxAttachmentContentSource contentSource = new();
        SpyFolderStore folderStore = new();
        AttachmentCaptureCoordinator coordinator = new(
            projectStore,
            contentSource,
            folderStore,
            correctedContextReadiness: readiness);

        AttachmentCaptureCoordinatorResult result = await coordinator.CaptureAsync(
            new AttachmentCaptureCoordinatorRequest(Tenant, IntakeId, 3, CorrelationId),
            token);

        result.EvaluatedCount.ShouldBeGreaterThan(0);
        result.StoredCount.ShouldBe(0);
        contentSource.CallCount.ShouldBe(0);
        folderStore.CallCount.ShouldBe(0);
    }

    [Fact]
    public async Task Seam3_AiContextPackageAssemblerExcludesCorrectingItemsWithCorrectedContextStaleWhileRemainingPure()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        DefaultProjectAiContextPackageAssembler assembler = new();
        ProjectConversationItemView eligibleAttachment = AttachmentItem(PriorProject, ContractLifecycleState.Associated);
        ProjectConversationItemView correctingAttachment = AttachmentItem(PriorProject, ContractLifecycleState.Correcting) with
        {
            AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FZZ",
            ItemId = "item-att-correcting",
            SourceProviderAttachmentId = "provider-att-correcting",
        };

        // Per-item exclusion when item is in Correcting.
        ProjectAiContextPackage perItem = await assembler.AssembleAsync(
            new ProjectAiContextPackageAssemblyRequest(Tenant, PriorProject, [eligibleAttachment, correctingAttachment], CorrelationId),
            token);
        perItem.IncludedFiles.Count.ShouldBe(1);
        perItem.ExcludedFiles.ShouldHaveSingleItem().ReasonCode.ShouldBe("corrected-context-stale");

        // Project-wide block excludes all files and clears source evidence references.
        ProjectAiContextPackage projectBlocked = await assembler.AssembleAsync(
            new ProjectAiContextPackageAssemblyRequest(Tenant, PriorProject, [eligibleAttachment], CorrelationId, CorrectedContextBlocked: true),
            token);
        projectBlocked.IncludedFiles.ShouldBeEmpty();
        projectBlocked.ExcludedFiles.ShouldHaveSingleItem().ReasonCode.ShouldBe("corrected-context-stale");
        projectBlocked.SourceEvidenceReferences.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ContractLifecycleState.Correcting)]
    [InlineData(ContractLifecycleState.CorrectionDelayed)]
    public async Task Seam4_AiApprovalGateAuthorizationStageAndAggregateBlockAiDuringActiveCorrection(
        ContractLifecycleState activeCorrectionState)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(activeCorrectionState), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        // ParticipantAuthorizationStage denies AI proposals when project is under active correction.
        TrustedAuthorityClock clock = new() { UtcNow = Now };
        ParticipantAuthorizationStage stage = new(
            clock: clock,
            requestAuthorizer: RegressionAuthorityFixture.StageAuthorizer(clock),
            correctedContextReadiness: readiness);
        ProposeAIAction proposal = new(
            PriorProject, "task-intent-001", "graph-message-001", "party-001",
            "Project.AppendConversationMessage", "project-conversation", 2,
            ["evidence:001"], [$"project:{PriorProject}"], [], "policy-snap-001",
            CorrelationId, "transition-001", SourceConversationItemId: "item-001");
        ChatBotAuthorizationResult authDenied = await stage.AuthorizeAsync(
            Submission(HumanPrincipal(PriorProject), proposal),
            new ChatBotAuthenticatedActor("actor-alpha", HumanPrincipal(PriorProject)),
            new ChatBotTenantBinding(Tenant),
            token);
        authDenied.IsAllowed.ShouldBeFalse();
        authDenied.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        // AiActionApprovalGate blocks approval decisions when project context is correcting.
        AiActionApprovalGate gate = new(new AlwaysAllowAiPolicyEvaluator(), correctedContextReadiness: readiness);
        DecideAiActionApproval approvalDecision = new(
            PriorProject, "approval-001", "proposal-001", "graph-message-001", ContractApprovalDecisionKind.Approve,
            1, CorrelationId, "decision-001");
        ChatBotGatewayContext approvalContext = new(
            Submission(HumanPrincipal(PriorProject), approvalDecision),
            new ChatBotAuthenticatedActor("actor-alpha", HumanPrincipal(PriorProject)),
            new ChatBotTenantBinding(Tenant));
        ChatBotApprovalResult approvalResult = await gate.EvaluateAsync(approvalContext, token);
        approvalResult.Kind.ShouldBe(ChatBotApprovalResultKind.Blocked);
        approvalResult.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        // GovernedOperationAggregate refuses ProposeAIAction while in Correcting/CorrectionDelayed.
        GovernedOperationState state = StateInCorrection(activeCorrectionState);
        GovernedOperationAggregate.Handle(
            proposal,
            state,
            Envelope(nameof(ProposeAIAction))).IsRejection.ShouldBeTrue();
    }

    [Theory]
    [InlineData(ContractLifecycleState.Correcting)]
    [InlineData(ContractLifecycleState.CorrectionDelayed)]
    public async Task Seam5_TaskIntentAuthorizationAndAggregateBlockWithStaleCorrectedContext(
        ContractLifecycleState activeCorrectionState)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(activeCorrectionState), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        TrustedAuthorityClock clock = new() { UtcNow = Now };
        ParticipantAuthorizationStage stage = new(
            clock: clock,
            requestAuthorizer: RegressionAuthorityFixture.StageAuthorizer(clock),
            correctedContextReadiness: readiness);

        CaptureTaskIntent captureIntent = new(
            PriorProject, "msg-001", "party-001", "summary-fingerprint",
            ProjectConversationDetectedActionKind.RequestAction,
            [new TaskIntentSourceEvidenceOffset("msg-001", 0, 10, "excerpt")],
            "task-intent.kernel.v1", 0.9, Now, "metadata_only", "collaboration_input",
            1, CorrelationId, "policy-snap-001", true, "chatbot.task-intent.v1");
        ChatBotAuthorizationResult authDenied = await stage.AuthorizeAsync(
            Submission(HumanPrincipal(PriorProject), captureIntent),
            new ChatBotAuthenticatedActor("actor-alpha", HumanPrincipal(PriorProject)),
            new ChatBotTenantBinding(Tenant),
            token);
        authDenied.IsAllowed.ShouldBeFalse();
        authDenied.ReasonCode.ShouldBe(TaskIntentReasonCodes.StaleCorrectedContext);

        GovernedOperationState state = StateInCorrection(activeCorrectionState);
        GovernedOperationAggregate.Handle(
            captureIntent,
            state,
            Envelope(nameof(CaptureTaskIntent))).IsRejection.ShouldBeTrue();
    }

    [Theory]
    [InlineData(ContractLifecycleState.Correcting)]
    [InlineData(ContractLifecycleState.CorrectionDelayed)]
    public async Task Seam6_OutboundDraftAndSendAreBlockedAtAuthorizationAndAggregateDuringActiveCorrection(
        ContractLifecycleState activeCorrectionState)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(activeCorrectionState), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        TrustedAuthorityClock clock = new() { UtcNow = Now };
        ParticipantAuthorizationStage stage = new(
            clock: clock,
            requestAuthorizer: RegressionAuthorityFixture.StageAuthorizer(clock),
            correctedContextReadiness: readiness);

        CreateOutboundDraft draft = new(
            "draft-001", PriorProject, "requester-001", "actor-alpha", "conv-001", "msg-001", "item-001",
            ["recipient:party-001"], ["conversation:conv-001"], "policy-snap-001", CorrelationId,
            new OutboundDraftContent("Subject", "Body", "text/plain"));
        ChatBotAuthorizationResult draftDenied = await stage.AuthorizeAsync(
            Submission(HumanPrincipal(PriorProject), draft),
            new ChatBotAuthenticatedActor("actor-alpha", HumanPrincipal(PriorProject)),
            new ChatBotTenantBinding(Tenant),
            token);
        draftDenied.IsAllowed.ShouldBeFalse();
        draftDenied.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        GovernedOperationState state = StateInCorrection(activeCorrectionState);
        GovernedOperationAggregate.Handle(
            draft,
            state,
            Envelope(nameof(CreateOutboundDraft))).IsRejection.ShouldBeTrue();
    }

    [Theory]
    [InlineData("redacted", "redacted", "folder-001", "redacted")]
    [InlineData("metadata_only", "eligible", null, "unauthorized")]
    public async Task Seam3_RedactedAndUnauthorizedAttachmentsStayRedactedDuringActiveCorrection(
        string attachmentRedactionState,
        string attachmentEligibility,
        string? folderId,
        string expectedReason)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        DefaultProjectAiContextPackageAssembler assembler = new();
        ProjectConversationItemView restrictedAttachment = AttachmentItem(PriorProject, ContractLifecycleState.Correcting) with
        {
            AttachmentRedactionState = attachmentRedactionState,
            AttachmentAiContextEligibility = attachmentEligibility,
            AttachmentFolderId = folderId,
            IsCorrectedContextStale = true,
        };

        ProjectAiContextPackage package = await assembler.AssembleAsync(
            new ProjectAiContextPackageAssemblyRequest(
                Tenant,
                PriorProject,
                [restrictedAttachment],
                CorrelationId,
                CorrectedContextBlocked: true),
            token);

        package.IncludedFiles.ShouldBeEmpty();
        ProjectAiContextPackageExclusion exclusion = package.ExcludedFiles.ShouldHaveSingleItem();
        exclusion.ReasonCode.ShouldBe(expectedReason);
        exclusion.SourceEvidenceReference.ShouldBeNull();
        exclusion.ReferenceToken.ShouldStartWith("attachment:redacted:");
    }

    [Fact]
    public async Task Seam4_AiActionApprovalGateBlocksPascalCaseProjectIdAndRejectsDuplicateCaseDuringCorrecting()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(ContractLifecycleState.Correcting), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        AiActionApprovalGate gate = new(new AlwaysAllowAiPolicyEvaluator(), correctedContextReadiness: readiness);
        System.Text.Json.JsonElement pascalCaseCommand = System.Text.Json.JsonDocument
            .Parse($$"""{"ProjectId":"{{PriorProject}}","ProposalId":"prop-001","SourceMessageId":"msg-001"}""")
            .RootElement.Clone();
        ChatBotGatewayContext context = new(
            new ChatBotCommandSubmission(
                HumanPrincipal(PriorProject),
                new Generated.CommandSubmissionRequest
                {
                    CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FE1",
                    CommandType = nameof(ExecuteApprovedAIAction),
                    Command = pascalCaseCommand,
                    RequestSchemaVersion = Generated.CommandSubmissionRequestRequestSchemaVersion.V1,
                },
                CorrelationId,
                null,
                ChatBotSurfaceOrigin.Ui),
            new ChatBotAuthenticatedActor("actor-alpha", HumanPrincipal(PriorProject)),
            new ChatBotTenantBinding(Tenant));

        ChatBotApprovalResult blocked = await gate.EvaluateAsync(context, token);
        blocked.Kind.ShouldBe(ChatBotApprovalResultKind.Blocked);
        blocked.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        // Duplicate projectId/ProjectId keys must fail closed (cannot shadow).
        System.Text.Json.JsonElement duplicateKeys = System.Text.Json.JsonDocument
            .Parse($$"""{"projectId":"project-other","ProjectId":"{{PriorProject}}"}""")
            .RootElement.Clone();
        ChatBotGatewayContext duplicateContext = context with
        {
            Submission = context.Submission with
            {
                Request = new Generated.CommandSubmissionRequest
                {
                    CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FE2",
                    CommandType = nameof(ExecuteApprovedAIAction),
                    Command = duplicateKeys,
                    RequestSchemaVersion = Generated.CommandSubmissionRequestRequestSchemaVersion.V1,
                },
            },
        };
        ChatBotApprovalResult duplicateResult = await gate.EvaluateAsync(duplicateContext, token);
        duplicateResult.Kind.ShouldBe(ChatBotApprovalResultKind.Blocked);
        duplicateResult.ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
    }

    [Fact]
    public async Task Seam4And6_NonEffectfulApprovalDecisionsAllowedWhileApproveAndMalformedDecisionBlockedDuringCorrecting()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryAssociationProjectionStore associationStore = new();
        await associationStore.SaveAsync(ActiveCorrectionView(ContractLifecycleState.Correcting), token);
        ProjectionCorrectedContextReadinessPolicy readiness = new(associationStore);

        TrustedAuthorityClock clock = new() { UtcNow = Now };
        ParticipantAuthorizationStage stage = new(
            clock: clock,
            requestAuthorizer: RegressionAuthorityFixture.StageAuthorizer(clock),
            correctedContextReadiness: readiness);
        ClaimsPrincipal principal = HumanPrincipal(PriorProject);
        ChatBotAuthenticatedActor actor = new("actor-alpha", principal);
        ChatBotTenantBinding tenantBinding = new(Tenant);

        // AI approval: Approve is blocked, Reject / Cancel / RequestRevision are allowed.
        DecideAiActionApproval approveAi = new(PriorProject, "app-1", "prop-1", "msg-1", ContractApprovalDecisionKind.Approve, 1, CorrelationId, "dec-1");
        ChatBotAuthorizationResult approveAiDenied = await stage.AuthorizeAsync(Submission(principal, approveAi), actor, tenantBinding, token);
        approveAiDenied.IsAllowed.ShouldBeFalse();
        approveAiDenied.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        foreach (ContractApprovalDecisionKind nonEffectful in new[] { ContractApprovalDecisionKind.Reject, ContractApprovalDecisionKind.Cancel, ContractApprovalDecisionKind.RequestRevision })
        {
            DecideAiActionApproval aiDecision = approveAi with { Decision = nonEffectful };
            ChatBotAuthorizationResult aiAllowed = await stage.AuthorizeAsync(Submission(principal, aiDecision), actor, tenantBinding, token);
            aiAllowed.IsAllowed.ShouldBeTrue();
        }

        // Outbound approval: Approve is blocked, Reject is allowed, missing/malformed Decision fails closed.
        DecideOutboundApproval approveOutbound = new("app-2", "draft-1", PriorProject, ContractApprovalDecisionKind.Approve, "dec-2", 1, CorrelationId);
        ChatBotAuthorizationResult approveOutboundDenied = await stage.AuthorizeAsync(Submission(principal, approveOutbound), actor, tenantBinding, token);
        approveOutboundDenied.IsAllowed.ShouldBeFalse();
        approveOutboundDenied.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);

        DecideOutboundApproval rejectOutbound = approveOutbound with { Decision = ContractApprovalDecisionKind.Reject };
        ChatBotAuthorizationResult rejectOutboundAllowed = await stage.AuthorizeAsync(Submission(principal, rejectOutbound), actor, tenantBinding, token);
        rejectOutboundAllowed.IsAllowed.ShouldBeTrue();

        System.Text.Json.JsonElement missingDecision = System.Text.Json.JsonDocument
            .Parse($$"""{"projectId":"{{PriorProject}}","approvalId":"app-3"}""")
            .RootElement.Clone();
        ChatBotCommandSubmission malformedSubmission = new(
            principal,
            new Generated.CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FE3",
                CommandType = nameof(DecideAiActionApproval),
                Command = missingDecision,
                RequestSchemaVersion = Generated.CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            ChatBotSurfaceOrigin.Ui);
        ChatBotAuthorizationResult malformedDenied = await stage.AuthorizeAsync(malformedSubmission, actor, tenantBinding, token);
        malformedDenied.IsAllowed.ShouldBeFalse();
        malformedDenied.ReasonCode.ShouldBe(ChatBotRefusalReasonCodes.CorrectedContextInvalidated);
    }

    private static AssociationCandidateView ActiveCorrectionView(ContractLifecycleState state)
        => new(
            Tenant,
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            TargetProject,
            "Project Two",
            state,
            AssociationScoringOutcome.CandidatesGenerated,
            ContractAssociationThresholdBand.Ambiguous,
            0.76,
            [],
            [],
            EffectiveAssociationPolicy.DefaultM0.Thresholds.PolicyVersion,
            "chatbot.association-correction-command.v1",
            AssociationCandidateView.MailboxSourceProvenance,
            DeterministicAssociationScorer.CurrentKernelVersion,
            "metadata_only",
            "collaboration_input",
            3,
            CorrelationId,
            Now,
            Now,
            PriorProjectId: PriorProject,
            CorrectedProjectId: TargetProject,
            PredecessorAssociationId: AssociationId,
            SupersedesAssociationId: AssociationId,
            CorrectionId: $"{AssociationId}:correction:3",
            DownstreamImpactStatus: state == ContractLifecycleState.CorrectionDelayed ? "delayed" : "correcting",
            PropagationStatus: state == ContractLifecycleState.CorrectionDelayed ? "delayed" : "correcting",
            IsCorrectedContextStale: true);

    private static ProjectConversationItemView AttachmentItem(string projectId, ContractLifecycleState lifecycleState)
        => new(
            Tenant,
            projectId,
            "Project One",
            "item-att-eligible",
            IntakeId,
            ProjectConversationItemKind.Attachment,
            ProjectConversationActorKind.MailboxAttachment,
            "mailbox-intake",
            Now,
            lifecycleState,
            ContractAssociationThresholdBand.Auto,
            0.9,
            AssociationId,
            "mailbox-001",
            "provider-msg-001",
            "<msg-001@example.invalid>",
            "conv-001",
            "thread-001",
            Now,
            Now,
            Now,
            "UTC",
            "mailbox-001",
            AssociationCandidateView.MailboxSourceProvenance,
            "metadata_only",
            "collaboration_input",
            "chatbot.project-conversation.v1",
            2,
            CorrelationId,
            SourceProviderAttachmentId: "provider-att-1",
            AttachmentDisplayName: "file.pdf",
            AttachmentContentType: "application/pdf",
            AttachmentSizeInBytes: 1024,
            AttachmentCaptureStatus: ContractAttachmentStatus.Captured,
            AttachmentStorageStatus: ContractAttachmentStatus.Captured,
            AttachmentScanStatus: ContractAttachmentStatus.Captured,
            AttachmentFolderId: "folder-001",
            AttachmentFileId: "file-001",
            AttachmentAiContextEligibility: "eligible",
            AttachmentAllowedActions: ["add-to-ai-context"],
            AttachmentRedactionState: "metadata_only",
            PolicySnapshotVersion: EffectiveAssociationPolicy.DefaultM0.Thresholds.PolicyVersion,
            EvidenceReferenceSummary: ["evidence:001"]);

    private static GovernedOperationState StateInCorrection(ContractLifecycleState state)
    {
        GovernedOperationState opState = new();
        opState.Apply(new MailboxEmailAssociationCorrected(
            AssociationId, IntakeId, Tenant, "actor-alpha", "human", "mailbox-001", "conv-001", "thread-001",
            ContractAssociationCorrectionKind.ProjectReassignment, PriorProject, TargetProject, "Project Two",
            AssociationId, AssociationId, [PriorProject, TargetProject], [], [], 0.76,
            ContractAssociationThresholdBand.Ambiguous, [], "policy-v1", DeterministicAssociationScorer.CurrentKernelVersion,
            Now, Now, AssociationCandidateView.MailboxSourceProvenance, "metadata_only", "collaboration_input",
            3, "chatbot.association-correction-command.v1", CorrelationId, "ui", "rationale", "metadata_only",
            "policy-v1", "correcting")
        {
            CorrectionId = $"{AssociationId}:correction:3",
        });

        if (state == ContractLifecycleState.CorrectionDelayed)
        {
            opState.Apply(new MailboxAssociationCorrectionPropagationDelayed(
                AssociationId, IntakeId, Tenant, "mailbox-001", "conv-001", "thread-001",
                $"{AssociationId}:correction:3", "workflow-3", 3,
                PriorProject, TargetProject, Now.AddMinutes(11), "operations", "escalate", "timeout",
                "metadata_only", "collaboration_input", "v1", CorrelationId));
        }

        return opState;
    }

    private static ClaimsPrincipal HumanPrincipal(string projectId)
        => RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "actor-alpha"),
            new Claim("eventstore:tenant", Tenant),
            new Claim("eventstore:surface", "ui"),
            new Claim("requester_authority_class", "project-approver"),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, projectId),
        ], "test")), bindTenant: true);

    private static ChatBotCommandSubmission Submission(ClaimsPrincipal principal, object command)
        => new(
            principal,
            new Generated.CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FD1",
                CommandType = command.GetType().Name,
                Command = command,
                RequestSchemaVersion = Generated.CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            ChatBotSurfaceOrigin.Ui);

    private static CommandEnvelope Envelope(string commandType)
        => new("01ARZ3NDEKTSV4RRFFQ69G5FD2", Tenant, ChatBotEventStore.DomainName, AssociationId, commandType, [], CorrelationId, null, "actor-alpha", null);

    private sealed class SpyMailboxAttachmentContentSource : IMailboxAttachmentContentSource
    {
        public int CallCount { get; private set; }

        public ValueTask<MailboxAttachmentContentResult> FetchAttachmentContentAsync(
            MailboxAttachmentContentRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(MailboxAttachmentContentResult.Unavailable("should-not-be-called"));
        }
    }

    private sealed class SpyFolderStore : IFolderStore
    {
        public int CallCount { get; private set; }

        public ValueTask<MailboxAttachmentStorageResult> StoreMailboxAttachmentAsync(
            StoreMailboxAttachmentRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(MailboxAttachmentStorageResult.Failed(
                new AttachmentStorageFailure(
                    ContractAttachmentStatus.Unavailable,
                    "unavailable",
                    "should-not-be-called",
                    "unavailable",
                    "should_not_be_called")));
        }
    }

    private sealed class AlwaysAllowAiPolicyEvaluator : IAiActionPolicyEvaluator
    {
        public ValueTask<AiActionPolicyDecision> EvaluateAsync(AiActionPolicyEvaluationRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult(AiActionPolicyDecision.Allowed(
                new TenantAiPolicySnapshot(Tenant, 1, "policy-snap-001", true, "active", [], true, true)));
    }
}
