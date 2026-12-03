using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Conformance.Tests.Harness;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests;

/// <summary>Exercises the atomicity invariant in an isolated file-backed model, never a production owner.</summary>
public sealed class AtomicMutationConformanceTests : IDisposable
{
    private static readonly DateTimeOffset ServerUtc = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("chatbot-atomic-");

    /// <summary>One transaction exposes all committed components, with owner-bound sequence and UTC.</summary>
    [Fact]
    public void CompleteMutationCoCommitsEveryComponentBeforePublication()
    {
        SyntheticAtomicMutation mutation = First();
        SyntheticAtomicMutationFixture owner = Open();
        SyntheticAtomicMutationFixture consumer = Open();
        bool observedStaging = false;

        SyntheticAtomicTerminalOutcome outcome = owner.Commit(mutation, observeStaged: () =>
        {
            observedStaging = true;
            AssertEmpty(consumer.ReadCommitted());
            consumer.ReadAfter(mutation.Tenant, mutation.Resource, 0).ShouldBeEmpty();
        });

        observedStaging.ShouldBeTrue();
        outcome.ShouldBe(new(mutation.Tenant, mutation.Operation, mutation.IdempotencyKey, mutation.Correlation,
            SyntheticAtomicMutationFixture.Committed, 1, ServerUtc));
        SyntheticAtomicSnapshot committed = consumer.ReadCommitted();
        AssertCommitted(committed, mutation, 1, SyntheticAtomicMutationFixture.Genesis, outcome);
        committed.Events.Length.ShouldBe(1);
        consumer.ReadAfter(mutation.Tenant, mutation.Resource, 0).ShouldBe(committed.Events);
        consumer.ReadAfter("foreign-tenant", mutation.Resource, 0).ShouldBeEmpty();
        consumer.ReadAfter(mutation.Tenant, "foreign-resource", 0).ShouldBeEmpty();
    }

    /// <summary>Missing or ambiguous admitted facts never produce a partial durable record.</summary>
    [Theory]
    [InlineData("tenant")]
    [InlineData("actor")]
    [InlineData("actor-type")]
    [InlineData("origin")]
    [InlineData("command")]
    [InlineData("resource")]
    [InlineData("decision")]
    [InlineData("reason")]
    [InlineData("correlation")]
    [InlineData("server-time")]
    [InlineData("non-utc")]
    [InlineData("policy")]
    [InlineData("approval")]
    [InlineData("approval-ambiguous")]
    [InlineData("source")]
    [InlineData("source-inapplicability")]
    [InlineData("operation")]
    [InlineData("from")]
    [InlineData("to")]
    [InlineData("redaction")]
    [InlineData("predecessor")]
    [InlineData("revision")]
    [InlineData("idempotency")]
    public void IncompleteEnvelopeCannotCommit(string field)
    {
        SyntheticAtomicMutation complete = First();
        SyntheticAtomicMutation invalid = field switch
        {
            "tenant" => complete with { Tenant = "" },
            "actor" => complete with { Actor = "" },
            "actor-type" => complete with { ActorType = "" },
            "origin" => complete with { Origin = "" },
            "command" => complete with { Command = "" },
            "resource" => complete with { Resource = "" },
            "decision" => complete with { Decision = "" },
            "reason" => complete with { Reason = "" },
            "correlation" => complete with { Correlation = "" },
            "policy" => complete with { Policy = "" },
            "approval" => complete with { Approval = null },
            "approval-ambiguous" => complete with { Approval = new("approval-alpha", "no-independent-approval-required") },
            "source" => complete with { Source = null },
            "source-inapplicability" => complete with { Source = new(null, "") },
            "operation" => complete with { Operation = "" },
            "from" => complete with { From = "" },
            "to" => complete with { To = "" },
            "redaction" => complete with { Redaction = "" },
            "predecessor" => complete with { ExpectedPredecessor = "" },
            "revision" => complete with { ExpectedRevision = -1 },
            "idempotency" => complete with { IdempotencyKey = "" },
            "server-time" or "non-utc" => complete,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
        };
        DateTimeOffset now = field switch
        {
            "server-time" => default,
            "non-utc" => ServerUtc.ToOffset(TimeSpan.FromHours(1)),
            _ => ServerUtc,
        };

        Open(now).Commit(invalid).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);

