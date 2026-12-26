using System.Threading.Channels;

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Contracts.Identities;

using Microsoft.Playwright;

using Shouldly;

using ChatBotSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;
using Commands = Hexalith.ChatBot.Contracts.Commands;
using Generated = Hexalith.ChatBot.Client.Generated;
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

#pragma warning disable CA2007 // Playwright/xUnit browser assertions stay on the xUnit synchronization context.

/// <summary>
/// Live Kestrel + Chromium + axe-core acceptance suite for duplicate delivery suppression, retry admission
/// conflicts, retry exhaustion, and append-only terminal reprocessing across the real Blazor UI surfaces.
/// </summary>
public sealed class DuplicateRetryFailureStatesE2ETests
{
    private const string OriginalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string RetryOperationId = "01ARZ3NDEKTSV4RRFFQ69G5F91";
    private const string TerminalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string SuccessorOperationId = "01ARZ3NDEKTSV4RRFFQ69G5F77";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string ReservedSuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5F99";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5F88";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ProjectAlpha = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
    private const string CaptureFingerprint = "d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5";
    private const string ConfirmSubmitSelector = "[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button";

    /// <summary>
    /// Verifies duplicate mailbox delivery suppression metadata renders accurately on both the read-only
    /// governed operation detail surface and the project conversation failure-state item without exposing
    /// restricted content or permitting mutations.
    /// </summary>
    [Fact]
    public async Task DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts()
    {
        int submissions = 0;
        DateTimeOffset observedAt = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) => Task.FromResult(new Generated.OperationStatus
            {
                OperationId = id,
                CommandId = id,
                CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Proposed,
                ExecutionState = Generated.CommandExecutionState.Committed,
                ProjectionState = Generated.CommandProjectionState.Projected,
                CanonicalRevision = 1,
                Origin = Generated.SurfaceOrigin.Worker,
                ReasonCode = Generated.ChatBotMessageCode.Duplicate_suppressed,
                OperationClass = "message-intake",
                RetryCount = 0,
                MaxAttempts = 5,
                RetryEligible = false,
                DuplicateSafetyNote = "duplicate-provider-message-suppressed",
                OriginalOperationId = OriginalOperationId,
                DuplicateAttemptCount = 2,
                OwnerRole = "mailbox-operator",
                CompletionStatus = Generated.OperationCompletionStatus.Completed,
                AuditStatus = Generated.OperationAuditStatus.Reconciling,
                SafeNextActions = [Generated.ChatBotMessageNextAction.None],
                PriorOutcome = new Generated.PriorCommandOutcome
                {
                    OperationId = OriginalOperationId,
                    CommandId = OriginalOperationId,
                    CorrelationId = CorrelationId,
                    LifecycleState = LifecycleState.Associated,
                    ReasonCode = Generated.ChatBotMessageCode.Duplicate_suppressed,
                    RetryEligible = false,
                },
                AcceptedAt = observedAt,
                LastUpdatedAt = observedAt.AddSeconds(5),
            }),
            ConfigureConversationItems = items =>
            {
                items.Insert(0, new Generated.ProjectConversationItem
                {
                    ItemId = "item:duplicate-suppressed-001",
                    Kind = Generated.ProjectConversationItemKind.FailureState,
                    ActorKind = Generated.ProjectConversationActorKind.SystemStatus,
                    ActorLabel = "mailbox-intake-worker",
                    OccurredAt = observedAt,
                    LifecycleState = LifecycleState.Associated,
                    AssociationId = AssociationId,
                    SourceMailboxId = "mailbox-controlled-01",
                    SourceConversationId = "conversation-01",
                    SourceVersion = 2,
                    CorrelationId = CorrelationId,
                    FailureStateKind = Generated.FailureStateKind.DuplicateSuppressed,
                    FailureStatus = Generated.FailureStatus.Resolved,
                    MessageCatalogCode = Generated.ChatBotMessageCode.Duplicate_suppressed,
                    MessageCatalogVersion = Generated.ProjectConversationItemMessageCatalogVersion.Chatbot_messageCatalog_v1,
                    MessageDetailVisibility = Generated.ProjectConversationItemMessageDetailVisibility.Metadata_only,
                    FailureCategory = "idempotency",
                    FailureScope = "message-intake",
                    FailureReasonCode = "duplicate_suppressed",
                    BlockedReason = Generated.ProjectConversationItemBlockedReason.StateNotPermitted,
                    Retryable = false,
                    RetryCount = 0,
                    MaxRetryCount = 5,
                    OperationId = OriginalOperationId,
                    DuplicateSafetyState = "duplicate-safe",
                    DuplicateSuppressionId = "dup-suppression-001",
                    AuditStatus = "AuditReconciling",
                    SafeNextAction = "none",
                    ClientAction = "none",
                });
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submissions),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await CreateEnglishPageAsync(context, fixture.BaseUri);

