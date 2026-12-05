using System.Text.Json;

using Hexalith.ChatBot.Contracts;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Operations;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Operations;

public sealed class CommandOperationContractTests
{
    internal const string OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    internal const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    internal static readonly DateTimeOffset CreatedAt = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    internal static CommandOperationIdentity Identity(string commandId = OperationId, ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
        string correlation = CorrelationId, DateTimeOffset? createdAt = null, string? predecessor = null, string commandType = "RecordGovernedNote")
        => new("tenant-alpha", commandId, commandType, "actor-alpha", origin, ["resource-alpha"], createdAt ?? CreatedAt,
            correlation, predecessorOperationId: predecessor);

    internal static CommandOperationState Received(int maxAttempts = 1)
        => CommandOperationReducer.Receive(Identity(), Input(), 0, maxAttempts: maxAttempts).State!;

    internal static JsonElement Input(string text = "{\"value\":1,\"other\":true}")
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    internal static CommandOperationState Advance(CommandOperationState state, CommandExecutionState target,
        long? committedRevision = null, bool preEffectFailure = false)
    {
        CommandOperationResult result = CommandOperationReducer.Transition(state, state.Revision, target, "actor-alpha",
            state.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision, preEffectFailure);
        result.Succeeded.ShouldBeTrue(result.Conflict.ToString());
        result.State.ShouldNotBeNull().ExecutionState.ShouldBe(target);
        return result.State;
    }

    [Theory]
    [InlineData("""{"value":"\uD800"}""")]
    [InlineData("""{"\uDC00":1}""")]
    public void UndecodableInputShouldReturnTypedConflictsWithoutChangingTheFold(string json)
    {
        JsonElement undecodable = Input(json);
        CommandOperationState received = Received(maxAttempts: 2);
        CommandOperationState failed = Advance(Advance(received, CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        var retryIdentity = Identity("01ARZ3NDEKTSV4RRFFQ69G5FAX",
            createdAt: failed.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: failed.Identity.OperationId);

        CommandOperationResult replay = CommandOperationReducer.Receive(Identity(), undecodable, 0, current: received);
        replay.Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        replay.State.ShouldBeSameAs(received);

        CommandOperationResult retry = CommandOperationReducer.Retry(failed, retryIdentity, undecodable, 0);
        retry.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        retry.State.ShouldBeSameAs(failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImmutableContractsShouldRoundTripWithoutDefaultingMissingOrNegativeRevision(bool webDefaults)
    {
        JsonSerializerOptions options = new(webDefaults ? JsonSerializerDefaults.Web : JsonSerializerDefaults.General);
        CommandOperationIdentity original = Identity(predecessor: "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        CommandOperationIdentity restored = JsonSerializer.Deserialize<CommandOperationIdentity>(JsonSerializer.Serialize(original, options), options).ShouldNotBeNull();
        JsonSerializer.Serialize(restored, options).ShouldBe(JsonSerializer.Serialize(original, options));
        restored.ShouldBe(original);
        restored.ResourceIds.ShouldBe(original.ResourceIds);
        Should.Throw<NotSupportedException>(() => ((IList<string>)restored.ResourceIds)[0] = "changed");
        CommandOperationConcurrency guard = new(7, "decision:alpha");
        JsonSerializer.Deserialize<CommandOperationConcurrency>(JsonSerializer.Serialize(guard, options), options).ShouldBe(guard);
        string revisionName = webDefaults ? "expectedRevision" : "ExpectedRevision";

        CommandOperationConcurrency slotlessGuard = new(0);
        string slotlessJson = JsonSerializer.Serialize(slotlessGuard, options);
        using JsonDocument slotlessDocument = JsonDocument.Parse(slotlessJson);
        slotlessDocument.RootElement.TryGetProperty(webDefaults ? "decisionSlotId" : "DecisionSlotId", out _).ShouldBeFalse();
        slotlessDocument.RootElement.GetProperty(revisionName).GetInt64().ShouldBe(0);
        JsonSerializer.Deserialize<CommandOperationConcurrency>(slotlessJson, options).ShouldBe(slotlessGuard);

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("{}", options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("{\"" + revisionName + "\":-1}", options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("{\"" + revisionName + "\":null}", options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("null", options));
        JsonSerializer.Serialize<CommandOperationConcurrency>(null!, options).ShouldBe("null");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcurrencyJsonShouldRejectUnknownDuplicateAndMalformedMembersAsJsonErrors(bool webDefaults)
    {
        JsonSerializerOptions options = new(webDefaults ? JsonSerializerDefaults.Web : JsonSerializerDefaults.General);
        string revision = webDefaults ? "expectedRevision" : "ExpectedRevision";
        string slot = webDefaults ? "decisionSlotId" : "DecisionSlotId";
        string prefix = "{\"" + revision + "\":0,";
        foreach (string suffix in new[]
        {
            "\"unknown\":true}",
            "\"\\uD800\":true}", "\"\\uDC00\":true}",
            "\"" + slot + "\":\"\\uD800\"}", "\"" + slot + "\":\"\\uDC00\"}",
            "\"" + revision + "\":1}",
            "\"" + revision.ToUpperInvariant() + "\":1}",
            "\"" + slot + "\":\"first\",\"" + slot + "\":\"second\"}",
            "\"" + slot + "\":null,\"" + slot + "\":\"second\"}",
            "\"" + slot + "\":\"\"}", "\"" + slot + "\":\" \"}",
            "\"" + slot + "\":5}", "\"" + slot + "\":{}}",
            "\"" + slot + "\":\"first\",\"" + slot.ToUpperInvariant() + "\":\"second\"}",
        })
        {
            Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>(prefix + suffix, options));
        }
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("[]", options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("{\"" + revision + "\":1.5}", options));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>("{\"" + revision + "\":\"1\"}", options));
        // The published slot is an optional string: an explicit null is malformed rather than an omitted slot.
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>(prefix + "\"" + slot + "\":null}", options));
        JsonSerializer.Deserialize<CommandOperationConcurrency>("{\"" + revision + "\":0}", options).ShouldBe(new(0));
        // The constructor now enforces the same published bounds as the live adapter, so JSON cannot bypass them.
        foreach (string rejected in new[] { "decision slot", "decision/slot", new string('s', 241) })
        {
            Should.Throw<ArgumentException>(() => new CommandOperationConcurrency(0, rejected));
            Should.Throw<JsonException>(() => JsonSerializer.Deserialize<CommandOperationConcurrency>(
                prefix + "\"" + slot + "\":" + JsonSerializer.Serialize(rejected) + "}", options));
        }
        Should.Throw<ArgumentException>(() => new CommandOperationConcurrency(0, " "));
    }

    [Fact]
    public void ConcurrencyShouldEnforcePublishedDecisionSlotBounds()
    {
        foreach (string invalid in new[] { "decision slot", "decision/slot", "decision@slot", "é", new string('s', 241) })
        {
            Should.Throw<ArgumentException>(() => new CommandOperationConcurrency(0, invalid));
        }
        foreach (string valid in new[] { "decision:alpha", "a.b_c-d:e", "D", new string('s', 240) })
        {
            new CommandOperationConcurrency(0, valid).DecisionSlotId.ShouldBe(valid);
        }
    }

    [Fact]
    public void IdentityShouldRejectMalformedCorrelationOriginVersionAndPredecessor()
    {
        CommandOperationIdentity Create(string correlation = CorrelationId, ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            string version = "v1", string? predecessor = null)
            => new("tenant", OperationId, "RecordGovernedNote", "actor", origin, ["resource"], CreatedAt, correlation,
                equivalenceVersion: version, predecessorOperationId: predecessor);
        _ = Create(predecessor: "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        foreach (string correlation in new[] { "", "not-a-ulid", "01ARZ3NDEKTSV4RRFFQ69G5FAI", "01ARZ3NDEKTSV4RRFFQ69G5FAW0" })
        {
            Should.Throw<ArgumentException>(() => Create(correlation: correlation));
        }
        Should.Throw<ArgumentException>(() => Create(origin: (ChatBotSurfaceOrigin)int.MaxValue));
        foreach (string version in new[] { "", "v2", "V1", "v1 " })
        {
            Should.Throw<ArgumentException>(() => Create(version: version));
        }
        foreach (string predecessor in new[] { "", " ", "not-a-ulid", "01ARZ3NDEKTSV4RRFFQ69G5FAI" })
        {
            Should.Throw<ArgumentException>(() => Create(predecessor: predecessor));
        }
    }

    [Theory]
    [InlineData(OperationId)]
    [InlineData("01arz3ndektsv4rrffq69g5fav")]
    public void IdentityShouldRejectItsOwnOperationAsPredecessor(string predecessor)
    {
        Should.Throw<ArgumentException>(() => Identity(predecessor: predecessor));
    }

    [Fact]
    public void IdentityShouldCompareResourceIdentitiesByValue()
    {
        CommandOperationIdentity first = Identity(predecessor: "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        CommandOperationIdentity second = new("tenant-alpha", OperationId, "RecordGovernedNote", "actor-alpha", ChatBotSurfaceOrigin.Api,
            new List<string> { "resource-alpha" }, CreatedAt.ToOffset(TimeSpan.FromHours(2)), CorrelationId.ToLowerInvariant(),
            predecessorOperationId: "01arz3ndektsv4rrffq69g5fax");
        first.ShouldBe(second);
        (first == second).ShouldBeTrue();
        first.GetHashCode().ShouldBe(second.GetHashCode());
        CommandOperationIdentity reordered = new("tenant-alpha", OperationId, "RecordGovernedNote", "actor-alpha", ChatBotSurfaceOrigin.Api,
            ["resource-beta", "resource-alpha"], CreatedAt, CorrelationId);
        CommandOperationIdentity ordered = new("tenant-alpha", OperationId, "RecordGovernedNote", "actor-alpha", ChatBotSurfaceOrigin.Api,
            ["resource-alpha", "resource-beta"], CreatedAt, CorrelationId);
        reordered.ShouldNotBe(ordered);
        Identity().ShouldNotBe(Identity(origin: ChatBotSurfaceOrigin.Ui));
        Identity().ShouldNotBe(Identity(predecessor: "01ARZ3NDEKTSV4RRFFQ69G5FAX"));
        Identity().Equals(null).ShouldBeFalse();
    }

    [Fact]
    public void IdentityShouldRejectOperationClassesOutsidePublishedTokenBounds()
    {
        foreach (string invalid in new[] { "", " ", "Command-execution", "1command", "command_execution", "command.execution", "command/class", "é", new string('a', 81) })
        {
            Should.Throw<ArgumentException>(() => new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", "actor",
                ChatBotSurfaceOrigin.Api, ["resource"], CreatedAt, CorrelationId, operationClass: invalid));
        }
        foreach (string valid in new[] { "a", "command-execution-2", new string('a', 80) })
        {
            new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", "actor", ChatBotSurfaceOrigin.Api,
                ["resource"], CreatedAt, CorrelationId, operationClass: valid).OperationClass.ShouldBe(valid);
        }
    }

    [Fact]
    public void IdentityShouldEnforcePublishedActorAndResourceMetadataBounds()
    {
        foreach (string invalid in new[] { "private value", "private/path", "é", new string('x', 241) })
        {
            Should.Throw<ArgumentException>(() => new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", invalid,
                ChatBotSurfaceOrigin.Api, ["resource"], CreatedAt, CorrelationId));
            Should.Throw<ArgumentException>(() => new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", "actor",
                ChatBotSurfaceOrigin.Api, [invalid], CreatedAt, CorrelationId));
        }
        _ = new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", "actor@example.test",
            ChatBotSurfaceOrigin.Api, ["resource"], CreatedAt, CorrelationId);
        Should.Throw<ArgumentException>(() => new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", "actor",
            ChatBotSurfaceOrigin.Api, ["actor@example.test"], CreatedAt, CorrelationId));
        _ = new CommandOperationIdentity("tenant", OperationId, "RecordGovernedNote", new string('a', 240),
            ChatBotSurfaceOrigin.Api, [new string('r', 240)], CreatedAt, CorrelationId);
    }

