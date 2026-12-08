using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;

using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

public sealed class MailboxAssociationProjectionTests
{
    internal const string Tenant = "tenant-alpha";
    internal const string Intake = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    internal const string Correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset _time = new(2026, 12, 8, 12, 30, 0, TimeSpan.Zero);
    private static readonly MailboxAssociationProjectionBinding _binding = new(Tenant, $"mailbox-association-{Tenant}");

    [Fact]
    public async Task MixedCaptureBatchVerifiesEveryCaptureInOneReadBeforeWriting()
    {
        int sourceReads = 0;
        ProjectionEventDto[] events = Events();
        var store = new MailboxAssociationProjectionTestStore(_binding);
        var publisher = new MailboxAssociationProjectionTestPublisher();
        MailboxAssociationContextProjection projection = Project(events, store, publisher, observeRead: () => sourceReads++);
        var mixed = new ProjectionRequest(Tenant, "chatbot", Intake, [events[1], events[2] with { Payload = [.. events[2].Payload, (byte)' '] }]);
        CancellationToken token = TestContext.Current.CancellationToken;
        (await projection.ProjectAsync(mixed, "mixed", token)).Status.ShouldBe(ProjectionDispatchStatus.Failed);
        (sourceReads, store.Reads, store.Writes, publisher.Count).ShouldBe((1, 0, 0, 0));
        (await projection.ProjectAsync(mixed with { Events = [events[1], events[2]] }, "exact", token)).Status.ShouldBe(ProjectionDispatchStatus.Completed);
        (sourceReads, store.Writes, publisher.Count).ShouldBe((2, 1, 1));
    }

    [Fact]
    public async Task SdkCanRetryPrewriteReadFailureButRetainsFenceForLostWriteAcknowledgment()
    {
        ProjectionEventDto[] events = Events();
        var store = new MailboxAssociationProjectionTestStore(_binding) { IsUnavailable = true };
        var publisher = new MailboxAssociationProjectionTestPublisher();
        var subscription = new MailboxAssociationContextSubscriptionHandler(_binding, [Project(events, store, publisher)]);
        ProjectionEventDto capture = events[1];
        var delivery = new EventStoreDomainEventContext(Tenant, Intake, capture.MessageId!, capture.SequenceNumber, capture.Timestamp, capture.CorrelationId)
        {
            Domain = "chatbot",
            EventType = capture.EventTypeName,
            PayloadFingerprint = EventStorePayloadFingerprint.Compute(capture.Payload),
        };
        var payload = JsonSerializer.Deserialize<MailboxMessageIntakeCaptured>(capture.Payload, JsonSerializerOptions.Web).ShouldNotBeNull();
        CancellationToken token = TestContext.Current.CancellationToken;
        Exception prewrite = await Should.ThrowAsync<MailboxAssociationDeliveryRefusedException>(() => subscription.HandleAsync(payload, delivery, token));
        (prewrite is IEventStoreNoEffectDeliveryException).ShouldBeTrue();
        (store.Writes, publisher.Count).ShouldBe((0, 0));
        store.IsUnavailable = false;
        store.LoseWriteAcknowledgment = true;
        var indeterminate = await Should.ThrowAsync<InvalidOperationException>(() => subscription.HandleAsync(payload, delivery, token));
        (indeterminate is IEventStoreNoEffectDeliveryException).ShouldBeFalse();
        (store.Writes, publisher.Count).ShouldBe((1, 0));
        store.Entry.Value.ShouldNotBeNull(); // The write took effect despite the lost acknowledgement.
    }

    [Fact]
    public async Task MatchingVisibleRowCannotSupplyScoringInputWhileARebuildMarkerIsPrepared()
    {
        ProjectionEventDto[] events = Events();
        var matching = MailboxAssociationContextFold.Normalize(Tenant, Intake, events[1]);
        var store = new MailboxAssociationProjectionTestStore(_binding) { Entry = new(matching, "old-visible"), IsRebuilding = true };
        CancellationToken token = TestContext.Current.CancellationToken;
        (await store.GetAsync<MailboxAssociationContextView>(_binding.StoreName, _binding.Key(Intake), token)).Value.ShouldBe(matching);
        var (status, current) = await Reader(store, new(events)).ReadAsync(Tenant, Intake, Correlation, token);
        status!.State.ShouldBe(MailboxAssociationContextState.Rebuilding);
        current.ShouldBeNull();
    }

