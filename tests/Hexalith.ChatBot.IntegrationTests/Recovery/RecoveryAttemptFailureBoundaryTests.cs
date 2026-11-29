using System.Text.Json;

using Hexalith.ChatBot.Server.Audit;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Exercises retained failed attempts across the complete coordinator sequence.</summary>
public sealed class RecoveryAttemptFailureBoundaryTests
{
    private const string RunId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";

    /// <summary>A failure while creating the isolated topology retains the run's incomplete summary.</summary>
    [Fact]
    public async Task PreparedLiveAttemptRetainsIncompleteSummaryWhenCatalogSetupFails()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("recovery-startup-");
        string evidence = Path.Combine(root.FullName, "evidence");
        string markers = Path.Combine(root.FullName, "markers");
        IOException failure = new("Catalog setup failed.");
        DateTimeOffset before = DateTimeOffset.UtcNow;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            LiveRecoverySweep sweep = new(token =>
            {
                token.ShouldBe(cancellationToken);
                return Task.FromException<LiveCatalogFixture>(failure);
            });
            Exception observed = await Should.ThrowAsync<IOException>(async () =>
                await sweep.RunPreparedAttemptAsync(
                    RunId, evidence, markers, TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(true)).ConfigureAwait(true);

            observed.ShouldBeSameAs(failure);
            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(
                    Path.Combine(markers, LiveRecoveryValidationAttemptSummary.FileName), cancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.Enabled.ShouldBeTrue();
            summary.RunId.ShouldBe(RunId);
            summary.StartedAtUtc.ShouldBeGreaterThanOrEqualTo(before);
            summary.CompletedAtUtc.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(summary.StartedAtUtc);
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.AlertsDeliveredByJob.Keys.ShouldBe(LiveRecoveryValidationJobs.All, ignoreOrder: true);
            summary.AlertsDeliveredByJob.Values.ShouldAllBe(count => count == 0);
            Directory.Exists(evidence).ShouldBeFalse();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Every stage exception preserves the original failure and observed delivered alerts.</summary>
    /// <param name="failedStage">Continuity, dataset setup, rebuild or scoped-outage stage index.</param>
    /// <param name="canceled">Whether the stage fails with caller cancellation.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task AnyStageFailureRetainsIncompleteSummaryAndActualAlerts(int failedStage, bool canceled)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"recovery-attempt-{Guid.NewGuid():N}");
        using CancellationTokenSource caller = new();
        Exception primary = canceled ? new OperationCanceledException(caller.Token) : new IOException("stage failure");
        InMemoryOperatorAlertSink alerts = new();
        DateTimeOffset started = DateTimeOffset.UtcNow;
        int executed = 0;
        try
        {
            Exception observed = await Should.ThrowAsync<Exception>(async () =>
                await LiveRecoverySweep.RunRecoveryAttemptAsync(async () =>
                {
                    for (int stage = 0; stage < 4; stage++)
                    {
                        executed++;
                        OperatorAlertKind kind = stage switch
                        {
                            2 => OperatorAlertKind.ProjectionRebuildValidationFailed,
                            3 => OperatorAlertKind.ScopedOutageDegradationBreach,
                            _ => OperatorAlertKind.ContinuityDrillTargetMissed,
                        };
                        if (stage != 1)
                        {
                            await alerts.EmitAsync(new(kind, "validation_failed", "tenant-a", "validation", RunId, started), caller.Token).ConfigureAwait(true);
                        }

                        await alerts.EmitAsync(new(kind, "validation_failed", "tenant-a", "validation", "other-run", started), caller.Token).ConfigureAwait(true);
                        if (stage == failedStage)
                        {
                            if (canceled)
                            {
                                await caller.CancelAsync().ConfigureAwait(true);
                            }

                            throw primary;
                        }
                    }
                }, directory, true, RunId, started, alerts, TimeSpan.FromSeconds(5)).ConfigureAwait(true)).ConfigureAwait(true);

            if (!canceled)
            {
                observed.ShouldBeSameAs(primary);
            }
            executed.ShouldBe(failedStage + 1);
            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(Path.Combine(directory, LiveRecoveryValidationAttemptSummary.FileName), TestContext.Current.CancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.Enabled.ShouldBeTrue();
            summary.RunId.ShouldBe(RunId);
            summary.StartedAtUtc.ShouldBe(started);
            summary.CompletedAtUtc.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(started);
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.AlertsDeliveredByJob[LiveRecoveryValidationJobs.Continuity].ShouldBe(1);
            summary.AlertsDeliveredByJob[LiveRecoveryValidationJobs.ControlledLossPath].ShouldBe(0);
            summary.AlertsDeliveredByJob[LiveRecoveryValidationJobs.ProjectionRebuild].ShouldBe(failedStage >= 2 ? 1 : 0);
            summary.AlertsDeliveredByJob[LiveRecoveryValidationJobs.ScopedOutage].ShouldBe(failedStage >= 3 ? 1 : 0);
            if (canceled)
            {
                ((OperationCanceledException)observed).CancellationToken.ShouldBe(caller.Token);
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>A retention failure preserves both the original and filesystem exceptions.</summary>
    [Fact]
    public async Task SummaryWriteFailurePreservesBothFailures()
    {
        string path = Path.GetTempFileName();
        IOException primary = new("stage failure");
        try
        {
            AggregateException failure = await Should.ThrowAsync<AggregateException>(async () =>
                await LiveRecoverySweep.RunRecoveryAttemptAsync(
                    () => ValueTask.FromException(primary), path, true, RunId, DateTimeOffset.UtcNow,
                    new InMemoryOperatorAlertSink(), TimeSpan.FromSeconds(5)).ConfigureAwait(true)).ConfigureAwait(true);
            failure.InnerExceptions.Count.ShouldBe(2);
            failure.InnerExceptions[0].ShouldBeSameAs(primary);
            failure.InnerExceptions[1].ShouldBeOfType<IOException>();
            File.Exists(path).ShouldBeTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Controlled loss retains its real fourth-job marker together with the outer failed summary.</summary>
    [Fact]
    public async Task ControlledLossFailureRetainsBothIndependentArtifacts()
    {
        string root = Path.Combine(Path.GetTempPath(), $"recovery-attempt-{Guid.NewGuid():N}");
        string markers = Path.Combine(root, "markers");
        FileRecoveryValidationEvidenceRetentionFailureSink sink = new(markers, Path.Combine(root, "evidence"));
        IOException primary = new("controlled loss failure");
        try
        {
            Exception observed = await Should.ThrowAsync<IOException>(async () =>
                await LiveRecoverySweep.RunRecoveryAttemptAsync(async () =>
                {
                    _ = await LiveRecoverySweep.RunControlledLossAndRetainAsync(
                        _ => ValueTask.FromException<ControlledLossPathReport>(primary),
                        (_, _) => ValueTask.CompletedTask, sink, RunId, TimeSpan.FromSeconds(5),
                        TestContext.Current.CancellationToken).ConfigureAwait(true);
                }, markers, true, RunId, DateTimeOffset.UtcNow, new InMemoryOperatorAlertSink(),
                    TimeSpan.FromSeconds(5)).ConfigureAwait(true)).ConfigureAwait(true);
            observed.ShouldBeSameAs(primary);
            string markerFile = Directory.GetFiles(markers, "*.retention-failure.json").ShouldHaveSingleItem();
            RecoveryValidationEvidenceRetentionFailureMarker marker = JsonSerializer.Deserialize<RecoveryValidationEvidenceRetentionFailureMarker>(
                await File.ReadAllTextAsync(markerFile, TestContext.Current.CancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            marker.JobId.ShouldBe(LiveRecoveryValidationJobs.ControlledLossPath);
            marker.RunId.ShouldBe(RunId);
            marker.IsValid().ShouldBeTrue();
            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(Path.Combine(markers, LiveRecoveryValidationAttemptSummary.FileName), TestContext.Current.CancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.RunId.ShouldBe(RunId);
            Directory.Exists(Path.Combine(root, "evidence")).ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>An exhausted independent budget preserves the stage failure and retention cancellation.</summary>
    [Fact]
    public async Task ExhaustedSummaryBudgetPreservesPrimaryFailureAndCancellation()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"recovery-attempt-{Guid.NewGuid():N}");
        IOException primary = new("stage failure");
        AggregateException failure = await Should.ThrowAsync<AggregateException>(async () =>
            await LiveRecoverySweep.RunRecoveryAttemptAsync(() => ValueTask.FromException(primary),
                directory, true, RunId, DateTimeOffset.UtcNow, new InMemoryOperatorAlertSink(),
                TimeSpan.Zero).ConfigureAwait(true)).ConfigureAwait(true);
        failure.InnerExceptions.Count.ShouldBe(2);
        failure.InnerExceptions[0].ShouldBeSameAs(primary);
        ((OperationCanceledException)failure.InnerExceptions[1]).CancellationToken.IsCancellationRequested.ShouldBeTrue();
        Directory.Exists(directory).ShouldBeFalse();
    }

    /// <summary>A late validation failure supersedes a previously retained successful domain summary.</summary>
    [Fact]
    public async Task LateFailureReplacesSuccessfulSummaryWithIncompleteObservedState()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"recovery-attempt-{Guid.NewGuid():N}");
        string path = Path.Combine(directory, LiveRecoveryValidationAttemptSummary.FileName);
        InMemoryOperatorAlertSink alerts = new();
        IOException primary = new("late validation failure");
        DateTimeOffset started = DateTimeOffset.UtcNow;
        try
        {
            _ = await Should.ThrowAsync<IOException>(async () =>
                await LiveRecoverySweep.RunRecoveryAttemptAsync(async () =>
                {
                    Directory.CreateDirectory(directory);
                    await File.WriteAllTextAsync(path, "{\"latestAttemptCompletedSuccessfully\":true}", TestContext.Current.CancellationToken).ConfigureAwait(true);
                    await alerts.EmitAsync(new(OperatorAlertKind.ScopedOutageDegradationBreach, "validation_failed", "tenant-a", "validation", RunId, started),
                        TestContext.Current.CancellationToken).ConfigureAwait(true);
                    throw primary;
                }, directory, true, RunId, started, alerts, TimeSpan.FromSeconds(5)).ConfigureAwait(true)).ConfigureAwait(true);
            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.AlertsDeliveredByJob[LiveRecoveryValidationJobs.ScopedOutage].ShouldBe(1);
            summary.StartedAtUtc.ShouldBe(started);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Application teardown failures invalidate the successful summary and preserve any coordinator failure.</summary>
    /// <param name="coordinatorFails">Whether the coordinator already failed when teardown starts.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationTeardownFailureRetainsIncompleteSummaryAndOriginalFailures(bool coordinatorFails)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("recovery-teardown-");
        string path = Path.Combine(directory.FullName, LiveRecoveryValidationAttemptSummary.FileName);
        DateTimeOffset started = DateTimeOffset.UtcNow;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        IOException coordinatorFailure = new("Coordinator failed.");
        IOException teardownFailure = new("Application disposal failed.");
        try
        {
            Exception? observed = await Record.ExceptionAsync(() => LiveRecoverySweep.RunRecoveryAttemptAsync(
                () => LiveRecoverySweep.RunWithTeardownAsync(
                    async () =>
                    {
                        if (coordinatorFails)
                        {
                            throw coordinatorFailure;
                        }

                        await File.WriteAllTextAsync(path, "{\"latestAttemptCompletedSuccessfully\":true}", cancellationToken)
                            .ConfigureAwait(true);
                    },
                    () => ValueTask.FromException(teardownFailure)),
                directory.FullName,
                enabled: true,
                RunId,
                started,
                new InMemoryOperatorAlertSink(),
                TimeSpan.FromSeconds(5)).AsTask()).ConfigureAwait(true);

            if (coordinatorFails)
            {
                IReadOnlyList<Exception> failures = observed.ShouldBeOfType<AggregateException>().InnerExceptions;
                failures.Count.ShouldBe(2);
                failures[0].ShouldBeSameAs(coordinatorFailure);
                failures[1].ShouldBeSameAs(teardownFailure);
            }
            else
            {
                observed.ShouldBeSameAs(teardownFailure);
            }

            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.RunId.ShouldBe(RunId);
            summary.StartedAtUtc.ShouldBe(started);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Application, builder, and catalog teardown faults preserve the original coordinator failure in disposal order.</summary>
    [Fact]
    public async Task NestedTopologyTeardownsPreserveEveryFailureAndRetainIncompleteSummary()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("recovery-topology-teardown-");
        IOException coordinatorFailure = new("Coordinator failed.");
        IOException applicationFailure = new("Application disposal failed.");
        IOException builderFailure = new("Builder disposal failed.");
        IOException catalogFailure = new("Catalog disposal failed.");
        List<Exception> observedOrder = [];
        DateTimeOffset started = DateTimeOffset.UtcNow;
        try
        {
            AggregateException reported = await Should.ThrowAsync<AggregateException>(() =>
                LiveRecoverySweep.RunRecoveryAttemptAsync(
                    () => LiveRecoverySweep.RunWithTeardownAsync(RunBuilderAsync, () => Fail(catalogFailure)),
                    directory.FullName,
                    enabled: true,
                    RunId,
                    started,
                    new InMemoryOperatorAlertSink(),
                    TimeSpan.FromSeconds(5)).AsTask()).ConfigureAwait(true);

            reported.InnerExceptions[1].ShouldBeSameAs(catalogFailure);
            AggregateException builder = reported.InnerExceptions[0].ShouldBeOfType<AggregateException>();
            builder.InnerExceptions[1].ShouldBeSameAs(builderFailure);
            AggregateException application = builder.InnerExceptions[0].ShouldBeOfType<AggregateException>();
            application.InnerExceptions[0].ShouldBeSameAs(coordinatorFailure);
            application.InnerExceptions[1].ShouldBeSameAs(applicationFailure);
            observedOrder.ShouldBe([coordinatorFailure, applicationFailure, builderFailure, catalogFailure]);

            string summaryPath = Path.Combine(directory.FullName, LiveRecoveryValidationAttemptSummary.FileName);
            LiveRecoveryValidationAttemptSummary summary = JsonSerializer.Deserialize<LiveRecoveryValidationAttemptSummary>(
                await File.ReadAllTextAsync(summaryPath, TestContext.Current.CancellationToken).ConfigureAwait(true),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)).ShouldNotBeNull();
            summary.LatestAttemptCompletedSuccessfully.ShouldBeFalse();
            summary.RunId.ShouldBe(RunId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        ValueTask RunBuilderAsync()
            => LiveRecoverySweep.RunWithTeardownAsync(
                () => LiveRecoverySweep.RunWithTeardownAsync(() => Fail(coordinatorFailure), () => Fail(applicationFailure)),
                () => Fail(builderFailure));

        ValueTask Fail(Exception failure)
        {
            observedOrder.Add(failure);
            return ValueTask.FromException(failure);
        }
    }

    /// <summary>A successful sequence preserves its existing final summary without creating a failure record.</summary>
    [Fact]
    public async Task SuccessfulSequencePreservesItsFinalSummary()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"recovery-attempt-{Guid.NewGuid():N}");
        string summary = Path.Combine(directory, LiveRecoveryValidationAttemptSummary.FileName);
        try
        {
            await LiveRecoverySweep.RunRecoveryAttemptAsync(() =>
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(summary, "completed-summary");
                return ValueTask.CompletedTask;
            }, directory, true, RunId, DateTimeOffset.UtcNow, new InMemoryOperatorAlertSink(), TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            (await File.ReadAllTextAsync(summary, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe("completed-summary");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