    [Fact]
    public void TransitionShouldRejectActorOutsidePublishedTokenBoundsWithoutChangingFold()
    {
        CommandOperationState admitted = Advance(Received(), CommandExecutionState.Admitted);
        foreach (string invalid in new[] { "private actor", "private/path", new string('a', 241) })
        {
            CommandOperationResult result = CommandOperationReducer.Transition(admitted, admitted.Revision, CommandExecutionState.Failed,
                invalid, admitted.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId);
            result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            result.State.ShouldBeSameAs(admitted);
        }
    }

    [Fact]
    public void ReceiveShouldRejectPredecessorIdentityOutsideEligibleRetry()
    {
        CommandOperationResult result = CommandOperationReducer.Receive(
            Identity(Hexalith.ChatBot.Contracts.Identities.ChatBotIdentity.NewUlid(), predecessor: OperationId), Input(), 0);
        result.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        result.State.ShouldBeNull();
    }

    [Theory]
    [InlineData(nameof(CommandOperationConflict.InvalidConcurrency), ChatBotMessageCodes.CommandContractInvalid)]
    [InlineData(nameof(CommandOperationConflict.InvalidTransition), ChatBotMessageCodes.InvalidLifecycleTransition)]
    [InlineData(nameof(CommandOperationConflict.RetryNotEligible), ChatBotMessageCodes.InvalidLifecycleTransition)]
    [InlineData(nameof(CommandOperationConflict.OperationConflict), ChatBotMessageCodes.IdempotencyConflictCommandExecution)]
    [InlineData(nameof(CommandOperationConflict.RevisionConflict), ChatBotMessageCodes.IdempotencyConflictCommandExecution)]
    [InlineData(nameof(CommandOperationConflict.DecisionConflict), ChatBotMessageCodes.IdempotencyConflictCommandExecution)]
    public void ConflictReasonShouldMapEachKindToItsCatalogCode(string kind, string expected)
    {
        CommandOperationConflict conflict = Enum.Parse<CommandOperationConflict>(kind);
        new CommandOperationResult(Received(), conflict).ReasonCode.ShouldBe(expected);
        new CommandOperationResult(null, conflict).ReasonCode.ShouldBe(expected);
        ChatBotMessageCatalog.IsKnown(expected).ShouldBeTrue();
        new CommandOperationResult(null, (CommandOperationConflict)int.MaxValue).ReasonCode.ShouldBe(ChatBotMessageCodes.GenericDenial);
        new CommandOperationResult(Received()).ReasonCode.ShouldBe(ChatBotMessageCodes.CommandAccepted);
    }

    [Fact]
    public void ReducerResultsShouldCarryTheirKindSpecificReason()
    {
        CommandOperationState current = Received();
        CommandOperationReducer.Receive(Identity(), Input(), -1, current: current).ReasonCode.ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
        CommandOperationReducer.Receive(Identity(), Input("{\"value\":2}"), 0, current: current).ReasonCode
            .ShouldBe(ChatBotMessageCodes.IdempotencyConflictCommandExecution);
        CommandOperationReducer.Transition(current, 0, CommandExecutionState.Failed, "actor", CreatedAt.AddSeconds(1),
            ChatBotMessageCodes.CommandAccepted, CorrelationId).ReasonCode.ShouldBe(ChatBotMessageCodes.InvalidLifecycleTransition);
    }

    [Fact]
    public void NonUtcSpellingOfAStoredTransitionShouldNotReplay()
    {
        CommandOperationState admitted = Advance(Received(), CommandExecutionState.Admitted);
        CommandOperationTransition stored = admitted.Transitions[^1];
        string retained = JsonSerializer.Serialize(admitted);
        CommandOperationReducer.Apply(admitted, stored).IsReplay.ShouldBeTrue();
        CommandOperationResult result = CommandOperationReducer.Apply(admitted, stored with { OccurredAt = stored.OccurredAt.ToOffset(TimeSpan.FromHours(2)) });
        result.IsReplay.ShouldBeFalse();
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        result.State.ShouldBeSameAs(admitted);
        JsonSerializer.Serialize(admitted).ShouldBe(retained);
    }

