using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Tests.Operations;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed partial class CommandGatewayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalAcceptanceShouldPreserveWorkflowAndDuplicateOutputsAlreadyRecordedByReplay(bool sdk)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        MutableClock clock = new(FixedClock.FixedUtcNow);
        DelayedInitialOperationStatusStore status = new(failInitialWrite: false, releaseTimeout: DependentStepTimeout * 3, sdk: sdk);
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock, operationStatusStore: status,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), MailboxCommand(),
            origin: Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin.Mailbox);

        Task<ChatBotGatewayResult> original = gateway.SubmitAsync(submission, token).AsTask();
        OperationStatusRecord terminal;
        try
        {
            await status.FirstWriteEntered.WaitAsync(TimeSpan.FromSeconds(5), token);
            CommandSubmissionResponse receipt = (await gateway.SubmitAsync(submission, token).AsTask().WaitAsync(DependentStepTimeout, token))
                .Accepted.ShouldNotBeNull();
            OperationStatusWorkflowStatusSink sink = new(status, clock);
            await sink.ReportAsync(WorkflowRequest(receipt), CorrectionPropagationWorkflowStatuses.Completed, 3, null, token)
                .AsTask().WaitAsync(DependentStepTimeout, token);
            terminal = (await status.TryGetAsync(BoundTenant, receipt.OperationId, token)).ShouldNotBeNull();
            terminal.AuditStatus.ShouldBe(OperationStatusRecord.AuditReconciling);
        }
        finally
        {
            status.ReleaseFirstWrite();
            await ObservePausedSubmissionAsync(original);
        }

        (await original.WaitAsync(DependentStepTimeout, token).ConfigureAwait(true)).IsAccepted.ShouldBeTrue();
        OperationStatusRecord stored = (await status.TryGetAsync(BoundTenant, terminal.OperationId, token)).ShouldNotBeNull();
        stored.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        stored.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
        stored.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        stored.WorkflowRetryCount.ShouldBe(3);
        stored.ReasonCode.ShouldBe(terminal.ReasonCode);
        stored.SafeNextActions.ShouldBe(terminal.SafeNextActions);
        stored.PartialOutputCodes.ShouldBe(["duplicate_suppressed"]);
        stored.DuplicateAttemptCount.ShouldBe(1);
        AssertPreparedOutcome(stored.PriorOutcome.ShouldNotBeNull(), terminal.PriorOutcome.ShouldNotBeNull());
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ConcurrentDuplicateSuppressionsShouldIncrementExactlyOnceEachAndRetainTerminalWorkflowGuidance(bool sdk, bool failed)
    {
        using RacingOperationStatusStore status = new(sdk);
        RecordingDispatcher dispatcher = new();
        MutableClock clock = new(FixedClock.FixedUtcNow);
        CommandGateway gateway = Gateway(dispatcher, clock: clock, operationStatusStore: status,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), MailboxCommand(), origin: Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin.Mailbox);
        CommandSubmissionResponse receipt = (await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken)).Accepted!;
        OperationStatusWorkflowStatusSink sink = new(status, clock);
        CorrectionPropagationRequest request = WorkflowRequest(receipt);
        clock.UtcNow += TimeSpan.FromSeconds(2);
        await sink.ReportAsync(request, failed ? CorrectionPropagationWorkflowStatuses.Failed : CorrectionPropagationWorkflowStatuses.Completed,
            3, failed ? ChatBotMessageCodes.AssociationCorrectionStoreUnavailable : null, TestContext.Current.CancellationToken);
        OperationStatusRecord terminal = (await status.TryGetAsync(BoundTenant, receipt.OperationId, TestContext.Current.CancellationToken))!;
        await status.UpsertAsync(terminal with { PartialOutputCodes = ["retained-output"] }, TestContext.Current.CancellationToken);
        // A regressed clock must not make the legacy timestamp policy discard the successful increment.
        clock.UtcNow -= TimeSpan.FromSeconds(1);
        status.Arm();
        Task<ChatBotGatewayResult> Replay() => Task.Run(async () => await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken).ConfigureAwait(false), TestContext.Current.CancellationToken);
        ChatBotGatewayResult[] results = await Task.WhenAll(Replay(), Replay());
        foreach (ChatBotGatewayResult result in results) { result.IsAccepted.ShouldBeTrue(); AssertPreparedOutcome(result.Accepted!, receipt); }
        OperationStatusRecord stored = (await status.TryGetAsync(BoundTenant, receipt.OperationId, TestContext.Current.CancellationToken))!;
        stored.DuplicateAttemptCount.ShouldBe(2);
        stored.CompletionStatus.ShouldBe(terminal.CompletionStatus);
        stored.WorkflowStatus.ShouldBe(terminal.WorkflowStatus);
        stored.WorkflowRetryCount.ShouldBe(3);
        stored.ReasonCode.ShouldBe(terminal.ReasonCode);
        stored.SafeNextActions.ShouldBe(terminal.SafeNextActions);
        stored.TerminalReasonCode.ShouldBe(terminal.TerminalReasonCode);
        stored.WorkflowLastFailureCode.ShouldBe(terminal.WorkflowLastFailureCode);
        stored.LastUpdatedAt.ShouldBe(terminal.LastUpdatedAt);
        stored.PartialOutputCodes.ShouldBe(["retained-output", "duplicate_suppressed"]);
        stored.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        stored.PriorOutcome.ShouldNotBeNull();
        AssertPreparedOutcome(stored.PriorOutcome, receipt);
        dispatcher.DispatchCount.ShouldBe(1);
        status.CallbackCount.ShouldBe(3);
        if (sdk) { status.ConditionalConflicts.ShouldBe(1); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DuplicateReplayRacingTerminalWorkflowShouldRetainBothLatestFieldsAndExactCount(bool sdk, bool failed)
    {
        using RacingOperationStatusStore status = new(sdk) { SecondWriterWins = true };
        RecordingDispatcher dispatcher = new();
        MutableClock clock = new(FixedClock.FixedUtcNow);
        CommandGateway gateway = Gateway(dispatcher, clock: clock, operationStatusStore: status,
            commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), MailboxCommand(), origin: Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin.Mailbox);
        CommandSubmissionResponse receipt = (await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken)).Accepted!;
        OperationStatusWorkflowStatusSink sink = new(status, clock);
        clock.UtcNow += TimeSpan.FromSeconds(2);
        status.Arm();
        Task workflow = Task.Run(async () => await sink.ReportAsync(WorkflowRequest(receipt),
            failed ? CorrectionPropagationWorkflowStatuses.Failed : CorrectionPropagationWorkflowStatuses.Completed,
            3, failed ? ChatBotMessageCodes.AssociationCorrectionStoreUnavailable : null, TestContext.Current.CancellationToken).ConfigureAwait(false), TestContext.Current.CancellationToken);
        Task<ChatBotGatewayResult>? replay = null;
        try
        {
            await status.FirstSnapshotRead.WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken);
            clock.UtcNow += TimeSpan.FromSeconds(1);
            replay = Task.Run(async () => await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken).ConfigureAwait(false),
                TestContext.Current.CancellationToken);
            await Task.WhenAll(workflow, replay);
            CommandSubmissionResponse replayedReceipt = (await replay.ConfigureAwait(true)).Accepted.ShouldNotBeNull();
            AssertPreparedOutcome(replayedReceipt, receipt);
        }
        finally
        {
            await DrainRacingStatusUpdatesAsync(workflow, replay);
        }

        OperationStatusRecord stored = (await status.TryGetAsync(BoundTenant, receipt.OperationId, TestContext.Current.CancellationToken))!;
        stored.OperationId.ShouldBe(receipt.OperationId);
        stored.CommandId.ShouldBe(receipt.CommandId);
        stored.CorrelationId.ShouldBe(receipt.CorrelationId);
        stored.AcceptedAt.ShouldBe(receipt.AcceptedAt);
        stored.DuplicateAttemptCount.ShouldBe(1);
        stored.WorkflowStatus.ShouldBe(failed ? CorrectionPropagationWorkflowStatuses.Failed : CorrectionPropagationWorkflowStatuses.Completed);
        stored.CompletionStatus.ShouldBe(failed ? OperationStatusRecord.Failed : OperationStatusRecord.Completed);
        stored.ReasonCode.ShouldBe(failed ? ChatBotMessageCodes.AssociationCorrectionPropagationFailed : ChatBotMessageCodes.AssociationCorrectionPropagationComplete);
        stored.SafeNextActions.ShouldBe([ChatBotMessageCatalog.Resolve(stored.ReasonCode).NextAction]);
        stored.TerminalReasonCode.ShouldBe(failed ? ChatBotMessageCodes.AssociationCorrectionPropagationFailed : null);
        stored.PartialOutputCodes.ShouldNotBeNull().ShouldContain("duplicate_suppressed");
        stored.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        stored.LastUpdatedAt.ShouldBe(clock.UtcNow);
        stored.PriorOutcome.ShouldNotBeNull();
        AssertPreparedOutcome(stored.PriorOutcome, receipt);
        dispatcher.DispatchCount.ShouldBe(1);
        status.CallbackCount.ShouldBe(3);
        if (sdk) { status.ConditionalConflicts.ShouldBe(1); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplayAtomicRetryShouldRecheckCallerCancellationAndCurrentAuthorityBeforeMutation(bool sdk, bool cancel)
    {
        using RacingOperationStatusStore status = new(sdk) { SecondWriterWins = true };
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock) { Transform = evidence => evidence with { ExpiresAt = clock.UtcNow.AddSeconds(1) } };
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryAuthorizationFailureCounter counter = new(clock);
        CommandGateway gateway = Gateway(dispatcher, clock: clock, operationStatusStore: status, auditWriter: audit,
            authorizationFailureCounter: counter, requestAuthorizer: TrustedAuthorityFixture.Authorizer(clock, owner));
        ChatBotCommandSubmission submission = Submission(TrustedAuthorityFixture.Principal(),
            new Hexalith.ChatBot.Contracts.Commands.RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ"));
        CommandSubmissionResponse receipt = (await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken)).Accepted!;
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        status.BeforeRetry = () => { if (cancel) { caller.Cancel(); } else { clock.UtcNow += TimeSpan.FromSeconds(2); } };
        status.Arm();
        Task<ChatBotGatewayResult> replay = Task.Run(async () => await gateway.SubmitAsync(submission, caller.Token).ConfigureAwait(false), TestContext.Current.CancellationToken);
        Task? competingWrite = null;
        try
        {
            await status.FirstSnapshotRead.WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken);
            competingWrite = Task.Run(async () => await status.UpdateAsync(BoundTenant, receipt.OperationId,
                current => current! with { DuplicateAttemptCount = 1 }, TestContext.Current.CancellationToken).ConfigureAwait(false), TestContext.Current.CancellationToken);
            await competingWrite.ConfigureAwait(true);
            if (cancel)
            {
                (await Should.ThrowAsync<OperationCanceledException>(() => replay)).CancellationToken.ShouldBe(caller.Token);
                audit.AuthorizationFailures.ShouldBeEmpty();
            }
            else
            {
                (await replay.ConfigureAwait(true)).Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
                audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
                counter.ReadAndReset().ShouldHaveSingleItem().FailureCount.ShouldBe(1);
            }
        }
        finally
        {
            await DrainRacingStatusUpdatesAsync(replay, competingWrite);
        }

        OperationStatusRecord stored = (await status.TryGetAsync(BoundTenant, receipt.OperationId, TestContext.Current.CancellationToken))!;
        stored.DuplicateAttemptCount.ShouldBe(1);
        stored.PriorOutcome.ShouldBeNull();
        stored.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        dispatcher.DispatchCount.ShouldBe(1);
        status.CallbackCount.ShouldBe(3);
        if (sdk) { status.ConditionalConflicts.ShouldBe(1); }
    }

    /// <summary>Observes both bounded workers before their shared status store can be disposed.</summary>
    private static async Task DrainRacingStatusUpdatesAsync(Task first, Task? second)
    {
        try
        {
            await Task.WhenAll(first, second ?? Task.CompletedTask).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Cleanup observes worker faults without replacing the failure from the test body.
        }
    }

    private static CorrectionPropagationRequest WorkflowRequest(CommandSubmissionResponse receipt)
        => new(BoundTenant, "actor", "association", "intake", "correction", "workflow", "prior-project", "corrected-project", 1,
            receipt.CorrelationId, receipt.AcceptedAt, receipt.AcceptedAt.AddMinutes(1), OperationId: receipt.OperationId);

    [Fact]
    public async Task NewCommandIdShouldNotAliasHistoricalTaskBasedOperationBeforeDispatch()
    {
        InMemoryOperationStatusStore status = new();
        CommandSubmissionResponse historical = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FBA", OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            AcceptedAt = FixedClock.FixedUtcNow, LifecycleState = LifecycleState.Proposed,
        };
        await status.UpsertAsync(OperationStatusRecord.Accepted(BoundTenant, historical, false, historical.AcceptedAt), TestContext.Current.CancellationToken);
        OperationStatusRecord before = (await status.TryGetAsync(BoundTenant, historical.OperationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        string retained = JsonSerializer.Serialize(before);
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        CommandGateway gateway = Gateway(dispatcher, operationStatusStore: status, idempotencyStore: idempotency, auditWriter: audit);
        ChatBotGatewayResult result = await gateway.SubmitAsync(Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "new-resource")), TestContext.Current.CancellationToken);
        result.IsAccepted.ShouldBeFalse();
        // The collision is the typed, metadata-only command-execution conflict, not any other 409.
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(409);
        problem.Type.ShouldBe(ChatBotProblemTypes.IdempotencyConflict);
        problem.Code.ShouldBe(ChatBotMessageCodes.IdempotencyConflictCommandExecution);
        problem.Category.ShouldBe(ProblemDetailsCategory.Conflict);
        problem.Retryable.ShouldBeFalse();
        problem.Details.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        JsonSerializer.Serialize(problem).ShouldNotContain("new-resource");
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        // A detached read of the whole persisted record is unchanged, not merely the identity fields.
        OperationStatusRecord after = (await status.TryGetAsync(BoundTenant, historical.OperationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        ReferenceEquals(before, after).ShouldBeFalse();
        JsonSerializer.Serialize(after).ShouldBe(retained);
        after.CommandId.ShouldBe(historical.CommandId);
        after.OperationId.ShouldBe(historical.OperationId);
        after.AcceptedAt.ShouldBe(historical.AcceptedAt);
    }

    [Fact]
    public async Task SeparateCommandsSharingTaskIdShouldHaveIndependentLifetimeOperationStatus()
    {
        RecordingDispatcher dispatcher = new();
        InMemoryOperationStatusStore status = new();
        CommandGateway gateway = Gateway(dispatcher, operationStatusStore: status);
        ChatBotCommandSubmission first = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource-first"));
        ChatBotCommandSubmission second = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource-second"),
            commandId: "01ARZ3NDEKTSV4RRFFQ69G5FBA");
        first.TaskId.ShouldBe(second.TaskId);
        ChatBotGatewayResult one = await gateway.SubmitAsync(first, TestContext.Current.CancellationToken);
        ChatBotGatewayResult two = await gateway.SubmitAsync(second, TestContext.Current.CancellationToken);
        one.IsAccepted.ShouldBeTrue();
        two.IsAccepted.ShouldBeTrue();
        one.Accepted!.OperationId.ShouldBe(first.Request.CommandId);
        two.Accepted!.OperationId.ShouldBe(second.Request.CommandId);
        one.Accepted.OperationId.ShouldNotBe(two.Accepted.OperationId);
        foreach (ChatBotGatewayResult result in new[] { one, two })
        {
            OperationStatusRecord record = (await status.TryGetAsync(BoundTenant, result.Accepted!.OperationId, TestContext.Current.CancellationToken))!;
            record.CommandId.ShouldBe(result.Accepted.CommandId);
            record.CommittedRevision.ShouldBeNull();
            record.ExecutionState.ShouldBeNull();
            record.CompletionStatus.ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
            record.Origin.ShouldBeNull();
            record.ResourceIds.ShouldBeNull();
            record.CreatedAt.ShouldBeNull();
            record.EquivalenceVersion.ShouldBeNull();
        }
        dispatcher.DispatchCount.ShouldBe(2);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DuplicateDuringInitialStatusWriteShouldPreserveReceiptAndSingleDispatchEvenIfInitialStatusFails(bool failInitialWrite, bool advancingClock)
    {
        RecordingDispatcher dispatcher = new();
        MutableClock clock = new(FixedClock.FixedUtcNow);
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        DelayedInitialOperationStatusStore status = new(failInitialWrite, releaseTimeout: DependentStepTimeout * 2);
        CommandGateway gateway = Gateway(dispatcher, clock: clock, idempotencyStore: idempotency, operationStatusStore: status);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        Task<ChatBotGatewayResult> initial = gateway.SubmitAsync(submission, TestContext.Current.CancellationToken).AsTask();
        CommandSubmissionResponse receipt;
        string originalReceipt;
        // Cleanup is installed before the first wait, so a failed setup step never leaves the original paused.
        try
        {
            await status.FirstWriteEntered.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            receipt = idempotency.Records.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
            originalReceipt = JsonSerializer.Serialize(receipt);
            if (advancingClock) { clock.UtcNow = clock.UtcNow.AddSeconds(1); }
            ChatBotGatewayResult racingReplay = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken).AsTask()
                .WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken);
            racingReplay.IsAccepted.ShouldBeTrue();
            AssertPreparedOutcome(racingReplay.Accepted!, receipt);
        }
        finally
        {
            status.ReleaseFirstWrite();
            await ObservePausedSubmissionAsync(initial);
        }
        ChatBotGatewayResult original = await initial.WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken).ConfigureAwait(true);
        original.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(original.Accepted!, receipt);
        ChatBotGatewayResult recovered = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken).AsTask()
            .WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken);
        recovered.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(recovered.Accepted!, receipt);
        JsonSerializer.Serialize(idempotency.Records.ShouldHaveSingleItem().PriorOutcome).ShouldBe(originalReceipt);
        dispatcher.DispatchCount.ShouldBe(1);
        OperationStatusRecord stored = (await status.TryGetAsync(BoundTenant, receipt.OperationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        stored.OperationId.ShouldBe(receipt.CommandId);
        stored.CorrelationId.ShouldBe(receipt.CorrelationId);
        stored.AcceptedAt.ShouldBe(receipt.AcceptedAt);
        stored.PriorOutcome.ShouldNotBeNull();
        AssertPreparedOutcome(stored.PriorOutcome, receipt);
        stored.Origin.ShouldBeNull();
        stored.ResourceIds.ShouldBeNull();
        stored.CreatedAt.ShouldBeNull();
        stored.EquivalenceVersion.ShouldBeNull();
        stored.CanonicalRevision.ShouldBeNull();
        stored.AuditStatus.ShouldBe(failInitialWrite ? OperationStatusRecord.AuditReconciling : OperationStatusRecord.AuditCommitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollisionLookupFailureShouldReturnUnavailableWithoutReservationAndAllowLaterRetry(bool cancelled)
    {
        bool fail = true;
        IOperationStatusStore status = TrustedAuthorityBoundaryProxy.Create<IOperationStatusStore>(new InMemoryOperationStatusStore(), method =>
        {
            if (fail && method == "TryGetAsync")
            {
                if (cancelled) { throw new OperationCanceledException("Synthetic dependency read cancellation."); }
                throw new IOException("Synthetic status lookup failure.");
            }
        });
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: idempotency, operationStatusStore: status, auditWriter: audit);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        ChatBotGatewayResult unavailable = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        unavailable.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        fail = false;
        (await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
        idempotency.Records.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull();
    }

    [Fact]
    public async Task CallerCancellationDuringCollisionLookupShouldPropagateWithoutReservationAuditOrDispatch()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        // The lookup waits on the token it was given, with its own deadline: a noncancelable lookup token fails the test.
        CancellationObservingOperationStatusStore status = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: idempotency, operationStatusStore: status, auditWriter: audit);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        Task<ChatBotGatewayResult> pending = gateway.SubmitAsync(submission, caller.Token).AsTask();
        await status.LookupEntered.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await caller.CancelAsync();
        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(
            () => pending.WaitAsync(DependentStepTimeout, TestContext.Current.CancellationToken));
        exception.CancellationToken.ShouldBe(caller.Token);
        status.LookupTokenCanBeCanceled.ShouldBeTrue();
        status.LookupObservedCancellation.ShouldBeTrue();
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Fact]
    public async Task CallerCancellationDuringFailedCollisionLookupShouldPropagateWithoutReservationAuditOrDispatch()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        IOperationStatusStore status = TrustedAuthorityBoundaryProxy.Create<IOperationStatusStore>(new InMemoryOperationStatusStore(), method =>
        {
            if (method == "TryGetAsync")
            {
                caller.Cancel();
                throw new IOException("Synthetic status lookup failure after caller cancellation.");
            }
        });
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: idempotency, operationStatusStore: status, auditWriter: audit);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => gateway.SubmitAsync(submission, caller.Token).AsTask());
        exception.CancellationToken.ShouldBe(caller.Token);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Fact]
    public async Task CanonicalGuardShouldPreserveAuthorizationDenialAuditAndCounterPrecedence()
    {
        FixedClock clock = new();
        RecordingAuditWriter audit = new();
        InMemoryAuthorizationFailureCounter counter = new(clock);
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, authorizationStage: new DenyingAuthorizationStage(ChatBotAuthorizationReasonCodes.AuthorizationDenied),
            auditWriter: audit, idempotencyStore: idempotency, authorizationFailureCounter: counter);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        submission.Request.Concurrency = new() { ExpectedRevision = 0 };
        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        result.Problem.ShouldNotBeNull().Code.ShouldBe(ChatBotMessageCodes.AuthorizationDenied);
        audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        counter.ReadAndReset().ShouldHaveSingleItem().FailureCount.ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
    }

    [Fact]
    public async Task CanonicalLiveRequestShouldFailClosedBeforeReservationOrDispatchDespiteSyntheticEvidence()
    {
        // Folding a synthetic operation must not enable a live canonical path or create an approval flag.
        CommandOperationContractTests.Received().Revision.ShouldBe(0);
        RecordingDispatcher dispatcher = new();
        FixedClock clock = new();
        SyntheticObservedAtomicAdmissionValidator evidence = SyntheticBookkeepingEvidence(clock);
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        InMemoryOperationStatusStore status = new();
        CommandGateway gateway = Gateway(dispatcher, clock: clock, idempotencyStore: idempotency, operationStatusStore: status,
            admissionEvidence: evidence);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        submission.Request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0, DecisionSlotId = "decision:alpha" };
        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);
        result.IsAccepted.ShouldBeFalse();
        result.Problem.ShouldNotBeNull().Status.ShouldBe(503);
        result.Problem.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        result.Problem.Retryable.ShouldBeFalse();
        result.Problem.ClientAction.ShouldBe(ProblemDetailsClientAction.None);
        evidence.AtomicCalls.ShouldBe(1);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        (await status.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task CanonicalRequestShouldFailClosedEvenWhenTheEvidenceValidatorAcceptsAtomicParticipation()
    {
        // The validator accepts every stage, so only the gateway's own canonical backstop can refuse this request.
        FixedClock clock = new();
        AcceptingTrackingAdmissionEvidenceValidator evidence = new();
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        InMemoryOperationStatusStore status = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, alertSink: alerts, clock: clock,
            idempotencyStore: idempotency, operationStatusStore: status, admissionEvidence: evidence);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        submission.Request.Concurrency = new CommandOperationConcurrency { ExpectedRevision = 0, DecisionSlotId = "decision:alpha" };

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.IsAccepted.ShouldBeFalse();
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        problem.Retryable.ShouldBeFalse();
        evidence.OperationCalls.ShouldBe(1);
        evidence.ProfileCalls.ShouldBe(1);
        evidence.AtomicCalls.ShouldBe(1);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        audit.AuthorizationFailures.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
        alerts.Alerts.ShouldBeEmpty();
        (await status.TryGetAsync(BoundTenant, submission.Request.CommandId, TestContext.Current.CancellationToken)).ShouldBeNull();
        dispatcher.DispatchCount.ShouldBe(0);

        // Control: the same accepting validator admits the unguarded legacy request.
        submission.Request.Concurrency = null;
        (await gateway.SubmitAsync(submission, TestContext.Current.CancellationToken)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DuplicateReplayShouldNotRewriteAnExistingCanonicalStatus()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        FixedClock clock = new();
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        RecordingDispatcher dispatcher = new();
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));
        CommandSubmissionResponse receipt = (await Gateway(dispatcher, clock: clock, idempotencyStore: idempotency).SubmitAsync(submission, token))
            .Accepted.ShouldNotBeNull();
        // A canonical fold already owns this operation's status; replay bookkeeping must leave it untouched.
        InMemoryOperationStatusStore canonicalStatus = new();
        OperationStatusRecord canonical = OperationStatusRecord.FromCanonical(Hexalith.ChatBot.Server.Operations.CommandOperationReducer.Receive(
            CommandOperationContractTests.Identity(submission.Request.CommandId), CommandOperationContractTests.Input(), 0).State!);
        await canonicalStatus.UpsertAsync(canonical, token);
        string retained = JsonSerializer.Serialize(await canonicalStatus.TryGetAsync(BoundTenant, receipt.OperationId, token));

        ChatBotGatewayResult replay = await Gateway(dispatcher, clock: clock, idempotencyStore: idempotency, operationStatusStore: canonicalStatus)
            .SubmitAsync(submission, token);

        replay.IsAccepted.ShouldBeTrue();
        AssertPreparedOutcome(replay.Accepted!, receipt);
        JsonSerializer.Serialize(await canonicalStatus.TryGetAsync(BoundTenant, receipt.OperationId, token)).ShouldBe(retained);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task DependencyCancellationDuringPreCommitAuditShouldReleaseTheReservationForALiveCaller()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bool fail = true;
        RecordingAuditWriter audit = new()
        {
            OnPreCommit = () => { if (fail) { throw new OperationCanceledException("Synthetic audit store timeout."); } },
        };
        FixedClock clock = new();
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, clock: clock, idempotencyStore: idempotency);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));

        ChatBotGatewayResult unavailable = await gateway.SubmitAsync(submission, caller.Token);

        // The store-owned cancellation is an audit outage for a live caller: typed, retryable, and nothing is stranded.
        caller.Token.IsCancellationRequested.ShouldBeFalse();
        ProblemDetails problem = unavailable.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Code.ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        problem.Retryable.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(0);
        fail = false;
        (await gateway.SubmitAsync(submission, caller.Token)).IsAccepted.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Fact]
    public async Task StoreCancellationWhileReleasingAfterPreCommitAuditTimeoutShouldKeepTheTypedAuditOutcome()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        RecordingAuditWriter audit = new() { OnPreCommit = () => throw new OperationCanceledException("Synthetic audit store timeout.") };
        FixedClock clock = new();
        FaultingIdempotencyStore idempotency = new(new InMemoryCoarseIdempotencyStore(clock))
        {
            AbortAdmissionFailure = () => new OperationCanceledException("Synthetic idempotency store timeout."),
        };
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, clock: clock, idempotencyStore: idempotency);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource")), caller.Token);

        // The release's own store cancellation cannot replace the typed audit outcome for a live caller.
        caller.Token.IsCancellationRequested.ShouldBeFalse();
        idempotency.AbortAdmissionCalls.ShouldBe(1);
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Code.ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        problem.Retryable.ShouldBeTrue();
        dispatcher.DispatchCount.ShouldBe(0);
    }

    [Fact]
    public async Task PossiblyCommittedDispatchFailureShouldStayTypedWhenItsReleaseRaisesStoreCancellation()
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FixedClock clock = new();
        FaultingIdempotencyStore idempotency = new(new InMemoryCoarseIdempotencyStore(clock))
        {
            AbortAdmissionFailure = () => new OperationCanceledException("Synthetic idempotency store timeout."),
        };
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        CommandGateway gateway = Gateway(new ThrowingDispatcher(), replayQueue: replay, alertSink: alerts, clock: clock, idempotencyStore: idempotency);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource")), caller.Token);

        // An unknown dispatch failure may have committed; a store-owned cancellation of its release must still leave
        // the typed outcome, the dispatch replay intent and the operator alert.
        caller.Token.IsCancellationRequested.ShouldBeFalse();
        idempotency.AbortAdmissionCalls.ShouldBe(1);
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Type.ShouldBe(ChatBotProblemTypes.DispatchUnavailable);
        AuditReplayIntent intent = replay.Intents.ShouldHaveSingleItem();
        intent.Kind.ShouldBe(AuditReplayIntentKind.PreCommitOperationReplay);
        intent.ReasonCode.ShouldBe("dispatch_unavailable");
        OperatorAlert alert = alerts.Alerts.ShouldHaveSingleItem();
        alert.Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
        alert.ReasonCode.ShouldBe("dispatch_unavailable");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreCancellationOfThePostDispatchReceiptShouldTakeTheReconciliationPathForALiveCaller(bool fallbackAuditAlsoCancels)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FixedClock clock = new();
        FaultingIdempotencyStore idempotency = new(new InMemoryCoarseIdempotencyStore(clock))
        {
            RecordOutcomeFailure = () => new OperationCanceledException("Synthetic receipt store timeout."),
        };
        RecordingAuditWriter audit = new()
        {
            OnPostCommit = fallbackAuditAlsoCancels ? new Action(() => throw new OperationCanceledException("Synthetic audit store timeout.")) : null,
        };
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        RecordingDispatcher dispatcher = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, alertSink: alerts, clock: clock,
            idempotencyStore: idempotency);

        ChatBotGatewayResult result = await gateway.SubmitAsync(
            Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource")), caller.Token);

        caller.Token.IsCancellationRequested.ShouldBeFalse();
        dispatcher.DispatchCount.ShouldBe(1);
        idempotency.RecordOutcomeCalls.ShouldBe(1);
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(503);
        problem.Type.ShouldBe(ChatBotProblemTypes.DependencyUnavailable);
        problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        AuditReplayIntent intent = replay.Intents.ShouldHaveSingleItem();
        intent.Kind.ShouldBe(AuditReplayIntentKind.PostCommitAuditReconciliation);
        intent.ReasonCode.ShouldBe(fallbackAuditAlsoCancels ? "post_commit_evidence_unavailable" : "idempotency_outcome_unavailable");
        alerts.Alerts.ShouldHaveSingleItem().Kind.ShouldBe(OperatorAlertKind.PostCommitAuditReconciliationRequired);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnallowlistedDenialAuditOutageShouldReturnTypedDependencyOutcomeFromTheSharedPipeline(bool knownToAuthority)
    {
        FixedClock clock = new();
        RecordingAuditWriter audit = new() { OnAuthorizationFailure = () => throw new IOException("Synthetic audit store outage.") };
        InMemoryAuthorizationFailureCounter counter = new(clock);
        InMemoryCoarseIdempotencyStore idempotency = new(clock);
        ChatBotCommandAdmissionPipeline pipeline = new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new PassThroughRiskClassifier(), new PassThroughApprovalGate(), idempotency, audit, new RecordingReplayIntentQueue(), new RecordingOperatorAlertSink(),
            new InMemoryOperationStatusStore(), clock, new Hexalith.ChatBot.Server.Lifecycle.StateModel.CommandSubmissionLifecycleTransitionGuard(),
            knownToAuthority ? new DenyingSpineCommandAllowlist() : new PermissiveSpineCommandAllowlist(),
            RegressionAuthorityFixture.Authorizer(clock), authorizationFailureCounter: counter,
            admissionEvidence: new SyntheticLegacyAdmissionEvidenceValidator());
        ChatBotCommandSubmission submission = knownToAuthority
            ? Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"))
            : Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"), commandType: "UnknownSyntheticOperation");

        ChatBotCommandAdmissionDecision decision = await pipeline.AdmitAsync(submission, TestContext.Current.CancellationToken);

        // The SDK /process stage calls this pipeline directly, so an audit outage must be a typed decision, not an exception.
        decision.IsAccepted.ShouldBeFalse();
        decision.ReasonCode.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        audit.AuthorizationFailures.ShouldHaveSingleItem().ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.CommandNotAllowlisted);
        counter.ReadAndReset().ShouldBeEmpty();
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("foreign-task-operation", true)]
    [InlineData("changed-task", true)]
    [InlineData("removed-task", true)]
    [InlineData("foreign-task-operation", false)]
    [InlineData("changed-task", false)]
    [InlineData("removed-task", false)]
    public async Task RetainedAuditIntentShouldNotReconcileATaskIdentityTheReservationNeverHeld(string forgery, bool preparedReceipt)
    {
        FakeCoarseIdempotencyStateClient state = new();
        RecordingReplayIntentQueue queue = new();
        RecordingAuditWriter audit = new();
        RecordingDispatcher dispatcher = new(onDispatch: () =>
        {
            state.RejectIdentityOutcomeSaves = 100;
            state.RejectReceiptOutcomeSaves = 100;
            state.RejectPrimaryOutcomeSaves = 100;
        });
        CommandGateway gateway = Gateway(dispatcher, idempotencyStore: new DaprCoarseIdempotencyStore(state, new FixedClock()),
            auditWriter: audit, replayQueue: queue, commandAllowlist: new ChatBotSpineCommandAllowlist());
        ChatBotCommandSubmission request = Submission(Principal(BoundTenant), RetryCommand(), origin: Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin.Ui);
        (await gateway.SubmitAsync(request, TestContext.Current.CancellationToken)).Problem.ShouldNotBeNull().Status.ShouldBe(503);
        AuditReplayIntent intent = queue.Intents.ShouldHaveSingleItem();
        CommandSubmissionResponse genuine = intent.AcceptedOutcome.ShouldNotBeNull();
        const string foreignTask = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
        CommandSubmissionResponse forged = new()
        {
            CommandId = genuine.CommandId,
            CorrelationId = genuine.CorrelationId,
            AcceptedAt = genuine.AcceptedAt,
            LifecycleState = genuine.LifecycleState,
            ReasonCode = genuine.ReasonCode,
            RetryEligible = genuine.RetryEligible,
            TaskId = forgery switch
            {
                "removed-task" => null,
                "changed-task" => foreignTask,
                "foreign-task-operation" => genuine.TaskId,
                _ => throw new ArgumentOutOfRangeException(nameof(forgery), forgery, null),
            },
            OperationId = forgery == "foreign-task-operation" ? foreignTask : genuine.OperationId,
        };
        state.RejectIdentityOutcomeSaves = 0;
        state.RejectReceiptOutcomeSaves = 0;
        state.RejectPrimaryOutcomeSaves = 0;
        if (!preparedReceipt)
        {
            // Without a prepared receipt to compare, only the reservation's own task identity can reject the forgery.
            state.ReplaceStoredReservation("synthetic-unprepared-reservation");
        }

        DaprCoarseIdempotencyStore restartedStore = new(state, new FixedClock());

        string beforeForgery = state.SnapshotStoredRecords();
        // Only the task identity the reservation holds can authorize the queued outcome's task-valued identity.
        (await restartedStore.ReconcileOutcomeAsync(intent with { AcceptedOutcome = forged }, TestContext.Current.CancellationToken)).ShouldBeFalse();
        state.SnapshotStoredRecords().ShouldBe(beforeForgery);
        AuditEnvelope retained = audit.Envelopes.Single(envelope => envelope.Phase == AuditCommitPhase.PostCommit);
        retained.SourceEvidenceRefs.ShouldContain($"operation:{genuine.OperationId}");
        AuditEnvelope forgedEnvelope = retained with
        {
            SourceEvidenceRefs = retained.SourceEvidenceRefs
                .Select(reference => reference == $"operation:{genuine.OperationId}" ? $"operation:{foreignTask}" : reference)
                .ToArray(),
        };
        (await restartedStore.ReconcileOutcomeFromAuditAsync(forgedEnvelope, TestContext.Current.CancellationToken)).ShouldBeFalse();
        state.SnapshotStoredRecords().ShouldBe(beforeForgery);

        (await restartedStore.ReconcileOutcomeAsync(intent, TestContext.Current.CancellationToken)).ShouldBeTrue();
        AssertPreparedOutcome(state.IdentityRecords.ShouldHaveSingleItem().PriorOutcome.ShouldNotBeNull(), genuine);
        dispatcher.DispatchCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(true, false, ChatBotMessageCodes.IdempotencyConflictCommandExecution)]
    [InlineData(true, true, ChatBotMessageCodes.IdempotencyConflictRetry)]
    [InlineData(false, true, ChatBotMessageCodes.IdempotencyConflictRetry)]
    public async Task LegacySubmissionShouldNotDispatchOverAnOccupiedStatusAndShouldUseItsOperationClassConflict(
        bool canonicalOccupant, bool retry, string expectedCode)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        InMemoryOperationStatusStore status = new();
        OperationStatusRecord occupant = canonicalOccupant
            ? OperationStatusRecord.FromCanonical(Hexalith.ChatBot.Server.Operations.CommandOperationReducer.Receive(
                CommandOperationContractTests.Identity(commandId), CommandOperationContractTests.Input(), 0).State!)
            : OperationStatusRecord.Accepted(BoundTenant, new CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FBA", OperationId = commandId, TaskId = commandId,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW", AcceptedAt = FixedClock.FixedUtcNow, LifecycleState = LifecycleState.Proposed,
            }, false, FixedClock.FixedUtcNow);
        await status.UpsertAsync(occupant, token);
        string retained = JsonSerializer.Serialize(await status.TryGetAsync(BoundTenant, commandId, token));
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        InMemoryCoarseIdempotencyStore idempotency = new(new FixedClock());
        CommandGateway gateway = Gateway(dispatcher, operationStatusStore: status, idempotencyStore: idempotency, auditWriter: audit);
        ChatBotCommandSubmission submission = retry
            ? Submission(Principal(BoundTenant), RetryCommand(), origin: Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin.Ui, commandId: commandId)
            : Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"), commandId: commandId);

        ChatBotGatewayResult result = await gateway.SubmitAsync(submission, token);

        // A canonical record owns its CommandId even when the ids match; a legacy request must refuse before any effect.
        ProblemDetails problem = result.Problem.ShouldNotBeNull();
        problem.Status.ShouldBe(409);
        problem.Type.ShouldBe(ChatBotProblemTypes.IdempotencyConflict);
        problem.Code.ShouldBe(expectedCode);
        dispatcher.DispatchCount.ShouldBe(0);
        idempotency.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        JsonSerializer.Serialize(await status.TryGetAsync(BoundTenant, commandId, token)).ShouldBe(retained);
    }

    [Theory]
    [InlineData("message-intake")]
    [InlineData("participant-resolution")]
    [InlineData("association-scoring")]
    [InlineData("association-threshold-policy")]
    [InlineData("association-decision")]
    [InlineData("correction")]
    [InlineData("retry")]
    [InlineData("low-risk-ai-assistance")]
    [InlineData("ai-approval-decision")]
    [InlineData("outbound-approval-decision")]
    [InlineData("approved-ai-action-execution")]
    [InlineData("outbound-draft-creation")]
    [InlineData("outbound-send")]
    [InlineData("command-execution")]
    public void OccupiedStatusConflictClassShouldMatchTheComposedReservationClass(string sample)
    {
        object command = sample switch
        {
            "message-intake" => MailboxCommand(),
            "participant-resolution" => new Hexalith.ChatBot.Contracts.Commands.ResolveMailboxMessageParticipants(
                "participant-resolution-001", "01ARZ3NDEKTSV4RRFFQ69G5FAZ", "controlled-mailbox-001", [], [], [], "participant-kernel"),
            "association-scoring" => AssociationScoringCommand("scoring-kernel"),
            "association-threshold-policy" => new Hexalith.ChatBot.Contracts.Commands.SetAssociationConfidenceThresholds(
                "association", 0.9, 0.6, "policy-v1", null, null),
            "association-decision" => AssociationDecisionCommand(),
            "correction" => AssociationCorrectionCommand(),
            "retry" => RetryCommand(),
            "low-risk-ai-assistance" => LowRiskExecutionCommand(),
            "ai-approval-decision" => ApprovalDecisionCommand(),
            "outbound-approval-decision" => new Hexalith.ChatBot.Contracts.Commands.DecideOutboundApproval(
                "approval:outbound-draft-001", "outbound-draft-001", "project-001", Hexalith.ChatBot.Contracts.Enums.ApprovalDecisionKind.Approve,
                "outbound-decision-001", 4, CorrelationId),
            "approved-ai-action-execution" => ApprovedExecutionCommand(),
            "outbound-draft-creation" => OutboundDraftCommand(),
            "outbound-send" => OutboundSendCommand("send-001"),
            _ => new Hexalith.ChatBot.Contracts.Commands.RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ"),
        };
        ChatBotGatewayContext context = DirectContext(command, "01ARZ3NDEKTSV4RRFFQ69G5FAY");

        // The occupied-status refusal must name the same class the reservation itself would use.
        string composed = CoarseIdempotencyComposer.ComposeCommandExecutionRecord(context, FixedClock.FixedUtcNow).OperationClass;
        CoarseIdempotencyComposer.OperationClassFor(context).Code.ShouldBe(composed);
        composed.ShouldBe(sample switch
        {
            "ai-approval-decision" or "outbound-approval-decision" => CoarseIdempotencyOperationClass.ApprovalDecision.Code,
            _ => sample,
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReservationCancellationEscapingAdmissionShouldBeTypedOnlyWhileTheCallerIsLive(bool callerAborts)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FaultingIdempotencyStore idempotency = new(new InMemoryCoarseIdempotencyStore(new FixedClock()))
        {
            RecordAdmissionFailure = () => CancellationFor(caller, callerAborts, "Synthetic reservation store timeout."),
        };
        RecordingDispatcher dispatcher = new();
        RecordingAuditWriter audit = new();
        RecordingReplayIntentQueue replay = new();
        CommandGateway gateway = Gateway(dispatcher, auditWriter: audit, replayQueue: replay, idempotencyStore: idempotency);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new TenantScopedCommand(BoundTenant, "resource"));

        if (callerAborts)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => gateway.SubmitAsync(submission, caller.Token).AsTask());
        }
        else
        {
            ProblemDetails problem = (await gateway.SubmitAsync(submission, caller.Token)).Problem.ShouldNotBeNull();
            problem.Status.ShouldBe(503);
            problem.Type.ShouldBe(ChatBotProblemTypes.DependencyUnavailable);
            problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        }

        dispatcher.DispatchCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        replay.Intents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("prepare", false)]
    [InlineData("prepare", true)]
    [InlineData("bind", false)]
    [InlineData("bind", true)]
    [InlineData("submit", false)]
    [InlineData("submit", true)]
    public async Task DispatchPathCancellationShouldBeATypedOutageOnlyWhileTheCallerIsLive(string stage, bool callerAborts)
    {
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FixedClock clock = new();
        Func<Exception> cancellation = () => CancellationFor(caller, callerAborts, "Synthetic " + stage + " dependency timeout.");
        FaultingIdempotencyStore idempotency = new(new InMemoryCoarseIdempotencyStore(clock))
        {
            PrepareDispatchFailure = stage == "prepare" ? cancellation : null,
            BindDispatchTargetFailure = stage == "bind" ? cancellation : null,
        };
        DurableRecoveryEventStoreClient platform = new()
        {
            SubmissionFailure = stage == "submit" && !callerAborts ? new OperationCanceledException("Synthetic SDK timeout.") : null,
            CancelOnSubmission = stage == "submit" && callerAborts ? caller : null,
        };
        RecordingReplayIntentQueue replay = new();
        RecordingOperatorAlertSink alerts = new();
        CommandGateway gateway = Gateway(new AcceptedCommandDispatcher(platform, null!, null!, clock), replayQueue: replay, alertSink: alerts,
            clock: clock, idempotencyStore: idempotency);
        ChatBotCommandSubmission submission = Submission(Principal(BoundTenant), new Hexalith.ChatBot.Contracts.Commands.RecordGovernedNote("01ARZ3NDEKTSV4RRFFQ69G5FAZ"));

        if (callerAborts)
        {
            OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(
                () => gateway.SubmitAsync(submission, caller.Token).AsTask());
            exception.CancellationToken.ShouldBe(caller.Token);
            replay.Intents.ShouldBeEmpty();
            alerts.Alerts.ShouldBeEmpty();
        }
        else
        {
            ProblemDetails problem = (await gateway.SubmitAsync(submission, caller.Token)).Problem.ShouldNotBeNull();
            caller.Token.IsCancellationRequested.ShouldBeFalse();
            problem.Status.ShouldBe(503);
            problem.Type.ShouldBe(stage == "prepare" ? ChatBotProblemTypes.DependencyUnavailable : ChatBotProblemTypes.DispatchUnavailable);
            if (stage == "prepare")
            {
                replay.Intents.ShouldBeEmpty();
                alerts.Alerts.ShouldBeEmpty();
            }
            else
            {
                replay.Intents.ShouldHaveSingleItem().ReasonCode.ShouldBe("dispatch_unavailable");
                alerts.Alerts.ShouldHaveSingleItem().ReasonCode.ShouldBe("dispatch_unavailable");
            }
        }

        // Only a dispatch that never reached EventStore is proven undispatched and releasable.
        platform.SubmissionCount.ShouldBe(stage == "submit" ? 1 : 0);
        idempotency.AbortUndispatchedCalls.ShouldBe(stage == "submit" ? 0 : 1);
        idempotency.AbortAdmissionCalls.ShouldBe(stage == "submit" && !callerAborts ? 1 : 0);
    }

    private static OperationCanceledException CancellationFor(CancellationTokenSource caller, bool callerAborts, string dependencyMessage)
    {
        if (!callerAborts)
        {
            return new OperationCanceledException(dependencyMessage);
        }

        caller.Cancel();
        return new OperationCanceledException(caller.Token);
    }

    private static readonly TimeSpan DependentStepTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Waits a bounded time for a released submission and observes any fault, including one after the deadline.
    /// </summary>
    private static async Task ObservePausedSubmissionAsync(Task original)
    {
        _ = await Task.WhenAny(original, Task.Delay(DependentStepTimeout, CancellationToken.None)).ConfigureAwait(false);
        if (original.IsCompleted)
        {
            _ = original.Exception;
        }
        else
        {
            _ = original.ContinueWith(
                static task =>
                {
                    _ = task.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