        AssertEmpty(Open().ReadCommitted());
        Open().ReadAfter(complete.Tenant, complete.Resource, 0).ShouldBeEmpty();
    }

    /// <summary>Only explicitly inapplicable evidence may have no reference, and its disposition is retained.</summary>
    [Fact]
    public void InapplicableApprovalAndSourceAreExplicitInCommittedEvidence()
    {
        SyntheticAtomicMutation mutation = First() with
        {
            Approval = new(null, "no-independent-approval-required"),
            Source = new(null, "no-external-source"),
        };
        SyntheticAtomicTerminalOutcome outcome = Open().Commit(mutation);

        outcome.Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        AssertCommitted(Open().ReadCommitted(), mutation, 1, SyntheticAtomicMutationFixture.Genesis, outcome);
    }

    /// <summary>Each dependency failure leaves the prior commit and checkpoint exactly as they were.</summary>
    [Theory]
    [InlineData(nameof(SyntheticAtomicFault.Event))]
    [InlineData(nameof(SyntheticAtomicFault.Outcome))]
    [InlineData(nameof(SyntheticAtomicFault.Policy))]
    [InlineData(nameof(SyntheticAtomicFault.Approval))]
    [InlineData(nameof(SyntheticAtomicFault.Audit))]
    public void ComponentFailureLeavesStoreAndStreamUnchanged(string component)
    {
        SyntheticAtomicMutation first = First();
        SyntheticAtomicMutationFixture owner = Open();
        SyntheticAtomicTerminalOutcome prior = owner.Commit(first);
        SyntheticAtomicSnapshot snapshot = owner.ReadCommitted();
        SyntheticAtomicMutation successor = Next(snapshot.Audits.Single(), "operation-beta");

        owner.Commit(successor, Enum.Parse<SyntheticAtomicFault>(component)).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);

        SyntheticAtomicSnapshot durable = Open().ReadCommitted();
        AssertSameSnapshot(durable, snapshot);
        AssertCommitted(durable, first, 1, SyntheticAtomicMutationFixture.Genesis, prior);
        Open().ReadAfter(first.Tenant, first.Resource, 1).ShouldBeEmpty();
        Open().Commit(successor).Sequence.ShouldBe(2);
    }

    /// <summary>Concurrent first-write and revision-fenced successors cannot create a fork.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompetingWritersReturnOneTerminalOrItsExactReplay(bool existingStream, bool equivalent)
    {
        SyntheticAtomicMutation first = First();
        if (existingStream)
        {
            Open().Commit(first).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        }

        SyntheticAtomicEnvelope? predecessor = Open().ReadCommitted().Audits.SingleOrDefault();
        SyntheticAtomicMutation left = predecessor is not null ? Next(predecessor, "operation-left") : First("operation-left");
        SyntheticAtomicMutation right = equivalent ? left : left with { Operation = "operation-right", IdempotencyKey = "idempotency-right" };
        // The first writer holds the fence until a separate writer observes it occupied before acquiring it.
        CancellationToken token = TestContext.Current.CancellationToken;
        TimeSpan contentionTimeout = TimeSpan.FromSeconds(5);
        TaskCompletionSource staged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim contention = new();
        Task<SyntheticAtomicTerminalOutcome> leftTask = Task.Run(() => Open().Commit(left, observeStaged: () =>
        {
            staged.SetResult();
            contention.Wait(contentionTimeout, token).ShouldBeTrue("the second writer must find the fence occupied");
        }), token);
        // Join both paths even if the second writer times out before it can enter the fixture.
        SyntheticAtomicTerminalOutcome[] outcomes = await Task.WhenAll(leftTask, StartContenderAsync());
        contention.IsSet.ShouldBeTrue();

        SyntheticAtomicSnapshot snapshot = Open().ReadCommitted();
        int length = existingStream ? 2 : 1;
        snapshot.Events.Select(e => e.Sequence).ShouldBe(Enumerable.Range(1, length).Select(sequence => (long)sequence));
        SyntheticAtomicEvent winner = snapshot.Events.Last();
        SyntheticAtomicMutation committed = winner.Operation == left.Operation ? left : right;
        SyntheticAtomicTerminalOutcome receipt = equivalent
            ? outcomes[0]
            : outcomes.Single(outcome => outcome.Code == SyntheticAtomicMutationFixture.Committed);
        if (equivalent)
        {
            outcomes[0].ShouldBe(outcomes[1]);
            outcomes[0].Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        }
        else
        {
            outcomes.ShouldContain(outcome => outcome.Code == SyntheticAtomicMutationFixture.Conflict);
        }

        AssertCommitted(snapshot, committed, length, predecessor?.Digest ?? SyntheticAtomicMutationFixture.Genesis, receipt);
        Open(ServerUtc.AddYears(10)).Commit(committed).ShouldBe(receipt);
        AssertSameSnapshot(Open().ReadCommitted(), snapshot);

        async Task<SyntheticAtomicTerminalOutcome> StartContenderAsync()
        {
            await staged.Task.WaitAsync(contentionTimeout, token).ConfigureAwait(true);
            return await Task.Run(() => Open().Commit(right, observeContention: contention.Set), token).ConfigureAwait(true);
        }
    }

    /// <summary>A tenant partition owns its own stream, operation and lifetime idempotency outcome.</summary>
    [Fact]
    public void IdenticalOperationKeyAndResourceCommitAndReplayIndependentlyByTenant()
    {
        SyntheticAtomicMutation alpha = First();
        SyntheticAtomicMutation beta = alpha with { Tenant = "tenant-beta" };
        DateTimeOffset betaUtc = ServerUtc.AddMinutes(1);
        SyntheticAtomicTerminalOutcome alphaOutcome = Open().Commit(alpha);
        SyntheticAtomicTerminalOutcome betaOutcome = Open(betaUtc).Commit(beta);
        alphaOutcome.Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        betaOutcome.Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        alphaOutcome.CommittedAtUtc.ShouldBe(ServerUtc);
        betaOutcome.CommittedAtUtc.ShouldBe(betaUtc);

        SyntheticAtomicSnapshot snapshot = Open().ReadCommitted();
        snapshot.Events.Length.ShouldBe(2);
        AssertCommitted(snapshot, alpha, 1, SyntheticAtomicMutationFixture.Genesis, alphaOutcome);
        AssertCommitted(snapshot, beta, 1, SyntheticAtomicMutationFixture.Genesis, betaOutcome);
        SyntheticAtomicMutationFixture reopened = Open(betaUtc.AddYears(10));
        reopened.ReadAfter(alpha.Tenant, alpha.Resource, 0).ShouldBe([snapshot.Events[0]]);
        reopened.ReadAfter(beta.Tenant, beta.Resource, 0).ShouldBe([snapshot.Events[1]]);
        reopened.Commit(alpha).ShouldBe(alphaOutcome);
        reopened.Commit(beta).ShouldBe(betaOutcome);
        AssertSameSnapshot(Open().ReadCommitted(), snapshot);
    }

    /// <summary>Changing persisted policy or the terminal outcome invalidates the original envelope digest.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AlteredPersistedEvidenceCannotReplayOrAnchorASuccessorWithTheOriginalDigest(bool changePolicy)
    {
        SyntheticAtomicMutation original = First();
        SyntheticAtomicMutationFixture owner = Open();
        owner.Commit(original).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicSnapshot initial = owner.ReadCommitted();
        SyntheticAtomicEnvelope envelope = initial.Audits.Single();
        SyntheticAtomicMutation altered = original;
        SyntheticAtomicTerminalOutcome outcome = envelope.Outcome;
        if (changePolicy)
        {
            altered = original with { Policy = "policy-v2" };
            initial.Policies[$"{altered.Tenant}/{altered.Operation}"] = altered.Policy;
        }
        else
        {
            outcome = outcome with { Correlation = "different-correlation" };
        }

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(initial with
        {
            Outcomes = [outcome],
            Audits = [envelope with { Admitted = altered, Outcome = outcome }],
        });
        string path = Path.Combine(_directory.FullName, "committed.json");
        File.WriteAllBytes(path, bytes);

        SyntheticAtomicEnvelope persisted = Open().ReadCommitted().Audits.Single();
        persisted.Digest.ShouldBe(envelope.Digest);
        persisted.HasValidDigest().ShouldBeFalse();
        Open().Commit(altered).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);
        Open().Commit(Next(envelope, "operation-beta")).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);
        File.ReadAllBytes(path).ShouldBe(bytes);
        File.Exists(Path.Combine(_directory.FullName, "uncommitted.json")).ShouldBeFalse();
    }

    /// <summary>An unreadable committed image is retained byte-for-byte, never replaced with an empty store.</summary>
    [Theory]
    [InlineData("{\"Events\":[")]
    [InlineData("{}")]
    [InlineData("null")]
    public void MalformedCommittedSnapshotRefusesWithoutRewritingAnyBytes(string committed)
    {
        string path = Path.Combine(_directory.FullName, "committed.json");
        byte[] bytes = Encoding.UTF8.GetBytes(committed);
        File.WriteAllBytes(path, bytes);

        Open().Commit(First()).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);

        File.ReadAllBytes(path).ShouldBe(bytes);
        File.Exists(Path.Combine(_directory.FullName, "uncommitted.json")).ShouldBeFalse();
    }

    /// <summary>A staging path that cannot be opened for writing does not replace the committed image.</summary>
    [Fact]
    public void UnwritableStagingPathRefusesWithoutRewritingCommittedImage()
    {
        SyntheticAtomicMutationFixture owner = Open();
        owner.Commit(First()).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicSnapshot initial = owner.ReadCommitted();
        SyntheticAtomicMutation successor = Next(initial.Audits.Single(), "operation-beta");
        string committed = Path.Combine(_directory.FullName, "committed.json");
        byte[] bytes = File.ReadAllBytes(committed);
        DirectoryInfo unavailableStagingPath = _directory.CreateSubdirectory("uncommitted.json");

        Open().Commit(successor).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);

        File.ReadAllBytes(committed).ShouldBe(bytes);
        AssertSameSnapshot(Open().ReadCommitted(), initial);
        unavailableStagingPath.Delete();
        Open().Commit(successor).Sequence.ShouldBe(2);
    }

    /// <summary>A committed-image read I/O failure refuses without touching the old image.</summary>
    [Fact]
    public void LockedCommittedSnapshotRefusesWithoutRewritingIt()
    {
        SyntheticAtomicMutationFixture owner = Open();
        owner.Commit(First()).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicMutation successor = Next(owner.ReadCommitted().Audits.Single(), "operation-beta");
        string path = Path.Combine(_directory.FullName, "committed.json");
        byte[] bytes = File.ReadAllBytes(path);
        using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Open().Commit(successor).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);
        }

        File.ReadAllBytes(path).ShouldBe(bytes);
        File.Exists(Path.Combine(_directory.FullName, "uncommitted.json")).ShouldBeFalse();
    }

    /// <summary>Reorder, duplicate predecessor, fork, operation and idempotency reuse leave one history.</summary>
    [Fact]
    public void ReorderedAndDivergentMutationsCannotReplaceCommittedHistory()
    {
        SyntheticAtomicMutation first = First();
        SyntheticAtomicMutationFixture owner = Open();
        owner.Commit(first).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicSnapshot initial = owner.ReadCommitted();
        SyntheticAtomicEnvelope firstEnvelope = initial.Audits.Single();
        SyntheticAtomicMutation second = Next(firstEnvelope, "operation-beta");
        owner.Commit(second with { ExpectedRevision = 2 }).Code.ShouldBe(SyntheticAtomicMutationFixture.Conflict);
        AssertSameSnapshot(Open().ReadCommitted(), initial);
        owner.Commit(second).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicSnapshot expected = owner.ReadCommitted();
        SyntheticAtomicEnvelope secondEnvelope = expected.Audits.Last();
        SyntheticAtomicMutation third = Next(secondEnvelope, "operation-gamma");
        SyntheticAtomicEnvelope changedSecond = SyntheticAtomicEnvelope.Seal(second with { Reason = "different-reason" },
            secondEnvelope.Sequence, secondEnvelope.Predecessor, secondEnvelope.CommittedAtUtc, secondEnvelope.Outcome);
        changedSecond.Digest.ShouldNotBe(secondEnvelope.Digest);

        SyntheticAtomicMutation[] attempts =
        [
            Next(firstEnvelope, "operation-fork"),
            third with { ExpectedPredecessor = firstEnvelope.Digest },
            third with { ExpectedPredecessor = second.Operation },
            third with { ExpectedPredecessor = changedSecond.Digest },
            third with { From = "other-state" },
            third with { IdempotencyKey = first.IdempotencyKey },
            third with { Operation = first.Operation },
            second with { Origin = "workflow" },
        ];
        foreach (SyntheticAtomicMutation attempt in attempts)
        {
            owner.Commit(attempt).Code.ShouldBe(SyntheticAtomicMutationFixture.Conflict);
            AssertSameSnapshot(Open().ReadCommitted(), expected);
        }

        owner.Commit(third).Sequence.ShouldBe(3);
        Open().ReadAfter(first.Tenant, first.Resource, 0).Select(e => e.Predecessor)
            .ShouldBe([SyntheticAtomicMutationFixture.Genesis, firstEnvelope.Digest, secondEnvelope.Digest]);
    }

    /// <summary>A restart ignores interrupted staging and recovers a committed outcome after a lost response.</summary>
    [Fact]
    public void RestartAndCheckpointRebuildConsumeOnlyCommittedState()
    {
        SyntheticAtomicMutation first = First();
        SyntheticAtomicMutationFixture owner = Open();
        owner.Commit(first).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        SyntheticAtomicSnapshot baseline = owner.ReadCommitted();
        SyntheticAtomicEnvelope firstEnvelope = baseline.Audits.Single();
        SyntheticAtomicMutation second = Next(firstEnvelope, "operation-beta");

        owner.Commit(second, SyntheticAtomicFault.InterruptedCommit, () =>
        {
            Open().ReadAfter(first.Tenant, first.Resource, 1).ShouldBeEmpty();
            AssertSameSnapshot(Open().ReadCommitted(), baseline);
        }).Code.ShouldBe(SyntheticAtomicMutationFixture.AuditUnavailable);

        File.Exists(Path.Combine(_directory.FullName, "uncommitted.json")).ShouldBeTrue();
        SyntheticAtomicMutationFixture restarted = Open();
        AssertSameSnapshot(restarted.ReadCommitted(), baseline);
        restarted.ReadAfter(first.Tenant, first.Resource, 0).ShouldBe(baseline.Events);
        restarted.ReadAfter(first.Tenant, first.Resource, 1).ShouldBeEmpty();

        // The commit completed, but the client did not receive the terminal acknowledgement.
        restarted.Commit(second, SyntheticAtomicFault.LostAcknowledgement).Code.ShouldBe(SyntheticAtomicMutationFixture.OutcomeUnavailable);
        SyntheticAtomicSnapshot afterCommit = Open().ReadCommitted();
        SyntheticAtomicTerminalOutcome recovered = Open(ServerUtc.AddMinutes(2)).Commit(second);
        recovered.Sequence.ShouldBe(2);
        recovered.CommittedAtUtc.ShouldBe(ServerUtc);
        AssertCommitted(afterCommit, second, 2, firstEnvelope.Digest, recovered);
        AssertSameSnapshot(Open().ReadCommitted(), afterCommit);

        // A consumer which hasn't published or projected anything can rebuild from zero or catch up
        // from the last checkpoint without making any writes to repair the authoritative transaction.
        SyntheticAtomicEvent[] committedEvents = Open().ReadAfter(first.Tenant, first.Resource, 0);
        SyntheticAtomicEvent[] afterCheckpoint = Open().ReadAfter(first.Tenant, first.Resource, 1);
        committedEvents.ShouldBe(afterCommit.Events);
        afterCheckpoint.ShouldBe(afterCommit.Events[1..]);
        var savedCheckpoint = Project((0L, first.From), baseline.Events);
        savedCheckpoint.ShouldBe((1L, first.To));
        var rebuiltCheckpoint = Project((0L, first.From), committedEvents);
        rebuiltCheckpoint.ShouldBe((2L, second.To));
        Project(savedCheckpoint, afterCheckpoint).ShouldBe(rebuiltCheckpoint);
        Open().ReadAfter(first.Tenant, first.Resource, 2).ShouldBeEmpty();
        AssertSameSnapshot(Open().ReadCommitted(), afterCommit);
        Open().Commit(Next(afterCommit.Audits.Last(), "operation-gamma")).Sequence.ShouldBe(3);
    }

    /// <inheritdoc />
    public void Dispose() => _directory.Delete(recursive: true);

    private SyntheticAtomicMutationFixture Open(DateTimeOffset? now = null) => new(_directory, () => now ?? ServerUtc);

    private static (long Sequence, string State) Project((long Sequence, string State) checkpoint, IEnumerable<SyntheticAtomicEvent> events)
    {
        foreach (SyntheticAtomicEvent evt in events)
        {
            evt.Sequence.ShouldBe(checkpoint.Sequence + 1);
            evt.From.ShouldBe(checkpoint.State);
            checkpoint = (evt.Sequence, evt.To);
        }

        return checkpoint;
    }

    private static SyntheticAtomicMutation First(string operation = "operation-alpha")
        => new("tenant-alpha", "actor-alpha", "human", "api", SyntheticAtomicMutationFixture.CommandName, "resource-alpha",
            "allow", "policy-matched", "correlation-alpha", "policy-v1", new("approval-1", null), new("source-1", null),
            operation, "initial", "first", "metadata_only", 0, SyntheticAtomicMutationFixture.Genesis, "key-" + operation);

    private static SyntheticAtomicMutation Next(SyntheticAtomicEnvelope prior, string operation)
        => prior.Admitted with
        {
            Operation = operation,
            IdempotencyKey = "key-" + operation,
            From = prior.Admitted.To,
            To = "state-" + operation,
            ExpectedRevision = prior.Sequence,
            ExpectedPredecessor = prior.Digest,
        };

    private static void AssertCommitted(SyntheticAtomicSnapshot snapshot, SyntheticAtomicMutation mutation, long sequence, string predecessor,
        SyntheticAtomicTerminalOutcome outcome)
    {
        snapshot.Events.Single(e => e.Tenant == mutation.Tenant && e.Operation == mutation.Operation).ShouldBe(
            new(mutation.Tenant, mutation.Resource, mutation.Operation, mutation.From, mutation.To, sequence, predecessor));
        SyntheticAtomicEnvelope envelope = snapshot.Audits.Single(audit => audit.Admitted.Tenant == mutation.Tenant &&
            audit.Admitted.Operation == mutation.Operation);
        envelope.HasValidDigest().ShouldBeTrue();
        envelope.ShouldBe(new(mutation, sequence, predecessor, outcome.CommittedAtUtc!.Value, outcome, envelope.Digest));
        snapshot.Outcomes.Single(receipt => receipt.Tenant == mutation.Tenant && receipt.Operation == mutation.Operation).ShouldBe(outcome);
        snapshot.Policies[$"{mutation.Tenant}/{mutation.Operation}"].ShouldBe(mutation.Policy);
        snapshot.Approvals[$"{mutation.Tenant}/{mutation.Operation}"].ShouldBe(mutation.Approval!);
        snapshot.Audits.Length.ShouldBe(snapshot.Events.Length);
        snapshot.Outcomes.Length.ShouldBe(snapshot.Events.Length);
        snapshot.Policies.Count.ShouldBe(snapshot.Events.Length);
        snapshot.Approvals.Count.ShouldBe(snapshot.Events.Length);
    }

    private static void AssertSameSnapshot(SyntheticAtomicSnapshot actual, SyntheticAtomicSnapshot expected)
    {
        actual.Events.ShouldBe(expected.Events);
        actual.Audits.ShouldBe(expected.Audits);
        actual.Outcomes.ShouldBe(expected.Outcomes);
        actual.Policies.OrderBy(pair => pair.Key).ShouldBe(expected.Policies.OrderBy(pair => pair.Key));
        actual.Approvals.OrderBy(pair => pair.Key).ShouldBe(expected.Approvals.OrderBy(pair => pair.Key));
    }

    private static void AssertEmpty(SyntheticAtomicSnapshot snapshot)
    {
        snapshot.Events.ShouldBeEmpty();
        snapshot.Outcomes.ShouldBeEmpty();
        snapshot.Policies.ShouldBeEmpty();
        snapshot.Approvals.ShouldBeEmpty();
        snapshot.Audits.ShouldBeEmpty();
    }
}