    [Theory]
    [InlineData("decision slot")]
    [InlineData("decision/slot")]
    [InlineData("decision@slot")]
    [InlineData("241-characters")]
    public void ReceiveShouldRejectDecisionSlotsOutsidePublishedBounds(string slot)
    {
        string decision = slot == "241-characters" ? new string('s', 241) : slot;
        CommandOperationResult result = CommandOperationReducer.Receive(Identity(), Input(), 0, decision);
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        result.State.ShouldBeNull();
        CommandOperationReducer.Receive(Identity(), Input(), 0, new string('s', 240)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void RetryShouldRespectAnotherOccupantOfTheInheritedDecisionSlot()
    {
        CommandOperationState original = Advance(Advance(
            CommandOperationReducer.Receive(Identity(), Input(), 0, "decision:alpha", maxAttempts: 2).State!,
            CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationIdentity retry = Identity(ChatBotIdentity.NewUlid(), createdAt: original.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: OperationId);
        CommandOperationState occupant = CommandOperationReducer.Receive(Identity(ChatBotIdentity.NewUlid()), Input(), 0, "decision:alpha").State!;
        CommandOperationResult blocked = CommandOperationReducer.Retry(original, retry, Input(), 0, occupant);
        blocked.Conflict.ShouldBe(CommandOperationConflict.DecisionConflict);
        blocked.State.ShouldBeSameAs(original);
        CommandOperationReducer.Retry(original, retry, Input(), 0, original).Succeeded.ShouldBeTrue();
        CommandOperationReducer.Retry(original, retry, Input(), 0).Succeeded.ShouldBeTrue();
        original.RetryEligible.ShouldBeTrue();
    }

    [Fact]
    public void RetryShouldTreatEveryEarlierAttemptOfTheChainAsTheInheritedDecisionSlotOccupant()
    {
        CommandOperationState first = Advance(Advance(
            CommandOperationReducer.Receive(Identity(), Input(), 0, "decision:alpha", maxAttempts: 3).State!,
            CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string secondId = ChatBotIdentity.NewUlid();
        CommandOperationState second = CommandOperationReducer.Retry(first, Identity(secondId,
            createdAt: first.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: OperationId), Input(), 0, first).State.ShouldNotBeNull();
        second = Advance(Advance(second, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationIdentity third = Identity(ChatBotIdentity.NewUlid(),
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId);
        string retained = JsonSerializer.Serialize(second);

        // The root attempt can still be recorded as the slot occupant when the third attempt is created.
        CommandOperationResult fromRoot = CommandOperationReducer.Retry(second, third, Input(), 0, first);
        fromRoot.Succeeded.ShouldBeTrue(fromRoot.Conflict.ToString());
        fromRoot.State.ShouldNotBeNull().Attempt.ShouldBe(3);
        fromRoot.State.Concurrency.DecisionSlotId.ShouldBe("decision:alpha");
        CommandOperationReducer.Retry(second, third, Input(), 0, second).Succeeded.ShouldBeTrue();

        CommandOperationState foreign = CommandOperationReducer.Receive(Identity(ChatBotIdentity.NewUlid()), Input(), 0, "decision:alpha").State!;
        CommandOperationResult blocked = CommandOperationReducer.Retry(second, third, Input(), 0, foreign);
        blocked.Conflict.ShouldBe(CommandOperationConflict.DecisionConflict);
        blocked.State.ShouldBeSameAs(second);
        JsonSerializer.Serialize(second).ShouldBe(retained);
    }

    [Fact]
    public void MaximumRevisionShouldConflictInsteadOfWrappingToANegativeRevision()
    {
        static CommandOperationState AtMaximum(CommandOperationState state)
            => state with { Transitions = Array.AsReadOnly<CommandOperationTransition>([.. state.Transitions.SkipLast(1), state.Transitions[^1] with { Revision = long.MaxValue }]) };

        CommandOperationState admitted = AtMaximum(Advance(Received(), CommandExecutionState.Admitted));
        CommandOperationState committed = AtMaximum(Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1));
        DateTimeOffset later = committed.Transitions[^1].OccurredAt.AddSeconds(1);

        CommandOperationResult transition = CommandOperationReducer.Transition(admitted, long.MaxValue, CommandExecutionState.Committed,
            "actor-alpha", later, ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision: 1);
        transition.Conflict.ShouldBe(CommandOperationConflict.RevisionConflict);
        transition.State.ShouldBeSameAs(admitted);

        CommandOperationResult projection = CommandOperationReducer.Project(committed, long.MaxValue, CommandProjectionState.Projected,
            "projector", later, ChatBotMessageCodes.CommandAccepted, CorrelationId);
        projection.Conflict.ShouldBe(CommandOperationConflict.RevisionConflict);
        projection.State.ShouldBeSameAs(committed);

        CommandOperationResult wrapped = CommandOperationReducer.Apply(admitted, new CommandOperationTransition(long.MinValue,
            CommandExecutionState.Committed, CommandProjectionState.ProjectionPending, "actor-alpha", later,
            ChatBotMessageCodes.CommandAccepted, CorrelationId, CommittedRevision: 1));
        wrapped.Conflict.ShouldBe(CommandOperationConflict.RevisionConflict);
        wrapped.State.ShouldBeSameAs(admitted);

        CommandOperationState maxExpected = Advance(
            CommandOperationReducer.Receive(Identity(), Input(), long.MaxValue).State.ShouldNotBeNull(),
            CommandExecutionState.Admitted);
        string retainedMaxExpected = JsonSerializer.Serialize(maxExpected);
        foreach (long candidateCommit in new[] { long.MinValue, 0L, long.MaxValue })
        {
            CommandOperationResult expectedOverflow = CommandOperationReducer.Transition(maxExpected, maxExpected.Revision,
                CommandExecutionState.Committed, "actor-alpha", maxExpected.Transitions[^1].OccurredAt.AddSeconds(1),
                ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision: candidateCommit);
            expectedOverflow.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            expectedOverflow.State.ShouldBeSameAs(maxExpected);
        }

        JsonSerializer.Serialize(maxExpected).ShouldBe(retainedMaxExpected);
    }

    [Fact]
    public void ThirdAttemptShouldRetainTheRootOriginalOperation()
    {
        CommandOperationState first = Advance(Advance(Received(3), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string secondId = ChatBotIdentity.NewUlid();
        CommandOperationState second = CommandOperationReducer.Retry(first, Identity(secondId,
            createdAt: first.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: OperationId), Input(), 0).State.ShouldNotBeNull();
        second = Advance(Advance(second, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationResult reuseRoot = CommandOperationReducer.Retry(second, Identity(OperationId,
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId), Input(), 0);
        reuseRoot.Succeeded.ShouldBeFalse();
        reuseRoot.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        reuseRoot.State.ShouldBeSameAs(second);
        string thirdId = ChatBotIdentity.NewUlid();
        CommandOperationState third = CommandOperationReducer.Retry(second, Identity(thirdId,
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId), Input(), 0).State.ShouldNotBeNull();
        second.OriginalOperationId.ShouldBe(OperationId);
        third.OriginalOperationId.ShouldBe(OperationId);
        third.Attempt.ShouldBe(3);
        third.Identity.PredecessorOperationId.ShouldBe(secondId);
        third.PriorOutcome.ShouldNotBeNull().OperationId.ShouldBe(secondId);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord status = Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(third);
        status.OriginalOperationId.ShouldBe(OperationId);
        status.PredecessorOperationId.ShouldBe(secondId);
        status.OperationId.ShouldBe(thirdId);
        status.RetryCount.ShouldBe(2);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(status).ShouldBeTrue();
        JsonElement wire = Hexalith.ChatBot.Server.Gateway.Status.OperationStatusHttpResults.ToJsonElement(status);
        wire.GetProperty("originalOperationId").GetString().ShouldBe(OperationId);
        wire.GetProperty("predecessorOperationId").GetString().ShouldBe(secondId);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(first).OriginalOperationId.ShouldBe(OperationId);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(second).OriginalOperationId.ShouldBe(OperationId);
    }

    [Fact]
    public void MultiHopRetryShouldRejectReusingAnyAncestorOperationId()
    {
        CommandOperationState first = Advance(Advance(Received(5), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        first.PriorOperationIds.ShouldBeNull();
        string secondId = ChatBotIdentity.NewUlid();
        CommandOperationState second = CommandOperationReducer.Retry(first, Identity(secondId,
            createdAt: first.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: OperationId), Input(), 0).State.ShouldNotBeNull();
        second.PriorOperationIds.ShouldBe([OperationId]);
        second = Advance(Advance(second, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string thirdId = ChatBotIdentity.NewUlid();
        CommandOperationState third = CommandOperationReducer.Retry(second, Identity(thirdId,
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId), Input(), 0).State.ShouldNotBeNull();
        third.PriorOperationIds.ShouldBe([OperationId, secondId]);
        third = Advance(Advance(third, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);

        foreach (string reusedId in new[] { OperationId, secondId })
        {
            CommandOperationResult reused = CommandOperationReducer.Retry(third, Identity(reusedId,
                createdAt: third.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdId), Input(), 0);
            reused.Succeeded.ShouldBeFalse();
            reused.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
            reused.State.ShouldBeSameAs(third);
        }

        string fourthId = ChatBotIdentity.NewUlid();
        CommandOperationState fourth = CommandOperationReducer.Retry(third, Identity(fourthId,
            createdAt: third.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdId), Input(), 0).State.ShouldNotBeNull();
        fourth.Attempt.ShouldBe(4);
        fourth.OriginalOperationId.ShouldBe(OperationId);
        fourth.Identity.PredecessorOperationId.ShouldBe(thirdId);
        fourth.PriorOperationIds.ShouldBe([OperationId, secondId, thirdId]);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(fourth)).ShouldBeTrue();

        fourth = Advance(Advance(fourth, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        foreach (string reusedId in new[] { OperationId, secondId, thirdId })
        {
            CommandOperationResult reused = CommandOperationReducer.Retry(fourth, Identity(reusedId,
                createdAt: fourth.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: fourthId), Input(), 0);
            reused.Succeeded.ShouldBeFalse();
            reused.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
            reused.State.ShouldBeSameAs(fourth);
        }

        string fifthId = ChatBotIdentity.NewUlid();
        CommandOperationState fifth = CommandOperationReducer.Retry(fourth, Identity(fifthId,
            createdAt: fourth.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: fourthId), Input(), 0).State.ShouldNotBeNull();
        fifth.Attempt.ShouldBe(5);
        fifth.OriginalOperationId.ShouldBe(OperationId);
        fifth.Identity.PredecessorOperationId.ShouldBe(fourthId);
        fifth.PriorOperationIds.ShouldBe([OperationId, secondId, thirdId, fourthId]);
        Should.Throw<NotSupportedException>(() => ((IList<string>)fifth.PriorOperationIds!)[0] = ChatBotIdentity.NewUlid());
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(fifth)).ShouldBeTrue();
    }

    [Fact]
    public void MultiHopRetryWithoutPriorOperationIdsShouldRejectPredecessorAndPreserveAncestors()
    {
        CommandOperationState first = Advance(Advance(Received(5), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string secondId = ChatBotIdentity.NewUlid();
        CommandOperationState second = CommandOperationReducer.Retry(first, Identity(secondId,
            createdAt: first.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: OperationId), Input(), 0).State.ShouldNotBeNull();
        second = Advance(Advance(second, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string thirdId = ChatBotIdentity.NewUlid();
        CommandOperationState third = CommandOperationReducer.Retry(second, Identity(thirdId,
            createdAt: second.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId), Input(), 0).State.ShouldNotBeNull();
        third = Advance(Advance(third, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);

        CommandOperationState legacySecond = second with { OriginalOperationId = null, PriorOperationIds = null };
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord legacySecondStatus =
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(legacySecond);
        legacySecondStatus.OriginalOperationId.ShouldBe(OperationId);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(legacySecondStatus).ShouldBeTrue();

        CommandOperationState recoveredThird = CommandOperationReducer.Retry(legacySecond, Identity(thirdId,
            createdAt: legacySecond.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: secondId), Input(), 0).State.ShouldNotBeNull();
        recoveredThird.OriginalOperationId.ShouldBe(OperationId);
        recoveredThird.PriorOperationIds.ShouldBe([OperationId, secondId]);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(recoveredThird)).ShouldBeTrue();

        CommandOperationState legacyThird = third with { PriorOperationIds = null };
        foreach (string reusedId in new[] { OperationId, secondId })
        {
            CommandOperationResult reused = CommandOperationReducer.Retry(legacyThird, Identity(reusedId,
                createdAt: legacyThird.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdId), Input(), 0);
            reused.Succeeded.ShouldBeFalse();
            reused.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
            reused.State.ShouldBeSameAs(legacyThird);
        }

        string fourthId = ChatBotIdentity.NewUlid();
        CommandOperationState fourth = CommandOperationReducer.Retry(legacyThird, Identity(fourthId,
            createdAt: legacyThird.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdId), Input(), 0).State.ShouldNotBeNull();
        fourth.OriginalOperationId.ShouldBe(OperationId);
        fourth.PriorOperationIds.ShouldBe([OperationId, secondId, thirdId]);

        CommandOperationState legacyThirdWithoutOriginal = third with { OriginalOperationId = null };
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord legacyThirdStatus =
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(legacyThirdWithoutOriginal);
        legacyThirdStatus.OriginalOperationId.ShouldBe(OperationId);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(legacyThirdStatus).ShouldBeTrue();
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(third with { OriginalOperationId = null, PriorOperationIds = null })).ShouldBeFalse();

        CommandOperationState recoveredFourth = CommandOperationReducer.Retry(legacyThirdWithoutOriginal, Identity(fourthId,
            createdAt: third.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: thirdId), Input(), 0).State.ShouldNotBeNull();
        recoveredFourth.OriginalOperationId.ShouldBe(OperationId);
        recoveredFourth.PriorOperationIds.ShouldBe([OperationId, secondId, thirdId]);
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusUpdatePolicy.HasValidMetadata(
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(recoveredFourth)).ShouldBeTrue();

        fourth = Advance(Advance(fourth, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        foreach (string reusedId in new[] { OperationId, secondId, thirdId })
        {
            CommandOperationResult reused = CommandOperationReducer.Retry(fourth, Identity(reusedId,
                createdAt: fourth.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: fourthId), Input(), 0);
            reused.Succeeded.ShouldBeFalse();
            reused.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
            reused.State.ShouldBeSameAs(fourth);
        }

        string fifthId = ChatBotIdentity.NewUlid();
        CommandOperationState fifth = CommandOperationReducer.Retry(fourth, Identity(fifthId,
            createdAt: fourth.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: fourthId), Input(), 0).State.ShouldNotBeNull();
        fifth.Attempt.ShouldBe(5);
        fifth.OriginalOperationId.ShouldBe(OperationId);
        fifth.PriorOperationIds.ShouldBe([OperationId, secondId, thirdId, fourthId]);
    }

    [Fact]
    public void CanonicalStatusMappingShouldGuardEmptyFoldsAndUnknownPriorReasons()
    {
        CommandOperationState received = Received();
        Should.Throw<ArgumentException>(() => Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(
            received with { Transitions = Array.AsReadOnly(Array.Empty<CommandOperationTransition>()) }));
        CommandOperationState retried = received with
        {
            PriorOutcome = new(OperationId, CorrelationId, CreatedAt, CommandExecutionState.Failed, "unknown-private-reason", null),
        };
        Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(retried).PriorOutcome.ShouldNotBeNull()
            .ReasonCode.ShouldBe(Hexalith.ChatBot.Client.Generated.ChatBotMessageCode.Generic_denial);
    }

    [Fact]
    public void ProjectShouldRejectNullStateBeforeExaminingRevision()
    {
        Should.Throw<ArgumentNullException>(() => CommandOperationReducer.Project(null!, null,
            CommandProjectionState.Projected, "projector", CreatedAt, ChatBotMessageCodes.CommandAccepted, CorrelationId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(3L)]
    public void ProjectionGuardShouldRejectInvalidOrMismatchedRevisionWithoutChangingFold(long? revision)
    {
        CommandOperationState committed = Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        string retained = JsonSerializer.Serialize(committed);
        CommandOperationResult result = CommandOperationReducer.Project(committed, revision, CommandProjectionState.Projected,
            "projector", committed.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId);
        result.Conflict.ShouldBe(revision is null or < 0 ? CommandOperationConflict.InvalidConcurrency : CommandOperationConflict.RevisionConflict);
        result.State.ShouldBeSameAs(committed);
        result.State!.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        result.State.ProjectionState.ShouldBe(CommandProjectionState.ProjectionPending);
        result.State.CommittedRevision.ShouldBe(1);
        JsonSerializer.Serialize(committed).ShouldBe(retained);
    }

    [Fact]
    public void EligibleRetryShouldNormalizeLowercasePredecessorIdentity()
    {
        CommandOperationState original = Advance(Advance(Received(2), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationIdentity retry = Identity(ChatBotIdentity.NewUlid(), createdAt: original.Transitions[^1].OccurredAt.AddSeconds(1),
            predecessor: OperationId.ToLowerInvariant());
        retry.PredecessorOperationId.ShouldBe(OperationId);
        CommandOperationResult result = CommandOperationReducer.Retry(original, retry, Input(), 0);
        result.Succeeded.ShouldBeTrue();
        result.State.ShouldNotBeNull().Identity.PredecessorOperationId.ShouldBe(OperationId);
        original.ExecutionState.ShouldBe(CommandExecutionState.Failed);
    }

    [Fact]
    public void IdentityShouldCopyResourcesNormalizeUtcAndRejectNonUlidCommandIds()
    {
        string[] resources = ["resource-alpha"];
        CommandOperationIdentity identity = new("tenant", OperationId, "RecordGovernedNote", "actor", ChatBotSurfaceOrigin.Ui, resources,
            CreatedAt.ToOffset(TimeSpan.FromHours(2)), CorrelationId);
        resources[0] = "changed";
        identity.ResourceIds.ShouldBe(["resource-alpha"]);
        identity.CreatedAt.Offset.ShouldBe(TimeSpan.Zero);
        identity.OperationId.ShouldBe(OperationId);
        ChatBotOperationId.TryParse("not-an-ulid", out _).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new CommandOperationIdentity("tenant", "invalid", "RecordGovernedNote", "actor", ChatBotSurfaceOrigin.Api,
            [], CreatedAt, CorrelationId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    public void MissingOrNegativeRevisionShouldFailBeforeReplay(long? revision)
    {
        CommandOperationState current = Received();
        CommandOperationResult result = CommandOperationReducer.Receive(Identity(), Input(), revision, current: current);
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        result.State.ShouldBeSameAs(current);
        Should.Throw<ArgumentOutOfRangeException>(() => new CommandOperationConcurrency(revision));
    }

    [Fact]
    public void LifetimeReplayShouldRetainOriginalOriginResourcesCreationCorrelationAndOutcome()
    {
        CommandOperationState original = Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        CommandOperationIdentity replay = Identity(origin: ChatBotSurfaceOrigin.Mcp, correlation: ChatBotIdentity.NewUlid(), createdAt: CreatedAt.AddYears(10));
        CommandOperationResult result = CommandOperationReducer.Receive(replay, Input("{\"other\":true,\"value\":1}"), 0, current: original);
        result.Succeeded.ShouldBeTrue();
        result.IsReplay.ShouldBeTrue();
        result.State.ShouldBeSameAs(original);
        result.State!.Identity.Origin.ShouldBe(ChatBotSurfaceOrigin.Api);
        result.State.Identity.CorrelationId.ShouldBe(CorrelationId);
        result.State.Identity.CreatedAt.ShouldBe(CreatedAt);
        result.State.CommittedRevision.ShouldBe(1);
        result.State.Revision.ShouldBe(2);
    }

    [Fact]
    public void LifetimeReplayShouldRetainExecutionReasonAfterProjectionProgress()
    {
        CommandOperationState committed = Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        CommandOperationResult projection = CommandOperationReducer.Project(committed, committed.Revision, CommandProjectionState.ProjectionLagging,
            "projector", CreatedAt.AddSeconds(3), ChatBotMessageCodes.ProjectionRetryable, CorrelationId);

        projection.Succeeded.ShouldBeTrue();
        projection.ReasonCode.ShouldBe(ChatBotMessageCodes.ProjectionRetryable);
        CommandOperationState lagging = projection.State.ShouldNotBeNull();
        CommandOperationResult replay = CommandOperationReducer.Receive(Identity(), Input(), 0, current: lagging);

        replay.Succeeded.ShouldBeTrue();
        replay.IsReplay.ShouldBeTrue();
        replay.State.ShouldBeSameAs(lagging);
        replay.ReasonCode.ShouldBe(ChatBotMessageCodes.CommandAccepted);
        lagging.ProjectionState.ShouldBe(CommandProjectionState.ProjectionLagging);
        lagging.CommittedRevision.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectionFactReplayShouldRetainThatFactsReason(bool laterProjection)
    {
        CommandOperationState committed = Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        CommandOperationResult projection = CommandOperationReducer.Project(committed, committed.Revision, CommandProjectionState.ProjectionLagging,
            "projector", CreatedAt.AddSeconds(3), ChatBotMessageCodes.ProjectionRetryable, CorrelationId);
        projection.ReasonCode.ShouldBe(ChatBotMessageCodes.ProjectionRetryable);
        CommandOperationState lagging = projection.State.ShouldNotBeNull();
        CommandOperationTransition laggingFact = lagging.Transitions[^1];
        CommandOperationState current = laterProjection
            ? CommandOperationReducer.Project(lagging, lagging.Revision, CommandProjectionState.Projected,
                "projector", CreatedAt.AddSeconds(4), ChatBotMessageCodes.CommandAccepted, CorrelationId).State.ShouldNotBeNull()
            : lagging;
        current.ProjectionState.ShouldBe(laterProjection ? CommandProjectionState.Projected : CommandProjectionState.ProjectionLagging);

        CommandOperationResult replay = CommandOperationReducer.Apply(current, laggingFact);

        replay.Succeeded.ShouldBeTrue();
        replay.IsReplay.ShouldBeTrue();
        replay.State.ShouldBeSameAs(current);
        replay.ReasonCode.ShouldBe(projection.ReasonCode);
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("actor")]
    [InlineData("resources")]
    [InlineData("operation-class")]
    public void ReplayAndRetryShouldRejectChangedIdentityBindings(string binding)
    {
        CommandOperationState original = Advance(Advance(Received(2), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        string retainedFold = JsonSerializer.Serialize(original);
        CommandOperationIdentity ChangeBinding(CommandOperationIdentity identity) => new(
            binding == "tenant" ? "tenant-other" : identity.TenantId,
            identity.OperationId, identity.CommandType,
            binding == "actor" ? "actor-other" : identity.ActorId,
            identity.Origin,
            binding == "resources" ? ["resource-other"] : identity.ResourceIds,
            identity.CreatedAt, identity.CorrelationId,
            binding == "operation-class" ? "other-execution" : identity.OperationClass,
            identity.EquivalenceVersion, identity.PredecessorOperationId);

        CommandOperationResult replay = CommandOperationReducer.Receive(ChangeBinding(original.Identity), Input(), 0,
            current: original);
        replay.Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        replay.State.ShouldBeSameAs(original);

        CommandOperationIdentity retryIdentity = Identity(ChatBotIdentity.NewUlid(),
            createdAt: original.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: original.Identity.OperationId);
        CommandOperationResult retry = CommandOperationReducer.Retry(original, ChangeBinding(retryIdentity), Input(), 0);
        retry.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        retry.State.ShouldBeSameAs(original);
        JsonSerializer.Serialize(original).ShouldBe(retainedFold);
    }

    [Theory]
    [InlineData("command-type")]
    [InlineData("input")]
    [InlineData("missing-predecessor")]
    [InlineData("different-predecessor")]
    [InlineData("reused-operation")]
    [InlineData("backdated")]
    public void RetryShouldRejectChangedAttemptSemanticsWithoutChangingPredecessor(string change)
    {
        CommandOperationState original = Advance(Advance(Received(2), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        string retained = JsonSerializer.Serialize(original);
        DateTimeOffset retryAt = original.Transitions[^1].OccurredAt.AddSeconds(1);
        CommandOperationIdentity valid = Identity(ChatBotIdentity.NewUlid(), createdAt: retryAt, predecessor: OperationId);
        CommandOperationReducer.Retry(original, valid, Input(), 0).Succeeded.ShouldBeTrue();
        if (change == "reused-operation")
        {
            // An attempt reusing its predecessor's identity cannot even be constructed, so it never reaches Retry.
            Should.Throw<ArgumentException>(() => Identity(OperationId, createdAt: retryAt, predecessor: OperationId));
            original.RetryEligible.ShouldBeTrue();
            JsonSerializer.Serialize(original).ShouldBe(retained);
            return;
        }

        CommandOperationIdentity candidate = Identity(
            valid.OperationId,
            createdAt: change == "backdated" ? original.Transitions[^1].OccurredAt.AddTicks(-1) : retryAt,
            predecessor: change switch
            {
                "missing-predecessor" => null,
                "different-predecessor" => ChatBotIdentity.NewUlid(),
                _ => OperationId,
            },
            commandType: change == "command-type" ? "OtherOperation" : valid.CommandType);
        CommandOperationResult result = CommandOperationReducer.Retry(original, candidate,
            change == "input" ? Input("{\"value\":2}") : Input(), 0);
        result.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        result.State.ShouldBeSameAs(original);
        original.RetryEligible.ShouldBeTrue();
        JsonSerializer.Serialize(original).ShouldBe(retained);
    }

    [Theory]
    [InlineData(CommandExecutionState.Received)]
    [InlineData(CommandExecutionState.Admitted)]
    [InlineData(CommandExecutionState.Committed)]
    [InlineData(CommandExecutionState.Rejected)]
    [InlineData(CommandExecutionState.Failed)]
    public void LinkedRetryShouldReplayItsStoredFoldWithoutReopeningTheAttempt(CommandExecutionState state)
    {
        CommandOperationState previous = Advance(Advance(Received(2), CommandExecutionState.Admitted),
            CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationIdentity identity = Identity(ChatBotIdentity.NewUlid(),
            createdAt: previous.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: previous.Identity.OperationId);
        CommandOperationState stored = CommandOperationReducer.Retry(previous, identity, Input(), 0).State!;
        if (state != CommandExecutionState.Received)
        {
            stored = Advance(stored, CommandExecutionState.Admitted);
            if (state != CommandExecutionState.Admitted)
            {
                stored = Advance(stored, state, state == CommandExecutionState.Committed ? 1 : null);
            }
        }
        string retained = JsonSerializer.Serialize(stored);
        CommandOperationIdentity replay = Identity(identity.OperationId, ChatBotSurfaceOrigin.Mcp,
            ChatBotIdentity.NewUlid(), identity.CreatedAt.AddYears(10), identity.PredecessorOperationId);
        CommandOperationResult result = CommandOperationReducer.Receive(replay, Input(), 0, current: stored);
        result.Succeeded.ShouldBeTrue(result.Conflict.ToString());
        result.IsReplay.ShouldBeTrue();
        result.State.ShouldBeSameAs(stored);
        result.State!.PriorOutcome.ShouldBeSameAs(stored.PriorOutcome);
        CommandOperationReducer.Receive(replay, Input(), null, current: stored).Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        CommandOperationReducer.Receive(replay, Input(), -1, current: stored).Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        CommandOperationReducer.Receive(replay, Input(), 1, current: stored).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        CommandOperationReducer.Receive(replay, Input("{\"value\":2}"), 0, current: stored).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        CommandOperationReducer.Receive(replay, Input(), 0).Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        JsonSerializer.Serialize(stored).ShouldBe(retained);
    }

    [Fact]
    public void MalformedDirectTransitionFactsShouldRejectWithoutChangingTheFold()
    {
        CommandOperationState current = Received();
        CommandOperationTransition valid = new(1, CommandExecutionState.Admitted, CommandProjectionState.ProjectionPending,
            "actor-alpha", CreatedAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId);
        string retained = JsonSerializer.Serialize(current);
        foreach (CommandOperationTransition invalid in new[]
        {
            valid with { OccurredAt = CreatedAt.AddTicks(-1) },
            valid with { OccurredAt = valid.OccurredAt.ToOffset(TimeSpan.FromHours(1)) },
            valid with { ReasonCode = "unknown-private-reason" },
            valid with { ReasonCode = ChatBotMessageCodes.GenericDenial },
            valid with { CorrelationId = "not-a-ulid" },
            valid with { State = (CommandExecutionState)int.MaxValue },
            valid with { ProjectionState = (CommandProjectionState)int.MaxValue },
        })
        {
            CommandOperationResult result = CommandOperationReducer.Apply(current, invalid);
            result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            result.State.ShouldBeSameAs(current);
            JsonSerializer.Serialize(current).ShouldBe(retained);
        }
    }

    [Theory]
    [InlineData(CommandExecutionState.Received)]
    [InlineData(CommandExecutionState.Admitted)]
    [InlineData(CommandExecutionState.Rejected)]
    [InlineData(CommandExecutionState.Failed)]
    public void ProjectionShouldRejectEveryUncommittedExecutionStateWithoutChangingTheFold(CommandExecutionState state)
    {
        CommandOperationState current = Received();
        if (state != CommandExecutionState.Received)
        {
            current = Advance(current, CommandExecutionState.Admitted);
            if (state != CommandExecutionState.Admitted)
            {
                current = Advance(current, state);
            }
        }
        string retained = JsonSerializer.Serialize(current);
        foreach (CommandProjectionState projection in new[] { CommandProjectionState.ProjectionLagging, CommandProjectionState.Projected })
        {
            CommandOperationResult result = CommandOperationReducer.Project(current, current.Revision, projection,
                "projector", current.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.ProjectionRetryable, CorrelationId);
            result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            result.State.ShouldBeSameAs(current);
            JsonSerializer.Serialize(current).ShouldBe(retained);
        }
    }

    [Fact]
    public void ChangedInputRevisionOrDecisionSlotShouldProduceTypedConflictsWithoutMutation()
    {
        CommandOperationState original = CommandOperationReducer.Receive(Identity(), Input(), 4, "decision:alpha").State!;
        CommandOperationReducer.Receive(Identity(), Input("{\"value\":2}"), 4, "decision:alpha", original).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        CommandOperationReducer.Receive(Identity(commandType: "OtherOperation"), Input(), 4, "decision:alpha", original).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        CommandOperationReducer.Receive(Identity(), Input(), 5, "decision:alpha", original).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        CommandOperationReducer.Receive(Identity(), Input(), 4, "decision:beta", original).Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        string retained = JsonSerializer.Serialize(original);
        CommandOperationResult occupied = CommandOperationReducer.Receive(Identity(ChatBotIdentity.NewUlid()), Input(), 4, "decision:alpha", occupiedDecision: original);
        occupied.Conflict.ShouldBe(CommandOperationConflict.DecisionConflict);
        occupied.State.ShouldBeNull();
        occupied.IsReplay.ShouldBeFalse();
        original.Revision.ShouldBe(0);
        JsonSerializer.Serialize(original).ShouldBe(retained);
    }

    [Fact]
    public void ForeignTenantDecisionSlotShouldNotBlockNewOperation()
    {
        CommandOperationState occupied = CommandOperationReducer.Receive(Identity(), Input(), 4, "decision:alpha").State!;
        string retained = JsonSerializer.Serialize(occupied);
        CommandOperationIdentity sameTenant = Identity(ChatBotIdentity.NewUlid());
        CommandOperationReducer.Receive(sameTenant, Input(), 4, "decision:alpha", occupiedDecision: occupied)
            .Conflict.ShouldBe(CommandOperationConflict.DecisionConflict);
        CommandOperationIdentity foreignTenant = new("tenant-other", sameTenant.OperationId, sameTenant.CommandType,
            sameTenant.ActorId, sameTenant.Origin, sameTenant.ResourceIds, sameTenant.CreatedAt, sameTenant.CorrelationId);
        CommandOperationResult result = CommandOperationReducer.Receive(foreignTenant, Input(), 4, "decision:alpha", occupiedDecision: occupied);
        result.Succeeded.ShouldBeTrue();
        result.IsReplay.ShouldBeFalse();
        result.State.ShouldNotBeNull().Identity.ShouldBe(foreignTenant);
        result.State.Concurrency.DecisionSlotId.ShouldBe("decision:alpha");
        JsonSerializer.Serialize(occupied).ShouldBe(retained);
    }

    [Theory]
    [InlineData("admitted")]
    [InlineData("committed")]
    [InlineData("projection-lagging")]
    [InlineData("projected")]
    public void NonFailureEventShouldRejectPreEffectFailureWithoutChangingFold(string target)
    {
        CommandOperationState current = Received();
        if (target != "admitted")
        {
            current = Advance(current, CommandExecutionState.Admitted);
            if (target != "committed")
            {
                current = Advance(current, CommandExecutionState.Committed, 1);
            }
        }
        CommandExecutionState execution = target == "admitted" ? CommandExecutionState.Admitted : CommandExecutionState.Committed;
        CommandProjectionState projection = target switch
        {
            "projection-lagging" => CommandProjectionState.ProjectionLagging,
            "projected" => CommandProjectionState.Projected,
            _ => CommandProjectionState.ProjectionPending,
        };
        CommandOperationTransition valid = new(current.Revision + 1, execution, projection, "actor-alpha",
            current.Transitions[^1].OccurredAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId,
            execution == CommandExecutionState.Committed ? 1 : null);
        string retained = JsonSerializer.Serialize(current);
        CommandOperationReducer.Apply(current, valid).Succeeded.ShouldBeTrue();
        CommandOperationResult result = CommandOperationReducer.Apply(current, valid with { PreEffectFailure = true });
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        result.State.ShouldBeSameAs(current);
        JsonSerializer.Serialize(current).ShouldBe(retained);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EarlierEventShouldReplayAfterProjectionWithoutLosingLaterProgress(int revision)
    {
        CommandOperationState committed = Advance(Advance(Received(), CommandExecutionState.Admitted), CommandExecutionState.Committed, 1);
        CommandOperationState lagging = CommandOperationReducer.Project(committed, 2, CommandProjectionState.ProjectionLagging,
            "projector", CreatedAt.AddSeconds(3), ChatBotMessageCodes.ProjectionRetryable, CorrelationId).State!;
        CommandOperationState projected = CommandOperationReducer.Project(lagging, 3, CommandProjectionState.Projected,
            "projector", CreatedAt.AddSeconds(4), ChatBotMessageCodes.CommandAccepted, CorrelationId).State!;
        CommandOperationTransition historical = projected.Transitions[revision];
        string retained = JsonSerializer.Serialize(projected);
        CommandOperationResult replay = CommandOperationReducer.Apply(projected, historical);
        replay.Succeeded.ShouldBeTrue();
        replay.IsReplay.ShouldBeTrue();
        replay.State.ShouldBeSameAs(projected);
        CommandOperationResult conflict = CommandOperationReducer.Apply(projected, historical with { ActorId = "actor-other" });
        conflict.Conflict.ShouldBe(CommandOperationConflict.RevisionConflict);
        conflict.IsReplay.ShouldBeFalse();
        conflict.State.ShouldBeSameAs(projected);
        projected.Revision.ShouldBe(4);
        projected.ProjectionState.ShouldBe(CommandProjectionState.Projected);
        projected.CommittedRevision.ShouldBe(1);
        JsonSerializer.Serialize(projected).ShouldBe(retained);
    }

    [Fact]
    public void DeclaredEventsShouldFoldWithActorUtcReasonCorrelationAndSeparateProjection()
    {
        CommandOperationState received = Received();
        CommandOperationState admitted = Advance(received, CommandExecutionState.Admitted);
        CommandOperationState committed = Advance(admitted, CommandExecutionState.Committed, 1);
        committed.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        committed.ProjectionState.ShouldBe(CommandProjectionState.ProjectionPending);
        CommandOperationState folded = received;
        foreach (CommandOperationTransition fact in committed.Transitions.Skip(1))
        {
            folded = CommandOperationReducer.Apply(folded, fact).State!;
            fact.ActorId.ShouldBe("actor-alpha");
            fact.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
            fact.ReasonCode.ShouldBe(ChatBotMessageCodes.CommandAccepted);
            fact.CorrelationId.ShouldBe(CorrelationId);
        }
        JsonSerializer.Serialize(folded).ShouldBe(JsonSerializer.Serialize(committed));
        CommandOperationReducer.Apply(folded, committed.Transitions[^1]).IsReplay.ShouldBeTrue();
        CommandOperationState lagging = CommandOperationReducer.Project(committed, 2, CommandProjectionState.ProjectionLagging,
            "projector", CreatedAt.AddSeconds(3), ChatBotMessageCodes.CommandAccepted, CorrelationId).State!;
        CommandOperationState projected = CommandOperationReducer.Project(lagging, 3, CommandProjectionState.Projected,
            "projector", CreatedAt.AddSeconds(4), ChatBotMessageCodes.CommandAccepted, CorrelationId).State!;
        projected.ExecutionState.ShouldBe(CommandExecutionState.Committed);
        projected.CommittedRevision.ShouldBe(1);
        projected.Revision.ShouldBe(4);
        CommandOperationReducer.Project(projected, 4, CommandProjectionState.ProjectionPending, "projector", CreatedAt.AddSeconds(5),
            ChatBotMessageCodes.CommandAccepted, CorrelationId).Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
    }

    [Theory]
    [InlineData(CommandExecutionState.Received)]
    [InlineData(CommandExecutionState.Rejected)]
    [InlineData(CommandExecutionState.Failed)]
    [InlineData(CommandExecutionState.Committed)]
    public void IllegalTransitionShouldPreserveFold(CommandExecutionState target)
    {
        CommandOperationState original = Received();
        CommandOperationResult invalid = CommandOperationReducer.Transition(original, 0, target, "actor", CreatedAt,
            ChatBotMessageCodes.CommandAccepted, CorrelationId, target == CommandExecutionState.Committed ? 1 : null);
        invalid.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        invalid.State.ShouldBeSameAs(original);
    }

    [Theory]
    [InlineData(0L, 1L, 9L)]
    [InlineData(41L, 42L, 1L)]
    public void CommitShouldRequireExpectedOwnerRevisionAndCanonicalRevision(long expectedOwnerRevision, long committedOwnerRevision,
        long wrongOwnerRevision)
    {
        CommandOperationState received = CommandOperationReducer.Receive(Identity(), Input(), expectedOwnerRevision).State.ShouldNotBeNull();
        CommandOperationState admitted = Advance(received, CommandExecutionState.Admitted);
        string retained = JsonSerializer.Serialize(admitted);

        CommandOperationResult stale = CommandOperationReducer.Transition(admitted, 0, CommandExecutionState.Committed, "actor", CreatedAt.AddSeconds(2),
            ChatBotMessageCodes.CommandAccepted, CorrelationId, committedOwnerRevision);
        stale.Conflict.ShouldBe(CommandOperationConflict.RevisionConflict);
        stale.State.ShouldBeSameAs(admitted);
        CommandOperationResult wrongOwner = CommandOperationReducer.Transition(admitted, 1, CommandExecutionState.Committed, "actor", CreatedAt.AddSeconds(2),
            ChatBotMessageCodes.CommandAccepted, CorrelationId, wrongOwnerRevision);
        wrongOwner.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        wrongOwner.State.ShouldBeSameAs(admitted);
        JsonSerializer.Serialize(admitted).ShouldBe(retained);

        CommandOperationState committed = Advance(admitted, CommandExecutionState.Committed, committedOwnerRevision);
        committed.Concurrency.ExpectedRevision.ShouldBe(expectedOwnerRevision);
        committed.CommittedRevision.ShouldBe(committedOwnerRevision);
        committed.Revision.ShouldBe(2);
    }

    [Fact]
    public void CommittedRevisionBindingShouldEnforceStateAndProjectionInvariants()
    {
        CommandOperationState received = Received();
        string retainedReceived = JsonSerializer.Serialize(received);
        CommandOperationResult admittedWithCommit = CommandOperationReducer.Transition(received, 0, CommandExecutionState.Admitted,
            "actor-alpha", CreatedAt.AddSeconds(1), ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision: 1);
        admittedWithCommit.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        admittedWithCommit.State.ShouldBeSameAs(received);
        JsonSerializer.Serialize(received).ShouldBe(retainedReceived);

        CommandOperationState admitted = Advance(received, CommandExecutionState.Admitted);
        string retainedAdmitted = JsonSerializer.Serialize(admitted);
        foreach (long? invalidCommit in new long?[] { null, -1L })
        {
            CommandOperationResult commitRejected = CommandOperationReducer.Transition(admitted, 1, CommandExecutionState.Committed,
                "actor-alpha", CreatedAt.AddSeconds(2), ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision: invalidCommit);
            commitRejected.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            commitRejected.State.ShouldBeSameAs(admitted);
        }

        foreach (CommandExecutionState nonCommitted in new[] { CommandExecutionState.Rejected, CommandExecutionState.Failed })
        {
            CommandOperationResult nonCommitWithRevision = CommandOperationReducer.Transition(admitted, 1, nonCommitted,
                "actor-alpha", CreatedAt.AddSeconds(2), ChatBotMessageCodes.CommandAccepted, CorrelationId, committedRevision: 1);
            nonCommitWithRevision.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            nonCommitWithRevision.State.ShouldBeSameAs(admitted);
        }

        JsonSerializer.Serialize(admitted).ShouldBe(retainedAdmitted);

        CommandOperationState committed = Advance(admitted, CommandExecutionState.Committed, 1);
        string retainedCommitted = JsonSerializer.Serialize(committed);
        foreach (long? mismatchedRevision in new long?[] { null, 2L })
        {
            CommandOperationResult projectionDrift = CommandOperationReducer.Apply(committed, new CommandOperationTransition(
                committed.Revision + 1, CommandExecutionState.Committed, CommandProjectionState.Projected,
                "projector", CreatedAt.AddSeconds(3), ChatBotMessageCodes.CommandAccepted, CorrelationId,
                CommittedRevision: mismatchedRevision));
            projectionDrift.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
            projectionDrift.State.ShouldBeSameAs(committed);
        }

        JsonSerializer.Serialize(committed).ShouldBe(retainedCommitted);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("true")]
    [InlineData("null")]
    public void ReceiveAndRetryShouldRejectNonObjectInput(string json)
    {
        CommandOperationState failed = Advance(Advance(Received(2), CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
        CommandOperationIdentity retry = Identity(ChatBotIdentity.NewUlid(), createdAt: CreatedAt.AddSeconds(3), predecessor: OperationId);
        CommandOperationResult received = CommandOperationReducer.Receive(Identity(), Input(json), 0);
        received.Conflict.ShouldBe(CommandOperationConflict.OperationConflict);
        received.State.ShouldBeNull();

        string retained = JsonSerializer.Serialize(failed);
        CommandOperationResult retried = CommandOperationReducer.Retry(failed, retry, Input(json), 0);
        retried.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        retried.State.ShouldBeSameAs(failed);
        JsonSerializer.Serialize(failed).ShouldBe(retained);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ReceiveShouldRejectAnAttemptCeilingBelowOne(int maxAttempts)
    {
        CommandOperationResult result = CommandOperationReducer.Receive(Identity(), Input(), 0, maxAttempts: maxAttempts);
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        result.State.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    public void TransitionAndRetryShouldRejectMissingOrNegativeRevision(long? expectedRevision)
    {
        CommandOperationState admitted = Advance(Received(2), CommandExecutionState.Admitted);
        string retainedAdmitted = JsonSerializer.Serialize(admitted);
        CommandOperationResult transition = CommandOperationReducer.Transition(admitted, expectedRevision, CommandExecutionState.Committed,
            "actor-alpha", CreatedAt.AddSeconds(2), ChatBotMessageCodes.CommandAccepted, CorrelationId, 1);
        transition.Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        transition.State.ShouldBeSameAs(admitted);
        JsonSerializer.Serialize(admitted).ShouldBe(retainedAdmitted);

        CommandOperationState failed = Advance(admitted, CommandExecutionState.Failed, preEffectFailure: true);
        string retainedFailed = JsonSerializer.Serialize(failed);
        CommandOperationIdentity successor = Identity(ChatBotIdentity.NewUlid(), createdAt: CreatedAt.AddSeconds(3), predecessor: OperationId);
        CommandOperationResult retry = CommandOperationReducer.Retry(failed, successor, Input(), expectedRevision);
        retry.Conflict.ShouldBe(CommandOperationConflict.InvalidConcurrency);
        retry.State.ShouldBeSameAs(failed);
        JsonSerializer.Serialize(failed).ShouldBe(retainedFailed);
    }

    [Fact]
    public void RejectedTransitionShouldNotCarryAPreEffectFailureFlag()
    {
        CommandOperationState admitted = Advance(Received(2), CommandExecutionState.Admitted);
        CommandOperationTransition rejected = Advance(admitted, CommandExecutionState.Rejected).Transitions[^1];
        string retained = JsonSerializer.Serialize(admitted);
        CommandOperationResult result = CommandOperationReducer.Apply(admitted, rejected with { PreEffectFailure = true });
        result.Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        result.State.ShouldBeSameAs(admitted);
        JsonSerializer.Serialize(admitted).ShouldBe(retained);
    }

    [Theory]
    [InlineData(CommandExecutionState.Committed, false)]
    [InlineData(CommandExecutionState.Rejected, false)]
    [InlineData(CommandExecutionState.Failed, false)]
    [InlineData(CommandExecutionState.Failed, true)]
    public void TerminalAttemptShouldRemainClosedAndRetryShouldBeDistinctAndEligibleOnlyBeforeEffects(CommandExecutionState terminal, bool beforeEffects)
    {
        CommandOperationState admitted = Advance(Received(2), CommandExecutionState.Admitted);
        CommandOperationState original = Advance(admitted, terminal, terminal == CommandExecutionState.Committed ? 1 : null, beforeEffects);
        CommandOperationReducer.Transition(original, 2, CommandExecutionState.Admitted, "actor", CreatedAt.AddSeconds(3),
            ChatBotMessageCodes.CommandAccepted, CorrelationId).Conflict.ShouldBe(CommandOperationConflict.InvalidTransition);
        CommandOperationIdentity retry = Identity(ChatBotIdentity.NewUlid(), createdAt: CreatedAt.AddSeconds(3), predecessor: OperationId);
        CommandOperationResult result = CommandOperationReducer.Retry(original, retry, Input(), 0);
        if (beforeEffects)
        {
            result.Succeeded.ShouldBeTrue();
            result.State!.Identity.OperationId.ShouldNotBe(original.Identity.OperationId);
            result.State.Identity.PredecessorOperationId.ShouldBe(OperationId);
            result.State.Attempt.ShouldBe(2);
            result.State.ExecutionState.ShouldBe(CommandExecutionState.Received);
            result.State.PriorOutcome.ShouldNotBeNull().OperationId.ShouldBe(original.Identity.OperationId);
            result.State.PriorOutcome.State.ShouldBe(CommandExecutionState.Failed);
            Hexalith.ChatBot.Server.Gateway.Status.OperationStatusHttpResults.ToJsonElement(
                Hexalith.ChatBot.Server.Gateway.Status.OperationStatusRecord.FromCanonical(result.State))
                .GetProperty("priorOutcome").GetProperty("operationId").GetString().ShouldBe(original.Identity.OperationId);
            CommandOperationState exhausted = Advance(Advance(result.State, CommandExecutionState.Admitted), CommandExecutionState.Failed, preEffectFailure: true);
            exhausted.ExecutionState.ShouldBe(CommandExecutionState.Failed);
            exhausted.IsTerminal.ShouldBeTrue();
            exhausted.Revision.ShouldBe(2);
            exhausted.Attempt.ShouldBe(2);
            exhausted.Transitions[^1].OccurredAt.ShouldBeGreaterThan(retry.CreatedAt);
            exhausted.RetryEligible.ShouldBeFalse();
            string retainedExhausted = JsonSerializer.Serialize(exhausted);
            CommandOperationIdentity successor = Identity(ChatBotIdentity.NewUlid(),
                createdAt: exhausted.Transitions[^1].OccurredAt.AddSeconds(1), predecessor: exhausted.Identity.OperationId);
            CommandOperationResult blocked = CommandOperationReducer.Retry(exhausted, successor, Input(), 0);
            blocked.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
            blocked.State.ShouldBeSameAs(exhausted);
            JsonSerializer.Serialize(exhausted).ShouldBe(retainedExhausted);
        }
        else
        {
            result.Conflict.ShouldBe(CommandOperationConflict.RetryNotEligible);
        }
        original.Revision.ShouldBe(2);
        original.ExecutionState.ShouldBe(terminal);
    }

    [Fact]
    public async Task SyntheticCompetingTransitionsShouldHaveOneWinnerAndOneUnchangedRevisionConflict()
    {
        CommandOperationState current = Advance(Received(), CommandExecutionState.Admitted);
        using Barrier barrier = new(2);
        Task<CommandOperationResult> Compete(CommandExecutionState target) => Task.Run(() =>
        {
            CommandOperationState observed = current;
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            CommandOperationResult candidate = CommandOperationReducer.Transition(observed, 1, target, "actor", CreatedAt.AddSeconds(2),
                ChatBotMessageCodes.CommandAccepted, CorrelationId, target == CommandExecutionState.Committed ? 1 : null);
            return ReferenceEquals(Interlocked.CompareExchange(ref current, candidate.State!, observed), observed)
                ? candidate : CommandOperationReducer.Transition(current, 1, target, "actor", CreatedAt.AddSeconds(2),
                    ChatBotMessageCodes.CommandAccepted, CorrelationId, target == CommandExecutionState.Committed ? 1 : null);
        }, TestContext.Current.CancellationToken);
        CommandOperationResult[] results = await Task.WhenAll(Compete(CommandExecutionState.Committed), Compete(CommandExecutionState.Rejected));
        results.Count(result => result.Succeeded).ShouldBe(1);
        results.Count(result => result.Conflict == CommandOperationConflict.RevisionConflict).ShouldBe(1);
        current.Revision.ShouldBe(2);
        current.Transitions.Count.ShouldBe(3);
        current.ShouldBeSameAs(results.Single(result => result.Succeeded).State);
    }
}
