using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Operations;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Status;

public sealed class OperationStatusMonotonicityTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IOperationStatusStore Store(bool sdk)
        => sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();

    private static CommandOperationState Committed()
        => CommandOperationContractTests.Advance(CommandOperationContractTests.Advance(CommandOperationContractTests.Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);

    private static CommandOperationState RetriedAttempt()
    {
        CommandOperationState admitted = CommandOperationContractTests.Advance(CommandOperationContractTests.Received(2), CommandExecutionState.Admitted);
        CommandOperationState failed = CommandOperationReducer.Transition(admitted, admitted.Revision, CommandExecutionState.Failed,
            "actor-alpha", admitted.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.AuditUnavailable,
            CommandOperationContractTests.CorrelationId, preEffectFailure: true).State.ShouldNotBeNull();
        var retryIdentity = CommandOperationContractTests.Identity("01ARZ3NDEKTSV4RRFFQ69G5FAX",
            createdAt: failed.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: failed.Identity.OperationId);
        return CommandOperationReducer.Retry(failed, retryIdentity, CommandOperationContractTests.Input(), 0).State.ShouldNotBeNull();
    }

    private static CommandOperationState ThirdAttempt(int maxAttempts = 3)
    {
        CommandOperationState first = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(CommandOperationContractTests.Received(maxAttempts), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var secondIdentity = CommandOperationContractTests.Identity("01ARZ3NDEKTSV4RRFFQ69G5FAX",
            createdAt: first.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: first.Identity.OperationId);
        CommandOperationState second = CommandOperationReducer.Retry(first, secondIdentity, CommandOperationContractTests.Input(), 0).State.ShouldNotBeNull();
        second = CommandOperationContractTests.Advance(CommandOperationContractTests.Advance(second, CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var thirdIdentity = CommandOperationContractTests.Identity("01ARZ3NDEKTSV4RRFFQ69G5FAY",
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: second.Identity.OperationId);
        return CommandOperationReducer.Retry(second, thirdIdentity, CommandOperationContractTests.Input(), 0).State.ShouldNotBeNull();
    }

    private static OperationStatusRecord Legacy()
        => OperationStatusRecord.Accepted("tenant-alpha", new Hexalith.ChatBot.Client.Generated.CommandSubmissionResponse
        {
            CommandId = CommandOperationContractTests.OperationId, OperationId = CommandOperationContractTests.OperationId,
            CorrelationId = CommandOperationContractTests.CorrelationId, AcceptedAt = CommandOperationContractTests.CreatedAt,
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed,
        }, false, CommandOperationContractTests.CreatedAt);

    [Fact]
    public async Task ProductionDaprSerializerShouldPreserveCanonicalEqualRevisionAndNestedPredecessorMetadata()
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState failed = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(CommandOperationContractTests.Received(2), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var retryIdentity = CommandOperationContractTests.Identity("01ARZ3NDEKTSV4RRFFQ69G5FAX",
            createdAt: failed.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: failed.Identity.OperationId);
        CommandOperationState retry = CommandOperationReducer.Retry(failed, retryIdentity, CommandOperationContractTests.Input(), 0).State!;
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(retry);
        // A canonical predecessor summary is single-level and task-free, so its own wire values carry the proof.
        original.PriorOutcome!.ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Audit_unavailable;
        await store.UpsertAsync(original, Token);
        string bytes = backing.StoredJson(ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId));
        bytes.ShouldContain("\"lifecycleState\":\"Failed\"");
        bytes.ShouldContain("\"reasonCode\":\"audit_unavailable\"");
        // The canonical enums cross the production serializer as their stable wire tokens, never as ordinals.
        bytes.ShouldContain("\"executionState\":\"Received\"");
        bytes.ShouldContain("\"projectionState\":\"ProjectionPending\"");
        using (JsonDocument persisted = JsonDocument.Parse(bytes))
        {
            JsonElement transition = persisted.RootElement.GetProperty("lastTransition");
            transition.GetProperty("state").GetString().ShouldBe("Received");
            transition.GetProperty("projectionState").GetString().ShouldBe("ProjectionPending");
        }
        OperationStatusRecord first = (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!;
        OperationStatusRecord second = (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!;
        ReferenceEquals(first, second).ShouldBeFalse();
        ReferenceEquals(first.PriorOutcome, second.PriorOutcome).ShouldBeFalse();
        JsonSerializer.Serialize(first).ShouldBe(JsonSerializer.Serialize(original));
        await store.UpsertAsync(original, Token);
        await store.UpsertAsync(second, Token);
        backing.StoredJson(ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId)).ShouldBe(bytes);
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(original with { DuplicateAttemptCount = 1 }, Token).AsTask());
        first.PriorOutcome!.ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Command_accepted;
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(first, Token).AsTask());
        backing.StoredJson(ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId)).ShouldBe(bytes);
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtomicCallbackShouldSkipAbsentWorkflowAndRejectCancellationOrIdentityDriftWithoutPersisting(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = Legacy();
        await store.UpdateAsync(original.TenantId, original.OperationId, _ => null, Token);
        (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBeNull();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpdateAsync(original.TenantId, original.OperationId,
            _ => original with { OperationId = "other-operation" }, Token).AsTask());
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpdateAsync(original.TenantId, original.OperationId,
            _ => original with { TenantId = "other-tenant" }, Token).AsTask());
        (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBeNull();
        (await store.TryGetAsync("other-tenant", original.OperationId, Token)).ShouldBeNull();
        await store.UpsertAsync(original, Token);
        using CancellationTokenSource cancelled = new();
        await Should.ThrowAsync<OperationCanceledException>(() => store.UpdateAsync(original.TenantId, original.OperationId, current =>
        {
            current!.SafeNextActions[0] = "mutated-callback-copy";
            cancelled.Cancel();
            return current with { DuplicateAttemptCount = 1 };
        }, cancelled.Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyOlderWritesShouldPreserveNewerStatusAndRejectIdentityDrift(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord old = Legacy();
        OperationStatusRecord latest = old with { LastUpdatedAt = old.LastUpdatedAt.AddMinutes(1),
            LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Failed, CompletionStatus = OperationStatusRecord.Failed,
            ReasonCode = ChatBotMessageCodes.AuditUnavailable };
        await store.UpsertAsync(latest, Token);
        await store.UpsertAsync(old, Token);
        OperationStatusRecord persisted = (await store.TryGetAsync(old.TenantId, old.OperationId, Token))!;
        persisted.LifecycleState.ShouldBe(latest.LifecycleState);
        persisted.ReasonCode.ShouldBe(latest.ReasonCode);
        persisted.LastUpdatedAt.ShouldBe(latest.LastUpdatedAt);
        foreach (OperationStatusRecord invalid in new[]
        {
            old with { CommandId = "different-command" }, old with { CorrelationId = "different-correlation" },
            old with { AcceptedAt = old.AcceptedAt.AddSeconds(1) }, old with { OperationClass = "different-class" },
        })
        {
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(invalid, Token).AsTask());
            JsonSerializer.Serialize(await store.TryGetAsync(old.TenantId, old.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(persisted));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LegacyReceiptCommitShouldSurviveLaterReplayTimestampInEitherArrivalOrder(bool sdk, bool receiptFirst)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord receipt = Legacy();
        OperationStatusRecord replay = receipt with { AuditStatus = OperationStatusRecord.AuditReconciling,
            LastUpdatedAt = receipt.LastUpdatedAt.AddSeconds(1), DuplicateAttemptCount = 3,
            PriorOutcome = new() { CommandId = receipt.CommandId, OperationId = receipt.OperationId,
                CorrelationId = receipt.CorrelationId, AcceptedAt = receipt.AcceptedAt } };
        await store.UpsertAsync(receiptFirst ? receipt : replay, Token);
        await store.UpsertAsync(receiptFirst ? replay : receipt, Token);
        OperationStatusRecord merged = (await store.TryGetAsync(receipt.TenantId, receipt.OperationId, Token)).ShouldNotBeNull();
        merged.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        merged.DuplicateAttemptCount.ShouldBe(3);
        JsonSerializer.Serialize(merged.PriorOutcome).ShouldBe(JsonSerializer.Serialize(replay.PriorOutcome));
        merged.LastUpdatedAt.ShouldBe(replay.LastUpdatedAt);
        await store.UpsertAsync(receipt with { LastUpdatedAt = replay.LastUpdatedAt.AddSeconds(1) }, Token);
        OperationStatusRecord persisted = (await store.TryGetAsync(receipt.TenantId, receipt.OperationId, Token))!;
        persisted.AuditStatus.ShouldBe(OperationStatusRecord.AuditCommitted);
        persisted.DuplicateAttemptCount.ShouldBe(3);
        persisted.PriorOutcome.ShouldNotBeNull().OperationId.ShouldBe(receipt.OperationId);
        persisted.LastUpdatedAt.ShouldBe(replay.LastUpdatedAt.AddSeconds(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatusMetadataShouldRejectImplicitLegacyUpgradeAndUnnormalizedCanonicalIdentities(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord legacy = Legacy();
        OperationStatusRecord canonical = OperationStatusRecord.FromCanonical(Committed());
        OperationStatusRecord retry = OperationStatusRecord.FromCanonical(RetriedAttempt());
        OperationStatusRecord third = OperationStatusRecord.FromCanonical(ThirdAttempt());
        OperationStatusUpdatePolicy.HasValidMetadata(canonical).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(retry).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(third).ShouldBeTrue();
        OperationStatusRecord mismatchedPriorCommand = OperationStatusUpdatePolicy.Snapshot(retry);
        mismatchedPriorCommand.PriorOutcome!.CommandId = "not-a-ulid";
        OperationStatusRecord mismatchedPriorOperation = OperationStatusUpdatePolicy.Snapshot(retry);
        mismatchedPriorOperation.PriorOutcome!.OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        OperationStatusRecord mismatchedPriorCorrelation = OperationStatusUpdatePolicy.Snapshot(retry);
        mismatchedPriorCorrelation.PriorOutcome!.CorrelationId = "not-a-ulid";
        OperationStatusRecord malformedPredecessor = OperationStatusUpdatePolicy.Snapshot(third) with { PredecessorOperationId = "not-a-ulid" };
        malformedPredecessor.PriorOutcome!.OperationId = "not-a-ulid";
        malformedPredecessor.PriorOutcome.CommandId = "not-a-ulid";
        OperationStatusRecord lowercasePredecessor = OperationStatusUpdatePolicy.Snapshot(third) with { PredecessorOperationId = third.PredecessorOperationId!.ToLowerInvariant() };
        lowercasePredecessor.PriorOutcome!.OperationId = third.PredecessorOperationId!.ToLowerInvariant();
        lowercasePredecessor.PriorOutcome.CommandId = third.PredecessorOperationId!.ToLowerInvariant();
        OperationStatusRecord selfPredecessor = OperationStatusUpdatePolicy.Snapshot(third) with { PredecessorOperationId = third.OperationId };
        selfPredecessor.PriorOutcome!.OperationId = third.OperationId;
        selfPredecessor.PriorOutcome.CommandId = third.OperationId;
        OperationStatusRecord retryablePrior = OperationStatusUpdatePolicy.Snapshot(retry);
        retryablePrior.PriorOutcome!.ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Audit_unavailable;
        retryablePrior.PriorOutcome.RetryEligible = true;
        OperationStatusRecord taskValuedPrior = OperationStatusUpdatePolicy.Snapshot(retry);
        taskValuedPrior.PriorOutcome!.TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        OperationStatusRecord nestedPrior = OperationStatusUpdatePolicy.Snapshot(retry);
        nestedPrior.PriorOutcome!.PriorOutcome = new() { CommandId = CommandOperationContractTests.OperationId,
            OperationId = CommandOperationContractTests.OperationId, CorrelationId = CommandOperationContractTests.CorrelationId };
        OperationStatusRecord undeclaredPriorReason = OperationStatusUpdatePolicy.Snapshot(retry);
        undeclaredPriorReason.PriorOutcome!.ReasonCode = (Hexalith.ChatBot.Client.Generated.ChatBotMessageCode)int.MaxValue;
        OperationStatusRecord genericPriorReason = OperationStatusUpdatePolicy.Snapshot(retry);
        genericPriorReason.PriorOutcome!.ReasonCode = Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Generic_denial;
        DateTimeOffset futureCreation = canonical.LastUpdatedAt.AddSeconds(1);
        foreach (OperationStatusRecord invalid in new[]
        {
            legacy with { Origin = "api" }, legacy with { ResourceIds = ["private resource"] },
            legacy with { CreatedAt = legacy.AcceptedAt }, legacy with { EquivalenceVersion = "v1" },
            legacy with { PredecessorOperationId = "private predecessor" },
            canonical with { EquivalenceVersion = "v2" },
            canonical with { CreatedAt = futureCreation, AcceptedAt = futureCreation },
            canonical with { CreatedAt = canonical.AcceptedAt.AddSeconds(-1) },
            canonical with { OperationId = canonical.OperationId.ToLowerInvariant(), CommandId = canonical.CommandId.ToLowerInvariant() },
            retry with { OperationId = retry.OperationId.ToLowerInvariant(), CommandId = retry.CommandId.ToLowerInvariant() },
            canonical with { CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAX" },
            canonical with { MaxAttempts = 2, RetryCount = 1 },
            canonical with { MaxAttempts = 3, RetryCount = 2, OriginalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX" },
            retry with { RetryCount = 0 },
            retry with { RetryCount = 0, OriginalOperationId = retry.OperationId },
            canonical with { OriginalOperationId = null },
            canonical with { OriginalOperationId = "not-a-ulid" },
            canonical with { OriginalOperationId = canonical.OperationId.ToLowerInvariant() },
            canonical with { OriginalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX" },
            retry with { OriginalOperationId = retry.OperationId },
            retry with { OriginalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ" },
            third with { OriginalOperationId = third.PredecessorOperationId },
            third with { OriginalOperationId = third.OperationId },
            canonical with { CorrelationId = canonical.CorrelationId.ToLowerInvariant() },
            malformedPredecessor,
            lowercasePredecessor,
            selfPredecessor,
            retry with { PriorOutcome = null },
            mismatchedPriorOperation,
            mismatchedPriorCommand,
            mismatchedPriorCorrelation,
            retryablePrior,
            taskValuedPrior,
            nestedPrior,
            undeclaredPriorReason,
            genericPriorReason,
            canonical with { DuplicateAttemptCount = -1 },
            legacy with { DuplicateAttemptCount = -1 },
            canonical with { WorkflowInstanceId = "workflow-alpha" },
            canonical with { WorkflowStatus = "running" },
            canonical with { WorkflowRetryCount = 1 },
            canonical with { WorkflowLastFailureCode = ChatBotMessageCodes.AuditUnavailable },
            // The same instant spelled with a non-UTC offset breaks offset-sensitive equal-revision replay comparison.
            canonical with { LastUpdatedAt = canonical.LastUpdatedAt.ToOffset(TimeSpan.FromHours(2)) },
            canonical with { LastTransition = canonical.LastTransition! with { PreEffectFailure = true } },
            canonical with { LastTransition = canonical.LastTransition! with { ReasonCode = ChatBotMessageCodes.AuditUnavailable } },
            canonical with { PriorOutcome = new() },
            canonical with { ReasonCode = ChatBotMessageCodes.AuditUnavailable },
            canonical with { SafeNextActions = [ChatBotMessageNextActions.RetryLater] },
            canonical with { NextRetryAt = canonical.LastUpdatedAt },
        })
        {
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(invalid, Token).AsTask());
            (await store.TryGetAsync(invalid.TenantId, invalid.OperationId, Token)).ShouldBeNull();
            JsonElement wire = OperationStatusHttpResults.ToJsonElement(invalid);
            wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
            wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.Dismiss);
            wire.TryGetProperty("resourceIds", out _).ShouldBeFalse();
            wire.TryGetProperty("predecessorOperationId", out _).ShouldBeFalse();
            wire.TryGetProperty("priorOutcome", out _).ShouldBeFalse();
            wire.TryGetProperty("equivalenceVersion", out _).ShouldBeFalse();
            wire.TryGetProperty("originalOperationId", out _).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowercaseTransitionCorrelationShouldFoldNormalizeReplayAndPersistValidStatus(bool sdk)
    {
        CommandOperationState received = CommandOperationContractTests.Received();
        CommandOperationTransition original = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted).Transitions[^1]
            with { CorrelationId = CommandOperationContractTests.CorrelationId.ToLowerInvariant() };
        CommandOperationResult applied = CommandOperationReducer.Apply(received, original);
        applied.Succeeded.ShouldBeTrue();
        CommandOperationState admitted = applied.State.ShouldNotBeNull();
        admitted.Transitions[^1].CorrelationId.ShouldBe(CommandOperationContractTests.CorrelationId);
        CommandOperationResult replay = CommandOperationReducer.Apply(admitted, original);
        replay.IsReplay.ShouldBeTrue();
        replay.State.ShouldBeSameAs(admitted);
        CommandOperationReducer.Apply(admitted, admitted.Transitions[^1]).IsReplay.ShouldBeTrue();
        CommandOperationResult invalid = CommandOperationReducer.Apply(received, original with { CorrelationId = "invalid-correlation" });
        invalid.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        invalid.State.ShouldBeSameAs(received);
        OperationStatusRecord status = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusUpdatePolicy.HasValidMetadata(status).ShouldBeTrue();
        IOperationStatusStore store = Store(sdk);
        await store.UpsertAsync(status, Token);
        OperationStatusRecord persisted = (await store.TryGetAsync(status.TenantId, status.OperationId, Token)).ShouldNotBeNull();
        persisted.LastTransition!.CorrelationId.ShouldBe(CommandOperationContractTests.CorrelationId);
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(persisted);
        wire.GetProperty("executionState").GetString().ShouldBe("Admitted");
        wire.GetProperty("lastTransition").GetProperty("correlationId").GetString().ShouldBe(CommandOperationContractTests.CorrelationId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalStatusShouldRejectMalformedOperationClassAndSuppressItOverHttp(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(Committed());
        foreach (string invalid in new[] { "", " ", "Command-execution", "1command", "command_execution", "command.execution", "private/class", "é", new string('a', 81) })
        {
            OperationStatusRecord malformed = original with { OperationClass = invalid };
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(malformed, Token).AsTask());
            (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBeNull();
            JsonElement wire = OperationStatusHttpResults.ToJsonElement(malformed);
            wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
            wire.GetProperty("operationClass").GetString().ShouldBe("command-execution");
            wire.TryGetProperty("lastTransition", out _).ShouldBeFalse();
        }
        OperationStatusRecord bounded = original with { OperationClass = new string('a', 80) };
        await store.UpsertAsync(bounded, Token);
        (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!.OperationClass.ShouldBe(bounded.OperationClass);
        OperationStatusHttpResults.ToJsonElement(bounded).GetProperty("operationClass").GetString().ShouldBe(bounded.OperationClass);
    }

    [Theory]
    [InlineData(CommandExecutionState.Received)]
    [InlineData(CommandExecutionState.Admitted)]
    [InlineData(CommandExecutionState.Rejected)]
    [InlineData(CommandExecutionState.Failed)]
    [InlineData(CommandExecutionState.Committed)]
    public void CanonicalStatusShouldUseFoldedExecutionAndProjectionAsAuthority(CommandExecutionState state)
    {
        CommandOperationState folded = CommandOperationContractTests.Received(2);
        if (state != CommandExecutionState.Received)
        {
            folded = CommandOperationContractTests.Advance(folded, CommandExecutionState.Admitted);
        }
        if (state is not (CommandExecutionState.Received or CommandExecutionState.Admitted))
        {
            folded = CommandOperationContractTests.Advance(folded, state, state == CommandExecutionState.Committed ? 1 : null, state == CommandExecutionState.Failed);
        }
        OperationStatusRecord record = OperationStatusRecord.FromCanonical(folded);
        OperationStatusUpdatePolicy.HasValidMetadata(record).ShouldBeTrue();
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record);
        wire.GetProperty("executionState").GetString().ShouldBe(state.ToString());
        wire.GetProperty("projectionState").GetString().ShouldBe("ProjectionPending");
        wire.GetProperty("reasonCode").GetString().ShouldBe(folded.Transitions[^1].ReasonCode);
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageCatalog.Resolve(record.ReasonCode).NextAction);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("lastTransition").TryGetProperty("actorId", out _).ShouldBeFalse();
        if (state != CommandExecutionState.Committed)
        {
            wire.TryGetProperty("committedRevision", out _).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalSnapshotsShouldRejectUnrelatedCommitRevisionOverflowAndContradictoryLifecycle(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(Committed());
        foreach (OperationStatusRecord invalid in new[]
        {
            original with { CommittedRevision = 9, LastTransition = original.LastTransition! with { CommittedRevision = 9 } },
            original with { ExpectedRevision = long.MaxValue, CommittedRevision = 0, LastTransition = original.LastTransition! with { CommittedRevision = 0 } },
            original with { LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Received },
            OperationStatusRecord.FromCanonical(CommandOperationContractTests.Received()) with { LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState.Proposed },
        })
        {
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(invalid, Token).AsTask());
            (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBeNull();
        }
        await store.UpsertAsync(original, Token);
        (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!.CommittedRevision.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PredecessorOutcomeShouldRemainImmutableFromReceivedThroughTerminalAttempt(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState original = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(CommandOperationContractTests.Received(2), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var identity = CommandOperationContractTests.Identity(Hexalith.ChatBot.Contracts.Identities.ChatBotIdentity.NewUlid(),
            createdAt: original.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: original.Identity.OperationId);
        CommandOperationState received = CommandOperationReducer.Retry(original, identity, CommandOperationContractTests.Input(), 0).State!;
        OperationStatusRecord initial = OperationStatusRecord.FromCanonical(received);
        initial.PriorOutcome.ShouldNotBeNull();
        await store.UpsertAsync(initial, Token);
        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusRecord changed = OperationStatusUpdatePolicy.Snapshot(next);
        changed.PriorOutcome!.CorrelationId = Hexalith.ChatBot.Contracts.Identities.ChatBotIdentity.NewUlid();
        foreach (OperationStatusRecord invalid in new[] { next with { PriorOutcome = null }, changed })
        {
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(invalid, Token).AsTask());
            OperationStatusRecord persisted = (await store.TryGetAsync(initial.TenantId, initial.OperationId, Token))!;
            persisted.CanonicalRevision.ShouldBe(0);
            JsonSerializer.Serialize(persisted.PriorOutcome).ShouldBe(JsonSerializer.Serialize(initial.PriorOutcome));
        }
        await store.UpsertAsync(next, Token);
        await store.UpsertAsync(OperationStatusRecord.FromCanonical(CommandOperationContractTests.Advance(admitted, CommandExecutionState.Failed,
            preEffectFailure: true)), Token);
        OperationStatusRecord terminal = (await store.TryGetAsync(initial.TenantId, initial.OperationId, Token))!;
        terminal.ExecutionState.ShouldBe(CommandExecutionState.Failed);
        JsonSerializer.Serialize(terminal.PriorOutcome).ShouldBe(JsonSerializer.Serialize(initial.PriorOutcome));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalStatusShouldRejectUnboundedOrMalformedMetadataBeforePersistingOrExposingIt(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(Committed());
        foreach (string invalid in new[] { "private value", "private/path", "é", new string('x', 241) })
        {
            foreach (OperationStatusRecord malformed in new[]
            {
                original with { ResourceIds = [invalid] },
                original with { LastTransition = original.LastTransition! with { ActorId = invalid } },
            })
            {
                await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(malformed, Token).AsTask());
                (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBeNull();
                JsonElement wire = OperationStatusHttpResults.ToJsonElement(malformed);
                wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
                wire.TryGetProperty("resourceIds", out _).ShouldBeFalse();
                wire.TryGetProperty("lastTransition", out _).ShouldBeFalse();
            }
        }
    }

    [Theory]
    [InlineData(ChatBotMessageCodes.AuditUnavailable)]
    [InlineData(ChatBotMessageCodes.DependencyDegraded)]
    public void CanonicalRetryShouldRemainClosedUntilProfileApprovalWhileLegacySchedulingRemainsCompatible(string reasonCode)
    {
        CommandOperationState admitted = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Received(2), CommandExecutionState.Admitted);
        CommandOperationResult failure = CommandOperationReducer.Transition(admitted, admitted.Revision, CommandExecutionState.Failed,
            "actor-alpha", admitted.Transitions[^1].OccurredAt.AddSeconds(1), reasonCode,
            CommandOperationContractTests.CorrelationId, preEffectFailure: true);
        failure.Succeeded.ShouldBeTrue();
        CommandOperationState failed = failure.State.ShouldNotBeNull();
        failed.RetryEligible.ShouldBeTrue();
        OperationStatusRecord canonical = OperationStatusRecord.FromCanonical(failed);
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(canonical, canonical.LastUpdatedAt);
        wire.GetProperty("executionState").GetString().ShouldBe("Failed");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("hasPartialOutputs").GetBoolean().ShouldBeFalse();
        wire.TryGetProperty("nextRetryAt", out _).ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.None);
        canonical.SafeNextActions.ShouldBe([ChatBotMessageNextActions.RetryLater]);
        OperationStatusRecord legacy = Legacy() with
        {
            RetryCount = 1, MaxAttempts = 2, ReasonCode = reasonCode,
            SafeNextActions = [ChatBotMessageNextActions.RetryLater], NextRetryAt = failed.Transitions[^1].OccurredAt,
        };
        JsonElement scheduled = OperationStatusHttpResults.ToJsonElement(legacy, legacy.NextRetryAt);
        scheduled.GetProperty("retryEligible").GetBoolean().ShouldBeTrue();
        scheduled.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
        JsonElement exhausted = OperationStatusHttpResults.ToJsonElement(legacy with { RetryCount = 2 }, legacy.NextRetryAt);
        exhausted.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        exhausted.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.RetryLater);
    }

    [Theory]
    [InlineData(ChatBotMessageCodes.ApprovalRequired, ChatBotMessageNextActions.Escalate)]
    [InlineData(ChatBotMessageCodes.CommandContractInvalid, ChatBotMessageNextActions.CorrectRequest)]
    public void CanonicalNonRetrySafeNextActionsShouldBePreservedAtWireBoundary(string reasonCode, string expectedAction)
    {
        CommandOperationState admitted = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Received(2), CommandExecutionState.Admitted);
        CommandOperationResult rejected = CommandOperationReducer.Transition(admitted, admitted.Revision, CommandExecutionState.Rejected,
            "actor-alpha", admitted.Transitions[^1].OccurredAt.AddSeconds(1), reasonCode,
            CommandOperationContractTests.CorrelationId);
        rejected.Succeeded.ShouldBeTrue();
        OperationStatusRecord canonical = OperationStatusRecord.FromCanonical(rejected.State.ShouldNotBeNull());

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(canonical, canonical.LastUpdatedAt);

        wire.GetProperty("executionState").GetString().ShouldBe("Rejected");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(expectedAction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MutableInputOrReadArraysShouldNotChangeStoredIdentity(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(Committed()) with { PartialOutputCodes = ["partial:alpha"] };
        await store.UpsertAsync(original, Token);
        original.ResourceIds![0] = "changed-before-read";
        original.SafeNextActions[0] = ChatBotMessageNextActions.RetryLater;
        original.PartialOutputCodes![0] = "changed-before-read";
        OperationStatusRecord read = (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!;
        read.ResourceIds.ShouldBe(["resource-alpha"]);
        read.SafeNextActions.ShouldBe([ChatBotMessageNextActions.None]);
        read.PartialOutputCodes.ShouldBe(["partial:alpha"]);
        read.ResourceIds![0] = "changed-after-read";
        read.SafeNextActions[0] = ChatBotMessageNextActions.RetryLater;
        read.PartialOutputCodes![0] = "changed-after-read";
        OperationStatusRecord persisted = (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!;
        persisted.ResourceIds.ShouldBe(["resource-alpha"]);
        persisted.SafeNextActions.ShouldBe([ChatBotMessageNextActions.None]);
        persisted.PartialOutputCodes.ShouldBe(["partial:alpha"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectionFactsShouldPreserveTheDistinctCommittedOutcomeReason(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState admitted = CommandOperationContractTests.Advance(CommandOperationContractTests.Received(), CommandExecutionState.Admitted);
        CommandOperationResult commit = CommandOperationReducer.Transition(admitted, admitted.Revision, CommandExecutionState.Committed,
            "actor-alpha", admitted.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.AssociationDecisionAccepted,
            CommandOperationContractTests.CorrelationId, 1);
        commit.Succeeded.ShouldBeTrue();
        CommandOperationState current = commit.State!;
        await store.UpsertAsync(OperationStatusRecord.FromCanonical(current), Token);
        foreach (CommandProjectionState projection in new[] { CommandProjectionState.ProjectionLagging, CommandProjectionState.Projected })
        {
            CommandOperationResult result = CommandOperationReducer.Project(current, current.Revision, projection, "projector",
                current.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.ProjectionRetryable, CommandOperationContractTests.CorrelationId);
            result.Succeeded.ShouldBeTrue();
            current = result.State!;
            await store.UpsertAsync(OperationStatusRecord.FromCanonical(current), Token);
            OperationStatusRecord persisted = (await store.TryGetAsync(current.Identity.TenantId, current.Identity.OperationId, Token))!;
            string expectedCompletion = projection == CommandProjectionState.Projected
                ? OperationStatusRecord.Completed
                : OperationStatusRecord.AcceptedProjectionPending;
            persisted.ProjectionState.ShouldBe(projection);
            persisted.CompletionStatus.ShouldBe(expectedCompletion);
            persisted.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationDecisionAccepted);
            persisted.TerminalReason.ShouldBe(ChatBotMessageCodes.AssociationDecisionAccepted);
            persisted.TerminalReasonCode.ShouldBe(ChatBotMessageCodes.AssociationDecisionAccepted);
            persisted.LastTransition.ShouldNotBeNull().ReasonCode.ShouldBe(ChatBotMessageCodes.ProjectionRetryable);
            JsonElement wire = OperationStatusHttpResults.ToJsonElement(persisted);
            wire.GetProperty("projectionState").GetString().ShouldBe(projection.ToString());
            wire.GetProperty("completionStatus").GetString().ShouldBe(expectedCompletion);
            wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationDecisionAccepted);
            wire.GetProperty("lastTransition").GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.ProjectionRetryable);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MutablePriorOutcomesShouldNotChangeStoredPredecessorMetadata(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState previous = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(CommandOperationContractTests.Received(2), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var identity = CommandOperationContractTests.Identity(Hexalith.ChatBot.Contracts.Identities.ChatBotIdentity.NewUlid(),
            createdAt: previous.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: previous.Identity.OperationId);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(
            CommandOperationReducer.Retry(previous, identity, CommandOperationContractTests.Input(), 0).State!);
        string retained = JsonSerializer.Serialize(original.PriorOutcome);
        await store.UpsertAsync(original, Token);
        original.PriorOutcome!.CorrelationId = "changed-before-read";
        OperationStatusRecord read = (await store.TryGetAsync(original.TenantId, original.OperationId, Token))!;
        JsonSerializer.Serialize(read.PriorOutcome).ShouldBe(retained);
        read.PriorOutcome!.OperationId = "changed-after-read";
        JsonSerializer.Serialize((await store.TryGetAsync(original.TenantId, original.OperationId, Token))!.PriorOutcome).ShouldBe(retained);

        // Legacy receipts may also retain one nested predecessor outcome.
        IOperationStatusStore legacyStore = Store(sdk);
        OperationStatusRecord legacy = Legacy() with { PriorOutcome = new()
        {
            CommandId = "prior-command", OperationId = "prior-operation", CorrelationId = "prior-correlation",
            PriorOutcome = new() { CommandId = "nested-command", OperationId = "nested-operation", CorrelationId = "nested-correlation" },
        } };
        string retainedLegacy = JsonSerializer.Serialize(legacy.PriorOutcome);
        await legacyStore.UpsertAsync(legacy, Token);
        legacy.PriorOutcome!.OperationId = "changed-before-read";
        legacy.PriorOutcome.PriorOutcome!.CorrelationId = "changed-nested-before-read";
        OperationStatusRecord legacyRead = (await legacyStore.TryGetAsync(legacy.TenantId, legacy.OperationId, Token))!;
        JsonSerializer.Serialize(legacyRead.PriorOutcome).ShouldBe(retainedLegacy);
        legacyRead.PriorOutcome!.OperationId = "changed-after-read";
        legacyRead.PriorOutcome.PriorOutcome!.CorrelationId = "changed-nested-after-read";
        JsonSerializer.Serialize((await legacyStore.TryGetAsync(legacy.TenantId, legacy.OperationId, Token))!.PriorOutcome).ShouldBe(retainedLegacy);
    }

    [Fact]
    public async Task ProductionDaprSerializerShouldPersistCommittedProjectionStatesAsWireStrings()
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState committed = Committed();
        CommandOperationState lagging = CommandOperationReducer.Project(committed, 2, CommandProjectionState.ProjectionLagging, "projector",
            committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.ProjectionRetryable, CommandOperationContractTests.CorrelationId).State!;
        OperationStatusRecord record = OperationStatusRecord.FromCanonical(lagging);
        await store.UpsertAsync(record, Token);
        string bytes = backing.StoredJson(ReadModelOperationStatusStore.KeyFor(record.TenantId, record.OperationId));
        using JsonDocument persisted = JsonDocument.Parse(bytes);
        JsonElement root = persisted.RootElement;
        root.GetProperty("executionState").ValueKind.ShouldBe(JsonValueKind.String);
        root.GetProperty("executionState").GetString().ShouldBe("Committed");
        root.GetProperty("projectionState").GetString().ShouldBe("ProjectionLagging");
        root.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
        JsonElement transition = root.GetProperty("lastTransition");
        transition.GetProperty("state").ValueKind.ShouldBe(JsonValueKind.String);
        transition.GetProperty("state").GetString().ShouldBe("Committed");
        transition.GetProperty("projectionState").GetString().ShouldBe("ProjectionLagging");
        OperationStatusRecord restored = (await store.TryGetAsync(record.TenantId, record.OperationId, Token))!;
        restored.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        restored.ProjectionState.ShouldBe(CommandProjectionState.ProjectionLagging);
        restored.CompletionStatus.ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
        restored.LastTransition!.State.ShouldBe(CommandExecutionState.Committed);
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(restored);
        wire.GetProperty("projectionState").GetString().ShouldBe("ProjectionLagging");
        wire.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
    }

    /// <summary>Valid forward catch-up jumps and additive partial outputs persist monotonically across both stores.</summary>
    [Theory]
    [InlineData("received-to-committed", false)]
    [InlineData("received-to-committed", true)]
    [InlineData("received-to-projected", false)]
    [InlineData("received-to-projected", true)]
    [InlineData("admitted-to-projected", false)]
    [InlineData("admitted-to-projected", true)]
    [InlineData("additive-partial-outputs", false)]
    [InlineData("additive-partial-outputs", true)]
    public async Task StoresShouldAcceptValidForwardCatchUpJumpsAndAdditivePartialOutputs(string jump, bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState received = CommandOperationContractTests.Received();
        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        CommandOperationState committed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1);
        CommandOperationState projected = CommandOperationReducer.Project(committed, 2, CommandProjectionState.Projected, "projector",
            committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CommandOperationContractTests.CorrelationId).State!;
        OperationStatusRecord receivedStatus = OperationStatusRecord.FromCanonical(received);
        OperationStatusRecord admittedStatus = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusRecord committedStatus = OperationStatusRecord.FromCanonical(committed);
        OperationStatusRecord projectedStatus = OperationStatusRecord.FromCanonical(projected);
        (OperationStatusRecord current, OperationStatusRecord incoming) = jump switch
        {
            "received-to-committed" => (receivedStatus, committedStatus),
            "received-to-projected" => (receivedStatus, projectedStatus),
            "admitted-to-projected" => (admittedStatus, projectedStatus),
            "additive-partial-outputs" => (committedStatus with { PartialOutputCodes = ["partial:alpha"] },
                projectedStatus with { PartialOutputCodes = ["partial:alpha", "partial:beta"] }),
            _ => throw new ArgumentOutOfRangeException(nameof(jump), jump, "Unexpected catch-up jump variant."),
        };
        await store.UpsertAsync(current, Token);
        await store.UpsertAsync(incoming, Token);
        OperationStatusRecord persisted = (await store.TryGetAsync(incoming.TenantId, incoming.OperationId, Token)).ShouldNotBeNull();
        persisted.CanonicalRevision.ShouldBe(incoming.CanonicalRevision);
        persisted.ExecutionState.ShouldBe(incoming.ExecutionState);
        persisted.ProjectionState.ShouldBe(incoming.ProjectionState);
        persisted.CompletionStatus.ShouldBe(incoming.CompletionStatus);
        persisted.PartialOutputCodes.ShouldBe(incoming.PartialOutputCodes);
        JsonSerializer.Serialize(persisted).ShouldBe(JsonSerializer.Serialize(incoming));
    }

    /// <summary>Store-level regressions and skipped fold steps conflict in both stores and leave the stored fold unchanged.</summary>
    [Theory]
    [InlineData("dropped-partial-output", false)]
    [InlineData("dropped-partial-output", true)]
    [InlineData("projection-regression", false)]
    [InlineData("projection-regression", true)]
    [InlineData("regressed-timestamp", false)]
    [InlineData("regressed-timestamp", true)]
    [InlineData("received-to-terminal", false)]
    [InlineData("received-to-terminal", true)]
    [InlineData("admitted-to-projected", false)]
    [InlineData("admitted-to-projected", true)]
    [InlineData("failed-to-committed", false)]
    [InlineData("failed-to-committed", true)]
    [InlineData("rejected-to-committed", false)]
    [InlineData("rejected-to-committed", true)]
    [InlineData("failed-higher-revision", false)]
    [InlineData("failed-higher-revision", true)]
    [InlineData("admitted-to-received", false)]
    [InlineData("admitted-to-received", true)]
    [InlineData("projected-to-lagging", false)]
    [InlineData("projected-to-lagging", true)]
    [InlineData("lagging-to-pending", false)]
    [InlineData("lagging-to-pending", true)]
    [InlineData("lagging-higher-revision", false)]
    [InlineData("lagging-higher-revision", true)]
    public async Task StoresShouldRejectRegressionsAndSkippedFoldStepsWithoutPersisting(string regression, bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState received = CommandOperationContractTests.Received();
        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        CommandOperationState committed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1);
        CommandOperationState failed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Failed);
        CommandOperationState rejected = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Rejected);
        CommandOperationState lagging = CommandOperationReducer.Project(committed, 2, CommandProjectionState.ProjectionLagging, "projector",
            committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.ProjectionRetryable, CommandOperationContractTests.CorrelationId).State!;
        CommandOperationState projected = CommandOperationReducer.Project(committed, 2, CommandProjectionState.Projected, "projector",
            committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CommandOperationContractTests.CorrelationId).State!;
        static OperationStatusRecord Forge(OperationStatusRecord record, long revision, DateTimeOffset? occurredAt = null)
        {
            DateTimeOffset timestamp = occurredAt ?? record.LastUpdatedAt;
            return record with
            {
                CanonicalRevision = revision,
                LastUpdatedAt = timestamp,
                LastTransition = record.LastTransition! with { Revision = revision, OccurredAt = timestamp },
            };
        }
        OperationStatusRecord committedStatus = OperationStatusRecord.FromCanonical(committed);
        OperationStatusRecord failedStatus = OperationStatusRecord.FromCanonical(failed);
        OperationStatusRecord rejectedStatus = OperationStatusRecord.FromCanonical(rejected);
        OperationStatusRecord laggingStatus = OperationStatusRecord.FromCanonical(lagging);
        OperationStatusRecord projectedStatus = OperationStatusRecord.FromCanonical(projected);
        (OperationStatusRecord current, OperationStatusRecord incoming) = regression switch
        {
            "dropped-partial-output" => (committedStatus with { PartialOutputCodes = ["metadata-only"] },
                projectedStatus with { PartialOutputCodes = [] }),
            "projection-regression" => (projectedStatus, projectedStatus with
            {
                CanonicalRevision = 4, ProjectionState = CommandProjectionState.ProjectionPending,
                CompletionStatus = OperationStatusRecord.AcceptedProjectionPending, LastUpdatedAt = projectedStatus.LastUpdatedAt.AddSeconds(1),
                LastTransition = projectedStatus.LastTransition! with
                {
                    Revision = 4, ProjectionState = CommandProjectionState.ProjectionPending, OccurredAt = projectedStatus.LastUpdatedAt.AddSeconds(1),
                },
            }),
            "regressed-timestamp" => (committedStatus, projectedStatus with
            {
                LastUpdatedAt = committed.Transitions[^1].OccurredAt.AddTicks(-1),
                LastTransition = projectedStatus.LastTransition! with { OccurredAt = committed.Transitions[^1].OccurredAt.AddTicks(-1) },
            }),
            "received-to-terminal" => (Forge(OperationStatusRecord.FromCanonical(received), 1), failedStatus),
            "admitted-to-projected" => (Forge(OperationStatusRecord.FromCanonical(admitted), 2), projectedStatus),
            "failed-to-committed" => (failedStatus, Forge(committedStatus, 3, failedStatus.LastUpdatedAt.AddSeconds(1))),
            "rejected-to-committed" => (rejectedStatus, Forge(committedStatus, 3, rejectedStatus.LastUpdatedAt.AddSeconds(1))),
            "failed-higher-revision" => (failedStatus, Forge(failedStatus, 3, failedStatus.LastUpdatedAt.AddSeconds(1))),
            "admitted-to-received" => (OperationStatusRecord.FromCanonical(admitted),
                Forge(OperationStatusRecord.FromCanonical(received), 2, admitted.Transitions[^1].OccurredAt.AddSeconds(1))),
            "projected-to-lagging" => (projectedStatus, Forge(laggingStatus, 4, projectedStatus.LastUpdatedAt.AddSeconds(1))),
            "lagging-to-pending" => (laggingStatus, Forge(committedStatus, 4, laggingStatus.LastUpdatedAt.AddSeconds(1))),
            "lagging-higher-revision" => (laggingStatus, Forge(laggingStatus, 4, laggingStatus.LastUpdatedAt.AddSeconds(1))),
            _ => throw new ArgumentOutOfRangeException(nameof(regression), regression, "Unexpected regression variant."),
        };
        OperationStatusUpdatePolicy.HasValidMetadata(current).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(incoming).ShouldBeTrue();
        await store.UpsertAsync(current, Token);
        string retained = JsonSerializer.Serialize(await store.TryGetAsync(current.TenantId, current.OperationId, Token));
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(incoming, Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(current.TenantId, current.OperationId, Token)).ShouldBe(retained);
    }

    /// <summary>Per-state canonical invariants reject a snapshot before either store persists it.</summary>
    [Theory]
    [InlineData("audit-status", false)]
    [InlineData("audit-status", true)]
    [InlineData("failure-reason", false)]
    [InlineData("failure-reason", true)]
    [InlineData("missing-failure-reason", false)]
    [InlineData("missing-failure-reason", true)]
    [InlineData("max-attempts", false)]
    [InlineData("max-attempts", true)]
    [InlineData("retry-count", false)]
    [InlineData("retry-count", true)]
    [InlineData("negative-retry-count", false)]
    [InlineData("negative-retry-count", true)]
    [InlineData("minimum-revision", false)]
    [InlineData("minimum-revision", true)]
    [InlineData("projected-minimum-revision", false)]
    [InlineData("projected-minimum-revision", true)]
    [InlineData("null-actions", false)]
    [InlineData("null-actions", true)]
    [InlineData("legacy-null-actions", false)]
    [InlineData("legacy-null-actions", true)]
    [InlineData("terminal-reason", false)]
    [InlineData("terminal-reason", true)]
    [InlineData("projection-completion", false)]
    [InlineData("projection-completion", true)]
    [InlineData("lagging-completion", false)]
    [InlineData("lagging-completion", true)]
    [InlineData("pending-completion", false)]
    [InlineData("pending-completion", true)]
    [InlineData("incorrect-safe-actions", false)]
    [InlineData("incorrect-safe-actions", true)]
    public async Task CanonicalPerStateInvariantsShouldRejectBeforePersisting(string invariant, bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState admitted = CommandOperationContractTests.Advance(CommandOperationContractTests.Received(), CommandExecutionState.Admitted);
        CommandOperationState committedState = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1);
        OperationStatusRecord committed = OperationStatusRecord.FromCanonical(committedState);
        OperationStatusRecord failed = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Advance(admitted, CommandExecutionState.Failed));
        OperationStatusRecord admittedStatus = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusRecord lagging = OperationStatusRecord.FromCanonical(CommandOperationReducer.Project(
            committedState, 2, CommandProjectionState.ProjectionLagging, "projector",
            CommandOperationContractTests.CreatedAt.AddMinutes(1), ChatBotMessageCodes.ProjectionRetryable, CommandOperationContractTests.CorrelationId).State!);
        OperationStatusRecord projected = OperationStatusRecord.FromCanonical(CommandOperationReducer.Project(
            committedState, 2, CommandProjectionState.Projected, "projector",
            CommandOperationContractTests.CreatedAt.AddMinutes(1), ChatBotMessageCodes.CommandAccepted, CommandOperationContractTests.CorrelationId).State!);
        OperationStatusUpdatePolicy.HasValidMetadata(committed).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(failed).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(lagging).ShouldBeTrue();
        OperationStatusUpdatePolicy.HasValidMetadata(projected).ShouldBeTrue();
        OperationStatusRecord invalid = invariant switch
        {
            "audit-status" => committed with { AuditStatus = OperationStatusRecord.AuditReconciling },
            "failure-reason" => committed with { FailureReasonCode = ChatBotMessageCodes.AuditUnavailable },
            "missing-failure-reason" => failed with { FailureReasonCode = null },
            "max-attempts" => committed with { MaxAttempts = 0 },
            "retry-count" => committed with { RetryCount = 1 },
            "negative-retry-count" => committed with { RetryCount = -1 },
            "minimum-revision" => admittedStatus with { CanonicalRevision = 0, LastTransition = admittedStatus.LastTransition! with { Revision = 0 } },
            "projected-minimum-revision" => projected with { CanonicalRevision = 2, LastTransition = projected.LastTransition! with { Revision = 2 } },
            "null-actions" => committed with { SafeNextActions = null! },
            "terminal-reason" => projected with { TerminalReasonCode = null },
            "projection-completion" => projected with { CompletionStatus = OperationStatusRecord.AcceptedProjectionPending },
            "lagging-completion" => lagging with { CompletionStatus = OperationStatusRecord.Completed },
            "pending-completion" => committed with { CompletionStatus = OperationStatusRecord.Completed },
            "incorrect-safe-actions" => projected with { SafeNextActions = [ChatBotMessageNextActions.RetryLater] },
            "legacy-null-actions" => Legacy() with { SafeNextActions = null! },
            _ => throw new ArgumentOutOfRangeException(nameof(invariant), invariant, "Unexpected invariant variant."),
        };
        OperationStatusUpdatePolicy.HasValidMetadata(invalid).ShouldBeFalse();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(invalid, Token).AsTask());
        (await store.TryGetAsync(invalid.TenantId, invalid.OperationId, Token)).ShouldBeNull();
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(invalid);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.Failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersistedNullSafeActionsShouldRejectAValidUpdateAndFailClosedOnRead(bool canonical)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        OperationStatusRecord valid = canonical ? OperationStatusRecord.FromCanonical(Committed()) : Legacy();
        string key = ReadModelOperationStatusStore.KeyFor(valid.TenantId, valid.OperationId);
        using JsonDocument persisted = JsonSerializer.SerializeToDocument(valid with { SafeNextActions = null! }, JsonSerializerOptions.Web);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, persisted, string.Empty, Token)).ShouldBeTrue();
        string bytes = backing.StoredJson(key);
        bytes.ShouldContain("\"safeNextActions\":null");
        OperationStatusRecord corrupt = (await store.TryGetAsync(valid.TenantId, valid.OperationId, Token)).ShouldNotBeNull();
        corrupt.SafeNextActions.ShouldBeNull();
        OperationStatusHttpResults.ToJsonElement(corrupt).GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);

        OperationStatusUpdatePolicy.HasValidMetadata(valid).ShouldBeTrue();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(valid, Token).AsTask());
        backing.StoredJson(key).ShouldBe(bytes);
    }

    /// <summary>Both stores enforce the same nonblank key contract on every read and atomic update.</summary>
    [Theory]
    [InlineData("", "01ARZ3NDEKTSV4RRFFQ69G5FAV", false)]
    [InlineData(" ", "01ARZ3NDEKTSV4RRFFQ69G5FAV", false)]
    [InlineData("tenant-alpha", "", false)]
    [InlineData("tenant-alpha", " ", false)]
    [InlineData("", "01ARZ3NDEKTSV4RRFFQ69G5FAV", true)]
    [InlineData(" ", "01ARZ3NDEKTSV4RRFFQ69G5FAV", true)]
    [InlineData("tenant-alpha", "", true)]
    [InlineData("tenant-alpha", " ", true)]
    public async Task StoresShouldRejectBlankKeysOnReadsAndUpdates(string tenantId, string operationId, bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        await Should.ThrowAsync<ArgumentException>(() => store.TryGetAsync(tenantId, operationId, Token).AsTask());
        await Should.ThrowAsync<ArgumentException>(() => store.UpdateAsync(tenantId, operationId, _ => Legacy(), Token).AsTask());
        await Should.ThrowAsync<ArgumentException>(() => store.UpdateAsync(tenantId, operationId, Legacy().CorrelationId, _ => Legacy(), Token).AsTask());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReorderedAndEquivalentDuplicateUpdatesShouldPreserveCanonicalFoldAndOriginalMetadata(bool sdk)
    {
        AtomicOperationStatusReadModelStore? backing = sdk ? new() : null;
        IOperationStatusStore store = backing is null ? new InMemoryOperationStatusStore() : new ReadModelOperationStatusStore(backing);
        OperationStatusRecord old = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Received());
        OperationStatusRecord winner = OperationStatusRecord.FromCanonical(Committed());
        await store.UpsertAsync(winner, Token);
        backing?.ConditionalSaveCalls.ShouldBe(1);
        await store.UpsertAsync(old, Token);
        backing?.ConditionalSaveCalls.ShouldBe(1);
        await store.UpsertAsync(winner with { ResourceIds = winner.ResourceIds!.ToArray(), SafeNextActions = winner.SafeNextActions.ToArray() }, Token);
        backing?.ConditionalSaveCalls.ShouldBe(1);
        OperationStatusRecord actual = (await store.TryGetAsync(winner.TenantId, winner.OperationId, Token))!;
        actual.CanonicalRevision.ShouldBe(2);
        actual.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        actual.CommittedRevision.ShouldBe(1);
        actual.Origin.ShouldBe("api");
        actual.CorrelationId.ShouldBe(CommandOperationContractTests.CorrelationId);
        actual.CreatedAt.ShouldBe(CommandOperationContractTests.CreatedAt);
        actual.ResourceIds.ShouldBe(["resource-alpha"]);
        actual.CompletionStatus.ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EqualRevisionWithCompetingSemanticsShouldConflictWithoutReplacingWinner(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState admitted = CommandOperationContractTests.Advance(CommandOperationContractTests.Received(), CommandExecutionState.Admitted);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(
            CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1));
        OperationStatusRecord competing = OperationStatusRecord.FromCanonical(
            CommandOperationContractTests.Advance(admitted, CommandExecutionState.Rejected));
        OperationStatusUpdatePolicy.HasValidMetadata(competing).ShouldBeTrue();
        competing.CanonicalRevision.ShouldBe(original.CanonicalRevision);
        await store.UpsertAsync(original, Token);
        string retained = JsonSerializer.Serialize(original);
        OperationStatusUpdateConflictException exception = await Should.ThrowAsync<OperationStatusUpdateConflictException>(
            () => store.UpsertAsync(competing, Token).AsTask());
        exception.Message.ShouldBe("operation_status_conflict");
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retained);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalIdentityFieldsAndGuardShouldNeverDrift(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState received = CommandOperationContractTests.Received();
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(received);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted));
        await store.UpsertAsync(original, Token);
        string retained = JsonSerializer.Serialize(original);
        DateTimeOffset shiftedCreation = original.AcceptedAt.AddTicks(1);
        OperationStatusRecord[] candidates =
        [
            next with { Origin = "ui" },
            next with { ResourceIds = ["resource-beta"] },
            next with { CreatedAt = shiftedCreation, AcceptedAt = shiftedCreation },
            next with { CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX" },
            next with { OperationClass = "other" },
            next with { ExpectedRevision = 1 },
            next with { MaxAttempts = 2 },
            Legacy(),
        ];
        foreach (OperationStatusRecord candidate in candidates)
        {
            OperationStatusUpdatePolicy.HasValidMetadata(candidate).ShouldBeTrue();
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(candidate, Token).AsTask());
            JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retained);
        }

        await store.UpsertAsync(next, Token);
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(next));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyStatusShouldRejectCommandDriftAndCanonicalReplacement(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        OperationStatusRecord original = Legacy();
        await store.UpsertAsync(original, Token);
        string retained = JsonSerializer.Serialize(original);
        foreach (OperationStatusRecord candidate in new[]
        {
            // Canonical snapshots require CommandId == OperationId. Legacy receipts can express command-only drift.
            original with { CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAX" },
            OperationStatusRecord.FromCanonical(CommandOperationContractTests.Received()),
        })
        {
            OperationStatusUpdatePolicy.HasValidMetadata(candidate).ShouldBeTrue();
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(candidate, Token).AsTask());
            JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retained);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HigherRevisionShouldPreserveTerminalOutcomeAndCommittedFields(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState admitted = CommandOperationContractTests.Advance(RetriedAttempt(), CommandExecutionState.Admitted);
        CommandOperationState committed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(committed) with { DuplicateAttemptCount = 2 };
        await store.UpsertAsync(original, Token);
        string retained = JsonSerializer.Serialize(original);
        CommandOperationState projected = CommandOperationReducer.Project(committed, committed.Revision, CommandProjectionState.Projected,
            "projector", original.LastUpdatedAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, original.CorrelationId).State.ShouldNotBeNull();
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(projected) with { DuplicateAttemptCount = 2 };
        OperationStatusRecord rollback = OperationStatusRecord.FromCanonical(admitted) with
        {
            CanonicalRevision = next.CanonicalRevision, LastUpdatedAt = next.LastUpdatedAt, DuplicateAttemptCount = 2,
            LastTransition = admitted.Transitions[^1] with { Revision = projected.Revision, OccurredAt = next.LastUpdatedAt },
        };
        OperationStatusRecord changedPrior = OperationStatusUpdatePolicy.Snapshot(next);
        changedPrior.PriorOutcome!.CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        foreach (OperationStatusRecord candidate in new[]
        {
            rollback,
            next with { ExpectedRevision = 8, CommittedRevision = 9, LastTransition = next.LastTransition! with { CommittedRevision = 9 } },
            next with { ReasonCode = ChatBotMessageCodes.AuditUnavailable, TerminalReason = ChatBotMessageCodes.AuditUnavailable,
                TerminalReasonCode = ChatBotMessageCodes.AuditUnavailable,
                SafeNextActions = [ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.AuditUnavailable).NextAction] },
            changedPrior,
            next with { OwnerRole = "reviewer" },
            next with { DuplicateSafetyNote = "changed safety note" },
            next with { DuplicateAttemptCount = 1 },
        })
        {
            OperationStatusUpdatePolicy.HasValidMetadata(candidate).ShouldBeTrue();
            await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(candidate, Token).AsTask());
            JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retained);
        }

        await store.UpsertAsync(next, Token);
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(next));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThirdAttemptChainShouldPersistAdvanceAndRejectOriginalOperationIdDrift(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState received = ThirdAttempt();
        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        CommandOperationState committed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Committed, 1);
        CommandOperationState projected = CommandOperationReducer.Project(committed, committed.Revision, CommandProjectionState.Projected,
            "projector", committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, committed.Identity.CorrelationId).State.ShouldNotBeNull();

        foreach (CommandOperationState step in new[] { received, admitted, committed })
        {
            OperationStatusRecord record = OperationStatusRecord.FromCanonical(step);
            await store.UpsertAsync(record, Token);
            OperationStatusRecord persisted = (await store.TryGetAsync(record.TenantId, record.OperationId, Token)).ShouldNotBeNull();
            persisted.OriginalOperationId.ShouldBe(CommandOperationContractTests.OperationId);
            persisted.PredecessorOperationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
            persisted.OperationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
            persisted.RetryCount.ShouldBe(2);
        }

        OperationStatusRecord currentCommitted = OperationStatusRecord.FromCanonical(committed);
        string retained = JsonSerializer.Serialize(currentCommitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(projected);
        OperationStatusRecord drifted = next with { OriginalOperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ" };
        OperationStatusUpdatePolicy.HasValidMetadata(drifted).ShouldBeTrue();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(drifted, Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(currentCommitted.TenantId, currentCommitted.OperationId, Token)).ShouldBe(retained);

        await store.UpsertAsync(next, Token);
        OperationStatusRecord finalRecord = (await store.TryGetAsync(next.TenantId, next.OperationId, Token)).ShouldNotBeNull();
        JsonSerializer.Serialize(finalRecord).ShouldBe(JsonSerializer.Serialize(next));
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(finalRecord);
        wire.GetProperty("originalOperationId").GetString().ShouldBe(CommandOperationContractTests.OperationId);
        wire.GetProperty("predecessorOperationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAX");
        wire.GetProperty("operationId").GetString().ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAY");
        wire.GetProperty("retryCount").GetInt32().ShouldBe(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("01arz3ndektsv4rrffq69g5fav")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAZ")]
    public async Task ValidCanonicalUpdateShouldNotRewriteThePersistedOriginalOperationId(string? corruptOriginalId)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState received = CommandOperationContractTests.Received();
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(received);
        OperationStatusRecord corrupted = original with { OriginalOperationId = corruptOriginalId };
        string key = ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, corrupted, string.Empty, Token)).ShouldBeTrue();
        string retained = backing.StoredJson(key);

        OperationStatusRecord persisted = (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldNotBeNull();
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(persisted);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.TryGetProperty("originalOperationId", out _).ShouldBeFalse();

        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusUpdatePolicy.HasValidMetadata(next).ShouldBeTrue();

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(next, Token).AsTask());

        backing.StoredJson(key).ShouldBe(retained);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonTerminalCanonicalUpdateShouldRejectRetryCountDrift(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState received = ThirdAttempt(maxAttempts: 4);
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(received);
        await store.UpsertAsync(original, Token);
        string retained = JsonSerializer.Serialize(original);

        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusRecord drifted = next with { RetryCount = 3 };
        OperationStatusUpdatePolicy.HasValidMetadata(drifted).ShouldBeTrue();

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(drifted, Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retained);

        await store.UpsertAsync(next, Token);
        OperationStatusRecord persisted = (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldNotBeNull();
        persisted.RetryCount.ShouldBe(2);
        persisted.ExecutionState.ShouldBe(CommandExecutionState.Admitted);
        string retainedAdmitted = JsonSerializer.Serialize(persisted);

        OperationStatusRecord staleDrifted = original with { RetryCount = 3 };
        OperationStatusUpdatePolicy.HasValidMetadata(staleDrifted).ShouldBeTrue();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(staleDrifted, Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldBe(retainedAdmitted);

        CommandOperationState thirdFailed = CommandOperationContractTests.Advance(admitted, CommandExecutionState.Failed, preEffectFailure: true);
        var fourthIdentity = CommandOperationContractTests.Identity("01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            createdAt: thirdFailed.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdFailed.Identity.OperationId);
        CommandOperationState fourthReceived = CommandOperationReducer.Retry(thirdFailed, fourthIdentity, CommandOperationContractTests.Input(), 0).State.ShouldNotBeNull();
        OperationStatusRecord fourthOriginal = OperationStatusRecord.FromCanonical(fourthReceived);
        await store.UpsertAsync(fourthOriginal, Token);
        string retainedFourth = JsonSerializer.Serialize(fourthOriginal);

        CommandOperationState fourthAdmitted = CommandOperationContractTests.Advance(fourthReceived, CommandExecutionState.Admitted);
        OperationStatusRecord downwardDrifted = OperationStatusRecord.FromCanonical(fourthAdmitted) with { RetryCount = 2 };
        OperationStatusUpdatePolicy.HasValidMetadata(downwardDrifted).ShouldBeTrue();
        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(downwardDrifted, Token).AsTask());
        JsonSerializer.Serialize(await store.TryGetAsync(fourthOriginal.TenantId, fourthOriginal.OperationId, Token)).ShouldBe(retainedFourth);
    }

    [Theory]
    [InlineData("execution-state")]
    [InlineData("projection-state")]
    [InlineData("expected-revision")]
    [InlineData("committed-revision")]
    [InlineData("last-transition")]
    [InlineData("empty-resource-ids")]
    public async Task ValidLegacyUpdateShouldNotOverwriteCorruptedPersistedHybridLegacyRecord(string variant)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        OperationStatusRecord legacy = Legacy();
        OperationStatusRecord corrupted = variant switch
        {
            "execution-state" => legacy with { ExecutionState = CommandExecutionState.Committed },
            "projection-state" => legacy with { ProjectionState = CommandProjectionState.Projected },
            "expected-revision" => legacy with { ExpectedRevision = 0 },
            "committed-revision" => legacy with { CommittedRevision = 1 },
            "last-transition" => legacy with { LastTransition = CommandOperationContractTests.Received().Transitions[^1] },
            "empty-resource-ids" => legacy with { ResourceIds = [] },
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unexpected legacy corruption variant."),
        };
        OperationStatusUpdatePolicy.HasValidMetadata(corrupted).ShouldBeFalse();
        string key = ReadModelOperationStatusStore.KeyFor(legacy.TenantId, legacy.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, corrupted, string.Empty, Token)).ShouldBeTrue();
        string retained = backing.StoredJson(key);

        OperationStatusRecord persisted = (await store.TryGetAsync(legacy.TenantId, legacy.OperationId, Token)).ShouldNotBeNull();
        OperationStatusHttpResults.ToJsonElement(persisted).GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);

        OperationStatusRecord next = legacy with { LastUpdatedAt = legacy.LastUpdatedAt.AddSeconds(5), DuplicateAttemptCount = 1 };
        OperationStatusUpdatePolicy.HasValidMetadata(next).ShouldBeTrue();

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(next, Token).AsTask());
        backing.StoredJson(key).ShouldBe(retained);

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpdateAsync(
            legacy.TenantId, legacy.OperationId, current => OperationStatusUpdatePolicy.MergeAcceptance(current, next), Token).AsTask());
        backing.StoredJson(key).ShouldBe(retained);
    }

    [Theory]
    [InlineData("retry-zero-count")]
    [InlineData("negative-retry-count")]
    [InlineData("corrupt-audit-status")]
    [InlineData("corrupt-next-retry-at")]
    public async Task ValidCanonicalUpdateShouldNotOverwriteCorruptedPersistedCanonicalRecord(string variant)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState received = variant == "retry-zero-count" ? RetriedAttempt() : CommandOperationContractTests.Received();
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(received);
        OperationStatusRecord corrupted = variant switch
        {
            "retry-zero-count" => original with { RetryCount = 0 },
            "negative-retry-count" => original with { RetryCount = -1 },
            "corrupt-audit-status" => original with { AuditStatus = "corrupt" },
            "corrupt-next-retry-at" => original with { NextRetryAt = original.AcceptedAt.AddMinutes(1) },
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unexpected canonical corruption variant."),
        };
        OperationStatusUpdatePolicy.HasValidMetadata(corrupted).ShouldBeFalse();
        string key = ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, corrupted, string.Empty, Token)).ShouldBeTrue();
        string retained = backing.StoredJson(key);

        OperationStatusRecord persisted = (await store.TryGetAsync(original.TenantId, original.OperationId, Token)).ShouldNotBeNull();
        OperationStatusHttpResults.ToJsonElement(persisted).GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);

        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(admitted);
        OperationStatusUpdatePolicy.HasValidMetadata(next).ShouldBeTrue();

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(next, Token).AsTask());

        backing.StoredJson(key).ShouldBe(retained);
    }

    [Fact]
    public async Task ValidCanonicalUpdateShouldNotRewriteThePersistedEquivalenceVersion()
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState received = CommandOperationContractTests.Received();
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(received);
        OperationStatusRecord unsupported = original with { EquivalenceVersion = "v2" };
        string key = ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, unsupported, string.Empty, Token)).ShouldBeTrue();
        string retained = backing.StoredJson(key);
        retained.ShouldContain("\"equivalenceVersion\":\"v2\"");

        CommandOperationState admitted = CommandOperationContractTests.Advance(received, CommandExecutionState.Admitted);
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(admitted);
        next.EquivalenceVersion.ShouldBe("v1");
        OperationStatusUpdatePolicy.HasValidMetadata(next).ShouldBeTrue();

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(next, Token).AsTask());

        backing.StoredJson(key).ShouldBe(retained);
    }

    [Fact]
    public async Task ValidProjectionUpdateShouldNotRewriteThePersistedCommittedRevision()
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        CommandOperationState committed = Committed();
        OperationStatusRecord original = OperationStatusRecord.FromCanonical(committed);
        // Seed existing bytes with a mismatched commit revision to keep the expected revision identical across the update.
        OperationStatusRecord inconsistent = original with
        {
            CommittedRevision = 9,
            LastTransition = original.LastTransition! with { CommittedRevision = 9 },
        };
        string key = ReadModelOperationStatusStore.KeyFor(original.TenantId, original.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, inconsistent, string.Empty, Token)).ShouldBeTrue();
        string retained = backing.StoredJson(key);
        CommandOperationState projected = CommandOperationReducer.Project(committed, committed.Revision, CommandProjectionState.Projected,
            "projector", original.LastUpdatedAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, original.CorrelationId).State.ShouldNotBeNull();
        OperationStatusRecord next = OperationStatusRecord.FromCanonical(projected);
        OperationStatusUpdatePolicy.HasValidMetadata(next).ShouldBeTrue();
        next.ExpectedRevision.ShouldBe(inconsistent.ExpectedRevision);

        await Should.ThrowAsync<OperationStatusUpdateConflictException>(() => store.UpsertAsync(next, Token).AsTask());

        backing.StoredJson(key).ShouldBe(retained);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SyntheticRevisionRaceShouldPersistExactlyOneWinningStatus(bool sdk)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(backing) : new InMemoryOperationStatusStore();
        CommandOperationState admitted = CommandOperationContractTests.Advance(CommandOperationContractTests.Received(), CommandExecutionState.Admitted);
        OperationStatusRecord first = OperationStatusRecord.FromCanonical(admitted);
        await store.UpsertAsync(first, Token);
        OperationStatusRecord committed = OperationStatusRecord.FromCanonical(Committed());
        OperationStatusRecord rejected = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Advance(admitted, CommandExecutionState.Rejected));
        backing.RaceNextPair = sdk;
        using Barrier workersReady = new(2);
        int entered = 0;
        Task<bool> Write(OperationStatusRecord record) => Task.Run(async () =>
        {
            Interlocked.Increment(ref entered);
            workersReady.SignalAndWait(Token);
            try
            {
                await store.UpsertAsync(record, Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationStatusUpdateConflictException)
            {
                return false;
            }
        }, Token);
        bool[] results = await Task.WhenAll(Write(committed), Write(rejected));
        entered.ShouldBe(2);
        results.Count(success => success).ShouldBe(1);
        OperationStatusRecord actual = (await store.TryGetAsync(first.TenantId, first.OperationId, Token))!;
        actual.CanonicalRevision.ShouldBe(2);
        string winningEndState = JsonSerializer.Serialize(results[0] ? committed : rejected);
        JsonSerializer.Serialize(actual).ShouldBe(winningEndState);
        JsonSerializer.Serialize(await store.TryGetAsync(first.TenantId, first.OperationId, Token)).ShouldBe(winningEndState);
        if (sdk)
        {
            backing.ConditionalConflicts.ShouldBe(1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingCanonicalFirstInsertsShouldPersistOnlyOneInitialSnapshot(bool sdk)
    {
        using RacingOperationStatusStore store = new(sdk);
        OperationStatusRecord first = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Received());
        CommandOperationState alternative = CommandOperationReducer.Receive(CommandOperationContractTests.Identity(origin: ChatBotSurfaceOrigin.Ui),
            CommandOperationContractTests.Input(), 0).State.ShouldNotBeNull();
        OperationStatusRecord second = OperationStatusRecord.FromCanonical(alternative);
        (await store.TryGetAsync(first.TenantId, first.OperationId, Token)).ShouldBeNull();
        store.Arm();
        int absentSnapshots = 0;

        Task<bool> Write(OperationStatusRecord candidate) => Task.Run(async () =>
        {
            try
            {
                await store.UpdateAsync(candidate.TenantId, candidate.OperationId, current =>
                {
                    if (current is null)
                    {
                        Interlocked.Increment(ref absentSnapshots);
                    }
                    return candidate;
                }, Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationStatusUpdateConflictException)
            {
                return false;
            }
        }, Token);

        bool[] results = await Task.WhenAll(Write(first), Write(second));
        absentSnapshots.ShouldBe(2);
        store.CallbackCount.ShouldBe(3);
        results.Count(static success => success).ShouldBe(1);
        OperationStatusRecord winner = results[0] ? first : second;
        OperationStatusRecord persisted = (await store.TryGetAsync(winner.TenantId, winner.OperationId, Token)).ShouldNotBeNull();
        persisted.CanonicalRevision.ShouldBe(0);
        JsonSerializer.Serialize(persisted).ShouldBe(JsonSerializer.Serialize(winner));
        if (sdk)
        {
            store.ConditionalConflicts.ShouldBe(1);
        }
    }

    [Fact]
    public void CanonicalStatusShouldExposeCompleteSafeFactsAndKeepProjectionPendingSeparateFromCommit()
    {
        CommandOperationState committed = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(RetriedAttempt(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        OperationStatusRecord record = OperationStatusRecord.FromCanonical(committed) with { PartialOutputCodes = ["metadata-only"] };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, record.LastUpdatedAt);
        AssertCanonicalPendingStatus(wire);
        AssertLastTransition(wire, record.LastTransition.ShouldNotBeNull());
        record.LastTransition.ActorId.ShouldBe("actor-alpha");
        CommandOperationState projected = CommandOperationReducer.Project(committed, 2, CommandProjectionState.Projected,
            "projector", record.LastUpdatedAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CommandOperationContractTests.CorrelationId).State!;
        OperationStatusHttpResults.ToJsonElement(OperationStatusRecord.FromCanonical(projected)).GetProperty("completionStatus").GetString().ShouldBe("completed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthorizedPollingShouldReturnLatestCanonicalStatusAcrossProjectionProgress(bool sdk)
    {
        IOperationStatusStore store = Store(sdk);
        CommandOperationState committed = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(RetriedAttempt(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        OperationStatusRecord record = OperationStatusRecord.FromCanonical(committed) with { PartialOutputCodes = ["metadata-only"] };
        await store.UpsertAsync(record, Token);

        const int concurrentPollCount = 3;
        ConcurrentPollingOperationStatusStore concurrentStore = new(store, concurrentPollCount);
        TrustedAuthorityClock clock = new();
        var principal = TrustedAuthorityFixture.Principal();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        OperationStatusQueryHandler handler = new(TrustedAuthorityFixture.Resolver(principal), authorizer, store, clock);
        OperationStatusQueryHandler concurrentHandler = new(TrustedAuthorityFixture.Resolver(principal), authorizer, concurrentStore, clock);
        QueryEnvelope query = new(record.TenantId, ChatBotReadQueryTypes.Domain, record.OperationId, ChatBotReadQueryTypes.OperationStatus,
            JsonSerializer.SerializeToUtf8Bytes(new OperationStatusQuery(record.OperationId, null), JsonSerializerOptions.Web),
            record.CorrelationId, "actor-alpha");
        using CancellationTokenSource pollDeadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        pollDeadline.CancelAfter(TimeSpan.FromSeconds(10));
        Task<QueryResult> PollAsync(OperationStatusQueryHandler reader) => reader.ExecuteAsync(query, pollDeadline.Token)
            .WaitAsync(pollDeadline.Token);

        QueryResult first = await PollAsync(handler);
        QueryResult repeated = await PollAsync(handler);
        foreach (QueryResult poll in new[] { first, repeated })
        {
            poll.Success.ShouldBeTrue();
            JsonElement payload = poll.GetPayload();
            payload.GetProperty("operationId").GetString().ShouldBe(record.OperationId);
            AssertCanonicalPendingStatus(payload);
            AssertLastTransition(payload, record.LastTransition.ShouldNotBeNull());
            payload.GetRawText().ShouldBe(first.GetPayload().GetRawText());
        }
        JsonSerializer.Serialize(await store.TryGetAsync(record.TenantId, record.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(record));

        CommandOperationState state = committed;
        foreach ((CommandProjectionState next, string reason, string correlation, string completion) in new[]
        {
            (CommandProjectionState.ProjectionLagging, ChatBotMessageCodes.ProjectionRetryable,
                "01ARZ3NDEKTSV4RRFFQ69G5FAZ", OperationStatusRecord.AcceptedProjectionPending),
            (CommandProjectionState.Projected, ChatBotMessageCodes.CommandAccepted,
                "01ARZ3NDEKTSV4RRFFQ69G5FB0", OperationStatusRecord.Completed),
        })
        {
            long nextRevision = state.Revision + 1;
            state = CommandOperationReducer.Project(state, state.Revision, next, "projector",
                state.Transitions[^1].OccurredAt.AddSeconds(1), reason, correlation).State.ShouldNotBeNull();
            OperationStatusRecord advanced = OperationStatusRecord.FromCanonical(state) with { PartialOutputCodes = record.PartialOutputCodes };
            if (next == CommandProjectionState.ProjectionLagging)
            {
                // Stop the writer after it has loaded the old snapshot, but before it can commit the next one.
                TaskCompletionSource updateLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using ManualResetEventSlim allowCommit = new();
                Task update = Task.Run(() => store.UpdateAsync(record.TenantId, record.OperationId, current =>
                {
                    current.ShouldNotBeNull().CanonicalRevision.ShouldBe(record.CanonicalRevision);
                    updateLoaded.TrySetResult();
                    allowCommit.Wait(pollDeadline.Token);
                    return advanced;
                }, pollDeadline.Token).AsTask(), pollDeadline.Token);
                try
                {
                    await updateLoaded.Task.WaitAsync(pollDeadline.Token);
                    QueryResult[] concurrent = await Task.WhenAll(Enumerable.Range(0, concurrentPollCount).Select(_ => PollAsync(concurrentHandler)));
                    concurrentStore.ReadCount.ShouldBe(concurrentPollCount);
                    foreach (QueryResult duringUpdate in concurrent)
                    {
                        duringUpdate.Success.ShouldBeTrue();
                        duringUpdate.GetPayload().GetRawText().ShouldBe(first.GetPayload().GetRawText());
                    }
                }
                finally
                {
                    allowCommit.Set();
                    await update.ConfigureAwait(true);
                }
            }
            else
            {
                await store.UpsertAsync(advanced, Token);
            }

            QueryResult poll = await PollAsync(handler);
            poll.Success.ShouldBeTrue();
            JsonElement payload = poll.GetPayload();
            payload.GetProperty("operationId").GetString().ShouldBe(record.OperationId);
            payload.GetProperty("correlationId").GetString().ShouldBe(record.CorrelationId);
            payload.GetProperty("executionState").GetString().ShouldBe("Committed");
            payload.GetProperty("projectionState").GetString().ShouldBe(next.ToString());
            payload.GetProperty("canonicalRevision").GetInt64().ShouldBe(nextRevision);
            payload.GetProperty("committedRevision").GetInt64().ShouldBe(record.CommittedRevision.GetValueOrDefault());
            payload.GetProperty("terminalReason").GetString().ShouldBe(record.TerminalReason);
            payload.GetProperty("completionStatus").GetString().ShouldBe(completion);
            AssertLastTransition(payload, state.Transitions[^1]);
            JsonSerializer.Serialize(await store.TryGetAsync(record.TenantId, record.OperationId, Token)).ShouldBe(JsonSerializer.Serialize(advanced));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PollingShouldSkipWorkflowReadForMalformedCanonicalOrHybridStatus(bool hybrid)
    {
        AtomicOperationStatusReadModelStore backing = new();
        IOperationStatusStore store = new ReadModelOperationStatusStore(backing);
        OperationStatusRecord canonical = OperationStatusRecord.FromCanonical(CommandOperationContractTests.Received());
        OperationStatusRecord corrupt = canonical with
        {
            CanonicalRevision = hybrid ? null : canonical.CanonicalRevision,
            NextRetryAt = canonical.LastUpdatedAt,
            WorkflowInstanceId = canonical.OperationId,
        };
        string key = ReadModelOperationStatusStore.KeyFor(corrupt.TenantId, corrupt.OperationId);
        (await backing.TrySaveAsync(ChatBotReadModelStoreNames.StateStoreName, key, corrupt, string.Empty, Token)).ShouldBeTrue();
        string persisted = backing.StoredJson(key);

        TrustedAuthorityClock clock = new();
        var principal = TrustedAuthorityFixture.Principal();
        var authorizer = TrustedAuthorityFixture.Authorizer(clock, new SyntheticOwnerAuthorityProvider(clock));
        AuthoritativeRecordingWorkflowRuntime workflowRuntime = new();
        OperationStatusQueryHandler handler = new(TrustedAuthorityFixture.Resolver(principal), authorizer, store, clock, workflowRuntime);
        QueryEnvelope query = new(corrupt.TenantId, ChatBotReadQueryTypes.Domain, corrupt.OperationId, ChatBotReadQueryTypes.OperationStatus,
            JsonSerializer.SerializeToUtf8Bytes(new OperationStatusQuery(corrupt.OperationId, null), JsonSerializerOptions.Web),
            corrupt.CorrelationId, "actor-alpha");

        QueryResult poll = await handler.ExecuteAsync(query, Token);
        poll.Success.ShouldBeTrue();
        workflowRuntime.ReadProgressCalls.ShouldBe(0);
        JsonElement payload = poll.GetPayload();
        payload.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        payload.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        payload.TryGetProperty("nextRetryAt", out _).ShouldBeFalse();
        payload.TryGetProperty("workflowInstanceId", out _).ShouldBeFalse();
        payload.TryGetProperty("canonicalRevision", out _).ShouldBeFalse();
        backing.StoredJson(key).ShouldBe(persisted);
    }

    private static void AssertCanonicalPendingStatus(JsonElement wire)
    {
        wire.GetProperty("executionState").GetString().ShouldBe("Committed");
        wire.GetProperty("projectionState").GetString().ShouldBe("ProjectionPending");
        wire.GetProperty("completionStatus").GetString().ShouldBe("accepted-projection-pending");
        wire.GetProperty("canonicalRevision").GetInt64().ShouldBe(2);
        wire.GetProperty("expectedRevision").GetInt64().ShouldBe(0);
        wire.GetProperty("committedRevision").GetInt64().ShouldBe(1);
        wire.GetProperty("origin").GetString().ShouldBe("api");
        wire.GetProperty("resourceIds").EnumerateArray().Single().GetString().ShouldBe("resource-alpha");
        DateTimeOffset createdAt = wire.GetProperty("createdAt").GetDateTimeOffset();
        createdAt.ShouldBe(CommandOperationContractTests.CreatedAt.AddSeconds(3));
        createdAt.Offset.ShouldBe(TimeSpan.Zero);
        wire.GetProperty("equivalenceVersion").GetString().ShouldBe("v1");
        wire.GetProperty("originalOperationId").GetString().ShouldBe(CommandOperationContractTests.OperationId);
        wire.GetProperty("predecessorOperationId").GetString().ShouldBe(CommandOperationContractTests.OperationId);
        wire.GetProperty("maxAttempts").GetInt32().ShouldBe(2);
        wire.GetProperty("retryCount").GetInt32().ShouldBe(1);
        wire.GetProperty("hasPartialOutputs").GetBoolean().ShouldBeTrue();
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.CommandAccepted);
        wire.GetProperty("correlationId").GetString().ShouldBe(CommandOperationContractTests.CorrelationId);
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.None);
        wire.GetProperty("terminalReason").GetString().ShouldBe(ChatBotMessageCodes.CommandAccepted);
        wire.GetProperty("terminalReasonCode").GetString().ShouldBe(ChatBotMessageCodes.CommandAccepted);
        JsonElement previous = wire.GetProperty("priorOutcome");
        previous.GetProperty("operationId").GetString().ShouldBe(CommandOperationContractTests.OperationId);
        previous.GetProperty("correlationId").GetString().ShouldBe(CommandOperationContractTests.CorrelationId);
        previous.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        previous.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        previous.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
    }

    private static void AssertLastTransition(JsonElement wire, CommandOperationTransition expected)
    {
        JsonElement fact = wire.GetProperty("lastTransition");
        fact.TryGetProperty("actorId", out _).ShouldBeFalse();
        fact.GetProperty("revision").GetInt64().ShouldBe(expected.Revision);
        fact.GetProperty("state").GetString().ShouldBe(expected.State.ToString());
        fact.GetProperty("projectionState").GetString().ShouldBe(expected.ProjectionState.ToString());
        DateTimeOffset occurredAt = fact.GetProperty("occurredAt").GetDateTimeOffset();
        occurredAt.ShouldBe(expected.OccurredAt);
        occurredAt.Offset.ShouldBe(TimeSpan.Zero);
        fact.GetProperty("reasonCode").GetString().ShouldBe(expected.ReasonCode);
        fact.GetProperty("correlationId").GetString().ShouldBe(expected.CorrelationId);
    }

    [Theory]
    [InlineData("private-completion", "committed", "committed", false)]
    [InlineData("accepted-projection-pending", "private-audit", "reconciling", false)]
    [InlineData("0", "1", "reconciling", false)]
    [InlineData("private-completion", "committed", "committed", true)]
    [InlineData("accepted-projection-pending", "private-audit", "reconciling", true)]
    [InlineData("0", "1", "reconciling", true)]
    public void UnknownPersistedStatusShouldReturnGenericDenial(string completion, string audit, string expectedAudit, bool canonical)
    {
        OperationStatusRecord record = canonical
            ? OperationStatusRecord.FromCanonical(Committed()) with
            {
                CompletionStatus = completion,
                AuditStatus = audit,
                ResourceIds = ["private-resource"],
            }
            : Legacy() with
            {
                CompletionStatus = completion,
                AuditStatus = audit,
                DuplicateSafetyNote = "private-note",
            };
        if (!canonical)
        {
            // Keep metadata validation passing on legacy rows so knownCompletion and knownAudit are isolated.
            OperationStatusUpdatePolicy.HasValidMetadata(record).ShouldBeTrue();
        }
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record);
        wire.GetProperty("operationId").GetString().ShouldBe(record.OperationId);
        wire.GetProperty("completionStatus").GetString().ShouldBe("failed");
        wire.GetProperty("auditStatus").GetString().ShouldBe(expectedAudit);
        wire.GetProperty("partialOutputs").GetProperty("auditStatus").GetString().ShouldBe(expectedAudit);
        wire.GetProperty("reasonCode").GetString().ShouldBe("generic_denial");
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.Dismiss);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetRawText().ShouldNotContain("private-");
    }

    [Fact]
    public void UnknownSafeReasonShouldSuppressAllNewMetadataAndRetryPermission()
    {
        CommandOperationState committed = CommandOperationContractTests.Advance(
            CommandOperationContractTests.Advance(RetriedAttempt(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        OperationStatusRecord valid = OperationStatusRecord.FromCanonical(committed) with { PartialOutputCodes = ["metadata-only"] };
        OperationStatusUpdatePolicy.HasValidMetadata(valid).ShouldBeTrue();
        foreach (OperationStatusRecord record in new[]
        {
            valid with { ReasonCode = "private-reason" },
            valid with
            {
                ReasonCode = "private-reason", Origin = "private-origin", ResourceIds = ["private-resource"],
                LastTransition = committed.Transitions[^1] with { ActorId = "private-actor" },
            },
        })
        {
            JsonElement wire = OperationStatusHttpResults.ToJsonElement(record);
            string raw = wire.GetRawText();
            wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
            wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
            wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.Dismiss);
            wire.GetProperty("hasPartialOutputs").GetBoolean().ShouldBeFalse();
            raw.ShouldNotContain("private-");
            foreach (string suppressed in new[]
            {
                "executionState", "projectionState", "canonicalRevision", "expectedRevision", "committedRevision",
                "origin", "resourceIds", "createdAt", "equivalenceVersion", "originalOperationId",
                "predecessorOperationId", "priorOutcome", "lastTransition",
            })
            {
                wire.TryGetProperty(suppressed, out _).ShouldBeFalse();
            }
        }
    }
}