        // 1. Governed operation detail renders duplicate suppression and original operation identity read-only.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/governed-operations/{OriginalOperationId}");
        ILocator detail = page.Locator("section[aria-labelledby='operation-detail-title']");
        await Assertions.Expect(detail).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(detail).ToContainTextAsync(OriginalOperationId);
        await Assertions.Expect(detail).ToContainTextAsync("duplicate_suppressed");
        await Assertions.Expect(detail).ToContainTextAsync("mailbox-operator");
        (await page.EvaluateAsync<int>("() => document.querySelectorAll('.operation-detail input, .operation-detail button').length")).ShouldBe(0);
        Volatile.Read(ref submissions).ShouldBe(0);
        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "DuplicateMailboxDelivery operation detail");

        // 2. Project conversation failure-state item renders duplicate safety metadata without mutations.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/projects/project-alpha/conversation");
        ILocator failureCard = page.Locator("article[data-chatbot-conversation-item-id='item:duplicate-suppressed-001']");
        await Assertions.Expect(failureCard).ToBeVisibleAsync();
        await Assertions.Expect(failureCard).ToContainTextAsync("duplicate-suppressed");
        await Assertions.Expect(failureCard).ToContainTextAsync("duplicate_suppressed");
        await Assertions.Expect(failureCard).ToContainTextAsync("duplicate-safe");
        await Assertions.Expect(failureCard).ToContainTextAsync("dup-suppression-001");
        await Assertions.Expect(failureCard).ToContainTextAsync(OriginalOperationId);
        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "DuplicateMailboxDelivery conversation item");
    }

    /// <summary>
    /// Verifies retry admission metadata and conflicting duplicate retry rejection on the live UI surfaces,
    /// including conflict-banner handling and automatic authoritative refresh on <c>idempotency_conflict_retry</c>.
    /// </summary>
    [Fact]
    public async Task RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate()
    {
        int readCount = 0;
        int submitCount = 0;
        DateTimeOffset observedAt = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) => Task.FromResult(new Generated.OperationStatus
            {
                OperationId = id,
                CommandId = id,
                CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Failed,
                ExecutionState = Generated.CommandExecutionState.Rejected,
                ProjectionState = Generated.CommandProjectionState.Projected,
                CanonicalRevision = 2,
                Origin = Generated.SurfaceOrigin.Ui,
                ReasonCode = Generated.ChatBotMessageCode.Idempotency_conflict_retry,
                OperationClass = "retry",
                RetryCount = 1,
                MaxAttempts = 5,
                RetryEligible = false,
                OwnerRole = "operations-reviewer",
                CompletionStatus = Generated.OperationCompletionStatus.Failed,
                AuditStatus = Generated.OperationAuditStatus.Committed,
                SafeNextActions = [Generated.ChatBotMessageNextAction.None],
                PriorOutcome = new Generated.PriorCommandOutcome
                {
                    OperationId = RetryOperationId,
                    CommandId = RetryOperationId,
                    CorrelationId = CorrelationId,
                    LifecycleState = LifecycleState.Proposed,
                    ReasonCode = Generated.ChatBotMessageCode.Dependency_degraded,
                    RetryEligible = true,
                },
                AcceptedAt = observedAt,
                LastUpdatedAt = observedAt.AddSeconds(10),
            }),
            ConfigureConversationItems = items =>
            {
                items.Insert(0, new Generated.ProjectConversationItem
                {
                    ItemId = "item:retry-accepted-001",
                    Kind = Generated.ProjectConversationItemKind.FailureState,
                    ActorKind = Generated.ProjectConversationActorKind.SystemStatus,
                    ActorLabel = "retry-coordinator",
                    OccurredAt = observedAt,
                    LifecycleState = LifecycleState.Failed,
                    AssociationId = AssociationId,
                    SourceMailboxId = "mailbox-controlled-01",
                    SourceConversationId = "conversation-01",
                    SourceVersion = 2,
                    CorrelationId = CorrelationId,
                    FailureStateKind = Generated.FailureStateKind.RetryAccepted,
                    FailureStatus = Generated.FailureStatus.Retryable,
                    MessageCatalogCode = Generated.ChatBotMessageCode.Dependency_degraded,
                    MessageCatalogVersion = Generated.ProjectConversationItemMessageCatalogVersion.Chatbot_messageCatalog_v1,
                    MessageDetailVisibility = Generated.ProjectConversationItemMessageDetailVisibility.Metadata_only,
                    FailureCategory = "transient",
                    FailureScope = "retry",
                    FailureReasonCode = "dependency_degraded",
                    BlockedReason = Generated.ProjectConversationItemBlockedReason.DependencyDegraded,
                    Retryable = true,
                    RetryCount = 1,
                    MaxRetryCount = 5,
                    RetryOperationId = RetryOperationId,
                    AuditStatus = "committed",
                    SafeNextAction = "retry-later",
                    ClientAction = "retry-later",
                });
            },
            ConfigureAssociationRead = status =>
            {
                Interlocked.Increment(ref readCount);
                bool conflicted = Volatile.Read(ref submitCount) > 0;
                status.AssociationId = AssociationId;
                status.IntakeId = IntakeId;
                status.CorrelationId = CorrelationId;
                status.LifecycleState = conflicted ? LifecycleState.Associated : LifecycleState.NeedsReview;
                status.SourceVersion = conflicted ? 2 : 1;
                status.CurrentProjectId = conflicted ? ProjectAlpha : null;
                status.DecisionEvidenceFingerprint = CaptureFingerprint;
                status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
                {
                    State = Generated.MailboxAssociationContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = CorrelationId,
                    NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
                };
                Generated.AssociationEvidenceReference evidence = new()
                {
                    EvidenceReference = "mailbox:intake:subject",
                    EvidenceFingerprint = CaptureFingerprint,
                    EvidenceKind = "ExplicitProjectIdentifier",
                    VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
                    RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
                    FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
                    ObservedAt = observedAt,
                };
                status.Candidates =
                [
                    new Generated.AssociationCandidate
                    {
                        ProjectId = ProjectAlpha,
                        DisplayName = "Project Alpha",
                        ConfidenceScore = 0.85,
                        Rank = 1,
                        ReasonCodes = [Generated.AssociationReasonCode.ExplicitProjectIdentifierMatched],
                        EvidenceRefs = [evidence],
                        ConfidenceInputs = [],
                        RequiredEvidenceComplete = true,
                    },
                ];
                status.EvidenceRefs = [evidence];
            },
            SubmissionObserved = (_, _, _) => Interlocked.Increment(ref submitCount),
            SubmitOverride = (_, _, _) => Task.FromException<Generated.CommandSubmissionResponse>(
                new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                    "retry conflict",
                    409,
                    "raw provider payload",
                    new Dictionary<string, IEnumerable<string>>(),
                    new Generated.ProblemDetails
                    {
                        Code = "idempotency_conflict_retry",
                        Message = "conflicting retry payload",
                        Retryable = false,
                        ClientAction = Generated.ProblemDetailsClientAction.None,
                    },
                    null)),
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await CreateEnglishPageAsync(context, fixture.BaseUri);

        // 1. Governed operation detail shows conflicting retry rejection and original accepted retry reference.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/governed-operations/{RetryOperationId}");
        ILocator detail = page.Locator("section[aria-labelledby='operation-detail-title']");
        await Assertions.Expect(detail).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(detail).ToContainTextAsync("idempotency_conflict_retry");
        await Assertions.Expect(detail).ToContainTextAsync(RetryOperationId);
        await Assertions.Expect(detail).ToContainTextAsync("operations-reviewer");
        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "RetryAdmission operation detail");

        // 2. Project conversation failure item displays accepted retry metadata.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/projects/project-alpha/conversation");
        ILocator retryCard = page.Locator("article[data-chatbot-conversation-item-id='item:retry-accepted-001']");
        await Assertions.Expect(retryCard).ToBeVisibleAsync();
        await Assertions.Expect(retryCard).ToContainTextAsync("retry-accepted");
        await Assertions.Expect(retryCard).ToContainTextAsync(RetryOperationId);
        await AssertZeroAxeViolationsAsync(page, "RetryAdmission conversation item");

        // 3. Conflicting submission on S2 shows the conflict banner and offers an authoritative refresh.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/association-review/{AssociationId}");
        await page.Locator("#association-candidate-radio-0").ClickAsync();
        await page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button").ClickAsync();
        await page.Locator(ConfirmSubmitSelector).ClickAsync();

        await Assertions.Expect(page.Locator("#association-review-conflict")).ToBeVisibleAsync();
        Volatile.Read(ref submitCount).ShouldBe(1);
        await page.Locator("#association-refresh").ClickAsync();
        await Assertions.Expect(page.Locator("#association-review-refreshed")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Associated");
        Volatile.Read(ref readCount).ShouldBeGreaterThanOrEqualTo(2);
        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "RetryAdmission conflict refresh");
    }

    /// <summary>
    /// Verifies retry exhaustion preserves append-only terminal <c>Failed</c> state while permitting creation of
    /// a linked successor workflow via <see cref="Commands.ReprocessEmailAssociation"/> with
    /// <see cref="ChatBotSurfaceOrigin.Ui"/>.
    /// </summary>
    [Fact]
    public async Task RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord()
    {
        Channel<(Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin)> submissions =
            Channel.CreateUnbounded<(Commands.IChatBotCommand, ChatBotSurfaceOrigin)>();
        int reprocessed = 0;
        string expectedSlot = AssociationDecisionSlot.ForRound(AssociationId, 1);
        DateTimeOffset observedAt = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await using RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            OperationStatusRead = (id, _) => Task.FromResult(new Generated.OperationStatus
            {
                OperationId = id,
                CommandId = id,
                CorrelationId = CorrelationId,
                LifecycleState = LifecycleState.Failed,
                ExecutionState = Generated.CommandExecutionState.Failed,
                ProjectionState = Generated.CommandProjectionState.Projected,
                CanonicalRevision = 5,
                Origin = Generated.SurfaceOrigin.Worker,
                ReasonCode = Generated.ChatBotMessageCode.Retry_exhausted,
                TerminalReason = Generated.ChatBotMessageCode.Retry_exhausted,
                RetryCount = 5,
                MaxAttempts = 5,
                RetryEligible = false,
                IsTerminal = true,
                FailureClassification = Generated.RecoveryFailureClassificationState.Failed,
                OperationalState = Generated.OperationalStatusIndicator.Terminal,
                RetryProfileVersion = "retry-profile.v1",
                SuccessorOperationId = SuccessorOperationId,
                OwnerRole = "operations-on-call",
                CompletionStatus = Generated.OperationCompletionStatus.Failed,
                AuditStatus = Generated.OperationAuditStatus.Reconciling,
                SafeNextActions = [Generated.ChatBotMessageNextAction.Escalate],
                AcceptedAt = observedAt,
                LastUpdatedAt = observedAt.AddMinutes(5),
            }),
            ConfigureConversationItems = items =>
            {
                items.Insert(0, new Generated.ProjectConversationItem
                {
                    ItemId = "item:retry-exhausted-001",
                    Kind = Generated.ProjectConversationItemKind.FailureState,
                    ActorKind = Generated.ProjectConversationActorKind.SystemStatus,
                    ActorLabel = "recovery-worker",
                    OccurredAt = observedAt,
                    LifecycleState = LifecycleState.Failed,
                    AssociationId = AssociationId,
                    SourceMailboxId = "mailbox-controlled-01",
                    SourceConversationId = "conversation-01",
                    SourceVersion = 5,
                    CorrelationId = CorrelationId,
                    FailureStateKind = Generated.FailureStateKind.TerminalFailure,
                    FailureStatus = Generated.FailureStatus.Terminal,
                    MessageCatalogCode = Generated.ChatBotMessageCode.Retry_exhausted,
                    MessageCatalogVersion = Generated.ProjectConversationItemMessageCatalogVersion.Chatbot_messageCatalog_v1,
                    MessageDetailVisibility = Generated.ProjectConversationItemMessageDetailVisibility.Metadata_only,
                    FailureCategory = "exhausted",
                    FailureScope = "workflow",
                    FailureReasonCode = "retry_exhausted",
                    BlockedReason = Generated.ProjectConversationItemBlockedReason.StateNotPermitted,
                    Retryable = false,
                    RetryCount = 5,
                    MaxRetryCount = 5,
                    WorkflowInstanceId = "workflow-001",
                    SupersededByWorkflowInstanceId = "workflow-002",
                    EscalationTargetRole = "operations-on-call",
                    AuditStatus = "unavailable",
                    SafeNextAction = "escalate",
                    ClientAction = "escalate",
                });
            },
            ConfigureAssociationRead = status =>
            {
                bool superseded = Volatile.Read(ref reprocessed) > 0;
                status.AssociationId = AssociationId;
                status.IntakeId = IntakeId;
                status.CorrelationId = CorrelationId;
                status.SourceMailboxId = "mailbox-controlled-01";
                status.SourceConversationId = "conversation-01";
                status.LifecycleState = LifecycleState.Failed;
                status.Outcome = Generated.AssociationScoringOutcome.FailedClosed;
                status.ThresholdBand = Generated.AssociationThresholdBand.FailClosed;
                status.SourceVersion = 1;
                status.DecisionEnvelopeId = DecisionEnvelopeId;
                status.DecisionSlotId = expectedSlot;
                status.DecisionEvidenceFingerprint = CaptureFingerprint;
                status.SuccessorAssociationId = ReservedSuccessorId;
                status.SupersededByAssociationId = superseded ? ReservedSuccessorId : null;
                status.CanReprocess = !superseded;
                status.IsTerminal = true;
                status.FailureReasonCode = Generated.ChatBotMessageCode.Retry_exhausted;
                status.RetryCount = 5;
                status.MaxAttempts = 5;
                status.FailureClassification = Generated.RecoveryFailureClassificationState.Failed;
                status.OperationalState = Generated.OperationalStatusIndicator.Terminal;
                status.RetryEligible = false;
                status.RetryProfileVersion = "retry-profile.v1";
                status.SafeNextAction = "linked-successor";
                status.Candidates.Clear();
                status.Exclusions.Clear();
                status.MailboxAssociationContext = new Generated.MailboxAssociationContextStatus
                {
                    State = Generated.MailboxAssociationContextState.Current,
                    SourceVersion = 1,
                    CorrelationId = CorrelationId,
                    NextSafeAction = Generated.MailboxAssociationContextNextAction.None,
                };
            },
            SubmissionObserved = (command, _, origin) =>
            {
                Interlocked.Increment(ref reprocessed);
                submissions.Writer.TryWrite((command, origin));
            },
        });
        await fixture.InitializeAsync();
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);

        await using IBrowserContext context = await fixture.NewContextAsync();
        IPage page = await CreateEnglishPageAsync(context, fixture.BaseUri);

        // 1. Governed operation detail confirms terminal retry_exhausted with unavailable retry guardrail.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/governed-operations/{TerminalOperationId}");
        ILocator detail = page.Locator("section[aria-labelledby='operation-detail-title']");
        await Assertions.Expect(detail).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(detail).ToContainTextAsync("retry_exhausted");
        await Assertions.Expect(detail).ToContainTextAsync("terminal");
        await Assertions.Expect(detail).ToContainTextAsync("operations-on-call");
        await Assertions.Expect(detail).ToContainTextAsync(SuccessorOperationId);
        await Assertions.Expect(page.Locator("#operation-detail-retry-unavailable")).ToBeVisibleAsync();
        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "RetryExhaustion operation detail");

        // 2. Project conversation terminal item shows append-only rule, unavailable audit reason, and supersession.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/projects/project-alpha/conversation");
        ILocator exhaustedCard = page.Locator("article[data-chatbot-conversation-item-id='item:retry-exhausted-001']");
        await Assertions.Expect(exhaustedCard).ToBeVisibleAsync();
        await Assertions.Expect(exhaustedCard).ToContainTextAsync("retry_exhausted");
        await Assertions.Expect(exhaustedCard).ToContainTextAsync("workflow-001");
        await Assertions.Expect(exhaustedCard).ToContainTextAsync("workflow-002");
        await Assertions.Expect(exhaustedCard).ToContainTextAsync("unavailable");
        await AssertZeroAxeViolationsAsync(page, "RetryExhaustion conversation item");

        // 3. Association review submits linked ReprocessEmailAssociation while original record stays terminal Failed.
        await OpenRouteAsync(page, $"{fixture.BaseUri}/association-review/{AssociationId}");
        ILocator recoveryCard = page.Locator("[data-chatbot-association-recovery='true']");
        await Assertions.Expect(recoveryCard).ToBeVisibleAsync();
        await Assertions.Expect(recoveryCard).ToContainTextAsync("retry_exhausted");
        await Assertions.Expect(recoveryCard).ToContainTextAsync(ReservedSuccessorId);

        ILocator reprocessButton = page.Locator("[data-chatbot-stable-id$='association-action-reprocess'] fluent-button");
        await Assertions.Expect(reprocessButton).ToBeVisibleAsync();
        await reprocessButton.ClickAsync();
        await page.Locator("#association-decision-reason input").FillAsync("dependency-restored");
        await page.Locator(ConfirmSubmitSelector).ClickAsync();

        await Assertions.Expect(page.Locator("#association-review-accepted")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Failed");
        await Assertions.Expect(recoveryCard).ToContainTextAsync(ReservedSuccessorId);
        await Assertions.Expect(reprocessButton).ToHaveCountAsync(0);

        submissions.Reader.TryRead(out (Commands.IChatBotCommand Command, ChatBotSurfaceOrigin Origin) submitted).ShouldBeTrue();
        submitted.Origin.ShouldBe(ChatBotSurfaceOrigin.Ui);
        Commands.ReprocessEmailAssociation reprocess = submitted.Command.ShouldBeOfType<Commands.ReprocessEmailAssociation>();
        reprocess.PredecessorAssociationId.ShouldBe(AssociationId);
        AssociationWorkflowId.TryParse(reprocess.SuccessorAssociationId, out _).ShouldBeTrue();
        reprocess.SuccessorAssociationId.ShouldNotBe(AssociationId);
        reprocess.IntakeId.ShouldBe(IntakeId);
        reprocess.PredecessorDecisionEnvelopeId.ShouldBe(DecisionEnvelopeId);
        reprocess.DecisionSlotId.ShouldBe(expectedSlot);
        reprocess.CandidateEvidenceFingerprint.ShouldBe(CaptureFingerprint);
        reprocess.Reason.ShouldBe("dependency-restored");

        AssertMetadataOnly(await page.Locator("body").InnerTextAsync());
        await AssertZeroAxeViolationsAsync(page, "RetryExhaustion linked reprocess");
    }

    /// <summary>
    /// Verifies that the OpenAPI contract, retry command, operation status model, compatibility endpoints, and
    /// query handlers preserve Story 2.9 metadata and safe-not-found collapse.
    /// </summary>
    [Fact]
    public void OperationStatusApiContract_ExposesStory29MetadataAndSafeNotFoundCollapse()
    {
        string openApi = ReadProjectFile("src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml");
        string retryCommand = ReadProjectFile("src/Hexalith.ChatBot.Contracts/Commands/RequestFailedWorkflowRetry.cs");
        string operationStatus = ReadProjectFile("src/Hexalith.ChatBot.Contracts/Queries/OperationStatus.cs");
        string compatibilityEndpoints = ReadProjectFile("src/Hexalith.ChatBot.Server/Gateway/ChatBotCompatibilityEndpointExtensions.cs");
        string queryHandlers = ReadProjectFile("src/Hexalith.ChatBot.Server/Queries/OperationStatusQueryHandler.cs");

        foreach (string required in new[]
        {
            "operationClass",
            "maxAttempts",
            "nextRetryAt",
            "duplicateSafetyNote",
            "ownerRole",
            "failureReasonCode",
            "terminalReasonCode",
            "originalOperationId",
            "duplicateAttemptCount",
        })
        {
            openApi.ShouldContain(required);
            operationStatus.ShouldContain(ToPascalCase(required));
        }

        retryCommand.ShouldContain("RequestFailedWorkflowRetry");
        retryCommand.ShouldContain("RetryId");
        retryCommand.ShouldContain("FailedEventId");
        retryCommand.ShouldContain("FailedOperationClass");
        retryCommand.ShouldContain("FailureReasonCode");
        retryCommand.ShouldContain("ExpectedFailedSourceVersion");

        compatibilityEndpoints.ShouldContain("if (!ChatBotIdentity.IsValidUlid(operationId))");
        compatibilityEndpoints.ShouldContain("ChatBotAuthorizationReasonCodes.SafeNotFound");
        compatibilityEndpoints.ShouldContain("new OperationStatusQuery(operationId, correlationContext.TaskId)");
        queryHandlers.ShouldContain("if (!ChatBotIdentity.IsValidUlid(request.OperationId))");
        queryHandlers.ShouldContain("TryGetAsync(query.TenantId, request.OperationId");
        queryHandlers.ShouldContain("ChatBotAuthorizationReasonCodes.SafeNotFound");
        (compatibilityEndpoints + queryHandlers).ShouldNotContain("raw provider payload", Case.Insensitive);
        (compatibilityEndpoints + queryHandlers).ShouldNotContain("exception.ToString", Case.Insensitive);
    }

    private static async Task<IPage> CreateEnglishPageAsync(IBrowserContext context, string baseUri)
    {
        await context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = "c=en|uic=en",
                Url = baseUri,
            },
        ]);
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        return page;
    }

    private static async Task OpenRouteAsync(IPage page, string url)
    {
        (await page.GotoAsync(url))!.Ok.ShouldBeTrue();
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid");
        await Assertions.Expect(page.Locator("link[href='Hexalith.ChatBot.UI.styles.css']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
    }

    private static void AssertMetadataOnly(string text)
    {
        text.ShouldNotContain("sender@example.test", Case.Insensitive);
        text.ShouldNotContain("restricted@example.com", Case.Insensitive);
        text.ShouldNotContain("raw provider payload", Case.Insensitive);
        text.ShouldNotContain("Graph delta token", Case.Insensitive);
        text.ShouldNotContain("Secret Project", Case.Insensitive);
        text.ShouldNotContain("NullReferenceException", Case.Insensitive);
        text.ShouldNotContain("System.InvalidOperationException", Case.Insensitive);
        text.ShouldNotContain("/home/", Case.Insensitive);
    }

    private static string ToPascalCase(string value)
        => string.Concat(value[..1].ToUpperInvariant(), value[1..]);

    private static string ReadProjectFile(string relativePath)
        => File.ReadAllText(Path.Combine(FindSolutionRoot(), relativePath));

    private static string FindSolutionRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        directory.ShouldNotBeNull("The test process should run beneath the ChatBot repository.");
        return directory.FullName;
    }

    private static async Task AssertZeroAxeViolationsAsync(IPage page, string scenario)
    {
        AxeResult result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = RunOnlyOptions.Tags("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"),
        });
        string summary = string.Join(
            Environment.NewLine,
            result.Violations.Select(v => $"{v.Id} ({v.Impact}): {v.Help} -> {string.Join(", ", v.Nodes.Select(n => string.Join(" ", n.Target)))}"));
        result.Violations.ShouldBeEmpty($"axe-core violations in scenario '{scenario}':{Environment.NewLine}{summary}");
    }
}
#pragma warning restore CA2007