    [Fact]
    public async Task ConcurrentDuplicateDelayedAndConflictingDeliveriesNeverWriteOrNotifyTwice()
    {
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestStore store = new(_binding);
        MailboxAssociationProjectionTestPublisher publisher = new();
        MailboxAssociationContextProjection projection = Project(events, store, publisher);
        CancellationToken token = TestContext.Current.CancellationToken;
        ProjectionRequest candidate = new(Tenant, "chatbot", Intake, [events[1]]);
        DomainProjectionHandlerResult[] results = await Task.WhenAll(Enumerable.Range(0, 12)
            .Select(i => projection.ProjectAsync(candidate with { Events = [events[2]] }, $"later-arrived-first-{i}", token)));
        results.Count(result => result.Status == ProjectionDispatchStatus.Completed).ShouldBe(1);
        results.Count(result => result.Status == ProjectionDispatchStatus.AlreadyCompleted).ShouldBe(11);
        var tampered = events[1] with { MessageId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ" };
        (await projection.ProjectAsync(candidate with { Events = [tampered] }, "tampered", token)).Status.ShouldBe(ProjectionDispatchStatus.Failed);
        (await projection.ProjectAsync(candidate, "original-arrived-late", token)).Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        (await projection.ProjectAsync(candidate with { Events = [events[2]] }, "later-duplicate", token)).Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        (await projection.ProjectAsync(candidate with { Events = [events[0]] }, "delayed-unrelated", token)).Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        (await projection.ProjectAsync(candidate with { AggregateId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ" }, "mismatch", token)).Status.ShouldBe(ProjectionDispatchStatus.Failed);
        store.Writes.ShouldBe(1);
        publisher.Count.ShouldBe(1);
        store.Entry.Value!.SourceVersion.ShouldBe(2);
    }

    [Fact]
    public async Task MissingBindingAndSourceDoNotTouchStoreAndRebuildFencesTheWholeCanonicalPrefix()
    {
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestStore store = new(_binding);
        MailboxAssociationProjectionTestPublisher publisher = new();
        CancellationToken token = TestContext.Current.CancellationToken;
        ProjectionRequest replay = new(Tenant, "chatbot", Intake, events) { RebuildSourceHeadSequence = events.Length };
        MailboxAssociationContextProjection disabled = Project(events, store, publisher, bound: false);
        disabled.OrdinaryDeliveryEnabled.ShouldBeFalse();
        (await disabled.ProjectAsync(replay, "gate", token)).Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        await Should.ThrowAsync<DomainProjectionRebuildRejectedException>(() => disabled.PrepareRebuildAsync(replay, "rebuild", token));
        store.Reads.ShouldBe(0);
        MailboxAssociationContextProjection projection = Project(events, store, publisher);
        ProjectionRequest differentHistory = replay with { Events = [events[0] with { Payload = "{\"other\":1}"u8.ToArray() }, .. events.Skip(1)] };
        await Should.ThrowAsync<DomainProjectionRebuildRejectedException>(() => projection.PrepareRebuildAsync(differentHistory, "rebuild", token));
        store.Reads.ShouldBe(0);
        var plan = await projection.PrepareRebuildAsync(replay, "rebuild-valid", token);
        plan.StoreName.ShouldBe(_binding.StoreName);
        plan.Operations.Single().Key.ShouldBe(_binding.Key(Intake));
        store.Writes.ShouldBe(0);
        publisher.Count.ShouldBe(0);
    }

    [Fact]
    public async Task ReportsVerifiedCaptureVersionWithTypedNonCurrentStatesAndNeverSuppliesStaleScoringInput()
    {
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestSource source = new(events);
        MailboxAssociationProjectionTestStore store = new(_binding);
        CancellationToken token = TestContext.Current.CancellationToken;
        MailboxAssociationContextReader context = Reader(store, source);
        await AssertStatusAsync(MailboxAssociationContextState.Missing).ConfigureAwait(true);
        store.IsRebuilding = true;
        await AssertStatusAsync(MailboxAssociationContextState.Rebuilding).ConfigureAwait(true);
        store.IsRebuilding = false;
        store.Entry = new(MailboxAssociationContextFold.Normalize(Tenant, Intake, events[1]) with { SourceVersion = 1 }, "old");
        await AssertStatusAsync(MailboxAssociationContextState.Stale).ConfigureAwait(true);
        store.IsUnavailable = true;
        await AssertStatusAsync(MailboxAssociationContextState.Unavailable).ConfigureAwait(true);
        source.Unverified = true;
        (await context.ReadAsync(Tenant, Intake, Correlation, token)).Status.ShouldBeNull();
        store.Writes.ShouldBe(0);

        async Task AssertStatusAsync(MailboxAssociationContextState expected)
        {
            var (status, current) = await context.ReadAsync(Tenant, Intake, Correlation, token).ConfigureAwait(false);
            status!.State.ShouldBe(expected);
            status.SourceVersion.ShouldBe(2);
            current.ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(MailboxIntakeOutcomeState.Review)]
    [InlineData(MailboxIntakeOutcomeState.Quarantined)]
    [InlineData(MailboxIntakeOutcomeState.Terminal)]
    [InlineData(MailboxIntakeOutcomeState.Retryable)]
    public async Task ARecordedButIneligibleCaptureNeverSuppliesAssociationInput(MailboxIntakeOutcomeState outcome)
    {
        ProjectionEventDto[] events = Events(outcome);
        var store = new MailboxAssociationProjectionTestStore(_binding);
        var publisher = new MailboxAssociationProjectionTestPublisher();
        CancellationToken token = TestContext.Current.CancellationToken;
        (await Project(events, store, publisher).ProjectAsync(new(Tenant, "chatbot", Intake, [events[1]]), "capture", token))
            .Status.ShouldBe(ProjectionDispatchStatus.Completed);

        MailboxAssociationContextView row = store.Entry.Value.ShouldNotBeNull();
        row.SourceVersion.ShouldBe(2);
        row.Status.ShouldBe("unavailable");
        row.MailboxId.ShouldBeEmpty();
        row.ConversationId.ShouldBeEmpty();
        row.ThreadId.ShouldBeNull();
        var (status, current) = await Reader(store, new(events)).ReadAsync(Tenant, Intake, Correlation, token);
        status.ShouldNotBeNull().State.ShouldBe(MailboxAssociationContextState.Unavailable);
        current.ShouldBeNull();
    }

    [Fact]
    public async Task DeliveryFailureAfterCommitDoesNotTurnTheCommitIntoARetryOrNotifyOnDuplicate()
    {
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestStore store = new(_binding);
        MailboxAssociationProjectionTestPublisher publisher = new() { Fail = true };
        MailboxAssociationContextProjection projection = Project(events, store, publisher);
        CancellationToken token = TestContext.Current.CancellationToken;
        ProjectionRequest request = new(Tenant, "chatbot", Intake, [events[1]]);
        (await projection.ProjectAsync(request, "first", token)).Status.ShouldBe(ProjectionDispatchStatus.Completed);
        (await projection.ProjectAsync(request, "duplicate", token)).Status.ShouldBe(ProjectionDispatchStatus.AlreadyCompleted);
        (store.Writes, publisher.Count).ShouldBe((1, 1));
    }

    [Fact]
    public async Task DiagnosticFailureTagsAndLogsNeverContainSourceOrExceptionText()
    {
        MailboxAssociationProjectionTestLogger logger = new();
        using EventStoreDomainDiagnostics instrument = new("mailbox-association-test");
        ConcurrentQueue<string> tags = new();
        using ActivityListener listener = new()
        {
            ShouldListenTo = source => ReferenceEquals(source, instrument.ActivitySource),
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => tags.Enqueue(string.Join(' ', activity.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))),
        };
        ActivitySource.AddActivityListener(listener);
        var diagnostics = new MailboxAssociationProjectionDiagnostics(logger, instrument);
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestStore store = new(_binding) { IsUnavailable = true };
        MailboxAssociationProjectionTestSource source = new(events);
        CancellationToken token = TestContext.Current.CancellationToken;
        var reader = new MailboxAssociationContextReader(new([_binding]), new(source), diagnostics, store);
        (await reader.ReadAsync(Tenant, Intake, Correlation, token)).Status!.State.ShouldBe(MailboxAssociationContextState.Unavailable);
        source.Unverified = true;
        (await reader.ReadAsync(Tenant, Intake, "private-mail@example.invalid", token)).Status.ShouldBeNull();
        string captured = string.Join('\n', logger.Entries.Concat(tags));
        captured.ShouldContain("projection-store-unavailable");
        captured.ShouldContain("source-unverified");
        captured.ShouldContain(Correlation);
        captured.ShouldContain(MailboxAssociationContextView.CurrentSchema);
        captured.ShouldContain(MailboxAssociationContextView.CurrentDerivation);
        captured.ShouldNotContain("@example.invalid");
        captured.ShouldNotContain("conversation-001");
        captured.ShouldNotContain("controlled-mailbox-001");
        captured.ShouldNotContain(nameof(IOException));
        tags.Count.ShouldBe(2);
    }

    internal static MailboxAssociationContextReader CurrentReader(bool present = true, bool stale = false, Action? observeRead = null)
    {
        ProjectionEventDto[] events = Events();
        MailboxAssociationProjectionTestStore store = new(_binding);
        if (present)
        {
            MailboxAssociationContextView row = MailboxAssociationContextFold.Normalize(Tenant, Intake, events[1]);
            store.Entry = new(stale ? row with { SourceVersion = 1 } : row, "projection");
        }
        return Reader(store, new(events, observeRead));
    }

    private static MailboxAssociationContextReader Reader(MailboxAssociationProjectionTestStore store, MailboxAssociationProjectionTestSource source)
        => new(new([_binding]), new(source), new(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance), store);

    private static MailboxAssociationContextProjection Project(ProjectionEventDto[] events, MailboxAssociationProjectionTestStore store,
        MailboxAssociationProjectionTestPublisher publisher, bool bound = true, Action? observeRead = null)
        => new(new(bound ? [_binding] : []), new(new MailboxAssociationProjectionTestSource(events, observeRead)), publisher,
            new(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance), store);

    internal static ProjectionEventDto[] Events(MailboxIntakeOutcomeState outcome = MailboxIntakeOutcomeState.Captured)
    {
        MailboxMessageIntakeCaptured capture = new(Intake, "provider", "source@example.invalid", "conversation-001", "thread-001",
            "controlled-mailbox-001", new("sender@example.invalid", null), [], _time, null, null, [], "UTC", "intake", "mail-provenance",
            "source-derivation", "metadata-only", "source-email", 1, IntakeOutcomeState: outcome);
        return [new("fixture.initial", "{}"u8.ToArray(), "json", 1, _time, Correlation, "01ARZ3NDEKTSV4RRFFQ69G5FB0"),
            new(typeof(MailboxMessageIntakeCaptured).FullName!, JsonSerializer.SerializeToUtf8Bytes(capture, JsonSerializerOptions.Web),
                "json", 2, _time, Correlation, "01ARZ3NDEKTSV4RRFFQ69G5FB1"),
            new(typeof(MailboxMessageIntakeCaptured).FullName!, JsonSerializer.SerializeToUtf8Bytes(capture with { ConversationId = "must-not-win" }, JsonSerializerOptions.Web),
                "json", 3, _time, Correlation, "01ARZ3NDEKTSV4RRFFQ69G5FB2")];
    }
}
