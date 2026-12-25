using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Lifecycle;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Queries;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle.Workflows;

/// <summary>Verifies Story 2.12 hosted workflow configuration, Retry Profile v1, lease expiry, dead-lettering, fairness, and SLO monitoring.</summary>
public sealed class CorrectionPropagationProductionTopologyTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("statestore")]
    [InlineData("STATESTORE")]
    [InlineData("chatbot-statestore")]
    public void WorkflowOptionsMustRejectEmptyOrSharedStateStoreNames(string invalidStoreName)
    {
        CorrectionPropagationWorkflowOptions options = new() { StateStoreName = invalidStoreName };
        _ = Should.Throw<InvalidOperationException>(() => options.ValidateAndResolveProfile());
    }

    [Fact]
    public void WorkflowOptionsMustAcceptDedicatedWorkflowStateStoreAndStricterRetryProfile()
    {
        CorrectionPropagationWorkflowOptions options = new()
        {
            StateStoreName = ChatBotReadModelStoreNames.WorkflowStateStoreName,
            RetryProfileVersion = "retry-profile.v1.strict",
            MaxAutomaticRetries = 2,
            InitialBackoff = TimeSpan.FromSeconds(1),
            MaxBackoff = TimeSpan.FromSeconds(30),
            ActivityLeaseDuration = TimeSpan.FromSeconds(15),
            AdditionalTerminalReasons = [CorrectionPropagationWorkflowFailureCodes.StoreUnavailable],
        };

        CorrectionPropagationRetryProfile profile = options.ValidateAndResolveProfile();
        profile.Version.ShouldBe("retry-profile.v1.strict");
        profile.MaxAutomaticRetries.ShouldBe(2);
        profile.MaxTotalAttempts.ShouldBe(3);
        profile.ActivityLeaseDuration.ShouldBe(TimeSpan.FromSeconds(15));
        profile.IsExplicitlyTerminal(CorrectionPropagationWorkflowFailureCodes.StoreUnavailable).ShouldBeTrue();
        profile.IsRetryable(CorrectionPropagationWorkflowFailureCodes.StoreUnavailable).ShouldBeFalse();
        profile.IsRetryable(CorrectionPropagationWorkflowFailureCodes.LeaseExpired).ShouldBeTrue();
    }

    [Fact]
    public void WorkflowOptionsMustRejectRelaxedRetryCeilingsCapsAndUnapprovedVersions()
    {
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { MaxAutomaticRetries = 5 }.ValidateAndResolveProfile());
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { MaxBackoff = TimeSpan.FromMinutes(3) }.ValidateAndResolveProfile());
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { RetryProfileVersion = "retry-profile.v2" }.ValidateAndResolveProfile());
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { RetryProfileVersion = "retry-profile.v1." }.ValidateAndResolveProfile());
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { RetryProfileVersion = "retry-profile.v1.secret" }.ValidateAndResolveProfile());
        _ = Should.Throw<InvalidOperationException>(() =>
            new CorrectionPropagationWorkflowOptions { ActivityLeaseDuration = TimeSpan.FromMinutes(10) }.ValidateAndResolveProfile());
    }

    [Fact]
    public async Task UnknownOwnerFailureCodeFailsClosedWithoutBlindRetriesAndKeepsZeroRetryCount()
    {
        CorrectionPropagationHarness harness = new();
        InMemoryCorrectionPropagationDeadLetterStore deadLetters = new();
        string targetKey = harness.Manifest.StoreKeys[0];
        int calls = 0;

        CorrectionPropagationActivityCatalog customCatalog = new(
            harness.Manifest.Items.DistinctBy(item => item.Kind).Select<CorrectionImpactItem, ICorrectionPropagationStoreActivity>(item =>
                item.StoreKey == targetKey
                    ? new DelegateStoreActivity(item.Kind, item.ActorId, (req, _) =>
                    {
                        calls++;
                        return ValueTask.FromResult(new CorrectionPropagationActivityResult(
                            req.StoreKey,
                            "failed",
                            "unknown_vendor_error",
                            harness.UtcNow));
                    })
                    : new ControlledCorrectionOwner(harness, item.Kind, item.ActorId)));

        DeadLetterAwareSteps steps = new(harness, customCatalog, deadLetters);
        CorrectionPropagationWorkflowResult result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, steps);

        calls.ShouldBe(1);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        result.FailureReasonCode.ShouldBe("unknown_vendor_error");

        CorrectionPropagationDeadLetterEntry entry = (await deadLetters.TryGetAsync(
            harness.Request.TenantId,
            harness.Request.WorkflowInstanceId,
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
        entry.AttemptCount.ShouldBe(1);
        entry.TerminalReasonCode.ShouldBe("unknown_vendor_error");

        OperationStatusRecord status = (await harness.Status.TryGetAsync(
            harness.Request.TenantId,
            harness.Request.OperationId,
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
        status.WorkflowRetryCount.ShouldBe(0);
        status.RetryCount.ShouldBe(0);
    }

    [Fact]
    public async Task StricterZeroRetryProfileExecutesStrictlyOneAttemptWithNoPostDelayRetry()
    {
        CorrectionPropagationHarness harness = new();
        InMemoryCorrectionPropagationDeadLetterStore deadLetters = new();
        CorrectionPropagationRequest zeroRetryRequest = harness.Request with
        {
            RetryProfileVersion = "retry-profile.v1.zero",
            MaxAutomaticRetries = 0,
        };
        string failingKey = harness.Manifest.StoreKeys[0];
        int calls = 0;

        CorrectionPropagationActivityCatalog customCatalog = new(
            harness.Manifest.Items.DistinctBy(item => item.Kind).Select<CorrectionImpactItem, ICorrectionPropagationStoreActivity>(item =>
                item.StoreKey == failingKey
                    ? new DelegateStoreActivity(item.Kind, item.ActorId, (req, _) =>
                    {
                        calls++;
                        return ValueTask.FromResult(new CorrectionPropagationActivityResult(
                            req.StoreKey,
                            "failed",
                            CorrectionPropagationWorkflowFailureCodes.StoreUnavailable,
                            harness.UtcNow));
                    })
                    : new ControlledCorrectionOwner(harness, item.Kind, item.ActorId)));

        DeadLetterAwareSteps steps = new(harness, customCatalog, deadLetters);
        CorrectionPropagationWorkflowResult result = await CorrectionPropagationWorkflowRunner.RunAsync(zeroRetryRequest, steps);

        calls.ShouldBe(1);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        CorrectionPropagationDeadLetterEntry entry = (await deadLetters.TryGetAsync(
            zeroRetryRequest.TenantId,
            zeroRetryRequest.WorkflowInstanceId,
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
        entry.AttemptCount.ShouldBe(1);
        entry.RetryProfileVersion.ShouldBe("retry-profile.v1.zero");
    }

    [Fact]
    public async Task WorkflowHealthCheckReportsMetadataOnlyHealthyAndUnhealthyStates()
    {
        DateTimeOffset now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        StubRuntime healthyRuntime = new(new CorrectionPropagationWorkflowRuntimeStatus(
            true,
            "available",
            CorrectionPropagationWorkflowFailureCodes.None,
            now,
            ChatBotReadModelStoreNames.WorkflowStateStoreName,
            CorrectionPropagationRetryProfile.VersionV1));
        HealthCheckResult healthy = await new CorrectionPropagationWorkflowHealthCheck(healthyRuntime)
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        healthy.Status.ShouldBe(HealthStatus.Healthy);
        healthy.Data["workflowStateStore"].ShouldBe(ChatBotReadModelStoreNames.WorkflowStateStoreName);
        healthy.Data["retryProfileVersion"].ShouldBe(CorrectionPropagationRetryProfile.VersionV1);

        StubRuntime unhealthyRuntime = new(new CorrectionPropagationWorkflowRuntimeStatus(
            false,
            CorrectionPropagationWorkflowStatuses.RuntimeUnavailable,
            CorrectionPropagationWorkflowFailureCodes.WorkflowUnavailable,
            now,
            ChatBotReadModelStoreNames.WorkflowStateStoreName,
            CorrectionPropagationRetryProfile.VersionV1));
        HealthCheckResult unhealthy = await new CorrectionPropagationWorkflowHealthCheck(unhealthyRuntime)
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        unhealthy.Status.ShouldBe(HealthStatus.Unhealthy);
        unhealthy.Data["reasonCode"].ShouldBe(CorrectionPropagationWorkflowFailureCodes.WorkflowUnavailable);
    }

    [Fact]
    public void CorrectionRequestCarriesExpectedRevisionAndRetryProfileAndRejectsTampering()
    {
        CorrectionPropagationHarness harness = new();
        CorrectionPropagationRequest valid = harness.Request with
        {
            ExpectedRevision = harness.Manifest.SourceVersion - 1,
            AuthorityReference = AssociationRoutingAudit.Digest("authority-proof"),
            PolicySnapshotVersion = "policy-v1",
            RetryProfileVersion = CorrectionPropagationRetryProfile.VersionV1,
            MaxAutomaticRetries = 3,
        };
        harness.Manifest.Matches(valid).ShouldBeTrue();

        CorrectionPropagationRequest wrongRevision = valid with { ExpectedRevision = harness.Manifest.SourceVersion };
        harness.Manifest.Matches(wrongRevision).ShouldBeFalse();

        CorrectionPropagationRequest relaxedProfile = valid with { MaxAutomaticRetries = 10 };
        harness.Manifest.Matches(relaxedProfile).ShouldBeFalse();

        CorrectionPropagationRequest unknownProfile = valid with { RetryProfileVersion = "retry-profile.v99" };
        harness.Manifest.Matches(unknownProfile).ShouldBeFalse();
    }

    [Fact]
    public void RetryProfileBackoffIsDeterministicPerInstanceBoundedAndSpreadsAcrossTenants()
    {
        CorrectionPropagationRetryProfile profile = CorrectionPropagationRetryProfile.DefaultV1;
        string alphaInstance = "tenant-alpha:chatbot:correction-propagation:assoc-1:corr-1:2";
        string betaInstance = "tenant-beta:chatbot:correction-propagation:assoc-1:corr-1:2";

        TimeSpan alphaFirst = profile.ComputeBackoff(alphaInstance, 1);
        TimeSpan alphaFirstReplay = profile.ComputeBackoff(alphaInstance, 1);
        TimeSpan alphaThird = profile.ComputeBackoff(alphaInstance, 3);
        TimeSpan betaFirst = profile.ComputeBackoff(betaInstance, 1);

        alphaFirst.ShouldBe(alphaFirstReplay);
        alphaFirst.ShouldBeGreaterThanOrEqualTo(CorrectionPropagationRetryProfile.MinJitterFloor);
        alphaFirst.ShouldBeLessThanOrEqualTo(profile.InitialBackoff);
        alphaThird.ShouldBeGreaterThanOrEqualTo(CorrectionPropagationRetryProfile.MinJitterFloor);
        alphaThird.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(8));
        alphaFirst.ShouldNotBe(betaFirst);
    }

    [Fact]
    public async Task PermanentFailureNeverBlindRetriesAndRecordsTenantPartitionedDeadLetter()
    {
        CorrectionPropagationHarness harness = new();
        InMemoryCorrectionPropagationDeadLetterStore deadLetters = new();
        string poisonStoreKey = harness.Manifest.StoreKeys[0];
        CorrectionImpactItem poisonItem = harness.Manifest.Items.Single(item => item.StoreKey == poisonStoreKey);
        int poisonCalls = 0;

        CorrectionPropagationActivityCatalog customCatalog = new(
            harness.Manifest.Items.DistinctBy(item => item.Kind).Select<CorrectionImpactItem, ICorrectionPropagationStoreActivity>(item =>
                item.StoreKey == poisonStoreKey
                    ? new DelegateStoreActivity(item.Kind, item.ActorId, (req, _) =>
                    {
                        poisonCalls++;
                        return ValueTask.FromResult(new CorrectionPropagationActivityResult(
                            req.StoreKey,
                            "failed",
                            "owner_permanent_rejection",
                            harness.UtcNow));
                    })
                    : new ControlledCorrectionOwner(harness, item.Kind, item.ActorId)));

        DeadLetterAwareSteps steps = new(harness, customCatalog, deadLetters);
        CorrectionPropagationWorkflowResult result = await CorrectionPropagationWorkflowRunner.RunAsync(harness.Request, steps);

        poisonCalls.ShouldBe(1);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        result.FailureReasonCode.ShouldBe("owner_permanent_rejection");

        GovernedOperationState state = await harness.Request.ReadCurrentAsync(harness);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
        state.CorrectionPropagationCompletedAtUtc.ShouldBeNull();

        CorrectionPropagationDeadLetterEntry? entry = await deadLetters.TryGetAsync(
            harness.Request.TenantId,
            harness.Request.WorkflowInstanceId,
            TestContext.Current.CancellationToken);
        entry.ShouldNotBeNull();
        entry.RetryProfileVersion.ShouldBe(CorrectionPropagationRetryProfile.VersionV1);
        entry.TerminalReasonCode.ShouldBe("owner_permanent_rejection");
        entry.RemainingStoreKeys.ShouldBe([poisonStoreKey]);
        entry.OwnerRole.ShouldBe(DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole);
        entry.ManualRecoveryCommand.ShouldBe(nameof(RequestFailedWorkflowRetry));

        harness.Audit.Envelopes.ShouldContain(envelope =>
            envelope.Decision == "dead-letter" &&
            envelope.SourceEvidenceRefs.Contains($"retry-profile:{CorrectionPropagationRetryProfile.VersionV1}"));
        harness.Audit.Envelopes.ShouldContain(envelope =>
            envelope.Decision == "dispatch" &&
            envelope.SourceEvidenceRefs.Contains($"retry-profile:{CorrectionPropagationRetryProfile.VersionV1}"));

        // Cross-tenant dead-letter read must fail closed.
        (await deadLetters.TryGetAsync("tenant-beta", harness.Request.WorkflowInstanceId, TestContext.Current.CancellationToken))
            .ShouldBeNull();
    }

    [Fact]
    public async Task ActivityLeaseExpiryRecordsExplicitLeaseExpiredReasonAndRetriesIdempotently()
    {
        CorrectionPropagationHarness harness = new();
        CorrectionPropagationRequest shortLeaseRequest = harness.Request with
        {
            ActivityLeaseDuration = TimeSpan.FromMilliseconds(120),
            RetryProfileVersion = CorrectionPropagationRetryProfile.VersionV1,
        };
        string slowKey = harness.Manifest.StoreKeys[0];
        CorrectionImpactItem slowItem = harness.Manifest.Items.Single(item => item.StoreKey == slowKey);
        int slowCalls = 0;

        CorrectionPropagationActivityCatalog customCatalog = new(
            harness.Manifest.Items.DistinctBy(item => item.Kind).Select<CorrectionImpactItem, ICorrectionPropagationStoreActivity>(item =>
                item.StoreKey == slowKey
                    ? new DelegateStoreActivity(item.Kind, item.ActorId, async (req, token) =>
                    {
                        slowCalls++;
                        if (slowCalls == 1)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                        }

                        return await new ControlledCorrectionOwner(harness, item.Kind, item.ActorId)
                            .InvalidateAndRebuildAsync(req, token)
                            .ConfigureAwait(false);
                    })
                    : new ControlledCorrectionOwner(harness, item.Kind, item.ActorId)));

        DeadLetterAwareSteps steps = new(harness, customCatalog, new InMemoryCorrectionPropagationDeadLetterStore());
        CorrectionPropagationWorkflowResult result = await CorrectionPropagationWorkflowRunner.RunAsync(shortLeaseRequest, steps);

        slowCalls.ShouldBe(2);
        result.Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        GovernedOperationState state = await shortLeaseRequest.ReadCurrentAsync(harness);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.CorrectionAttempts.ShouldContain(attempt =>
            attempt.StoreKey == slowKey &&
            attempt.Outcome == "failed" &&
            attempt.FailureReasonCode == CorrectionPropagationWorkflowFailureCodes.LeaseExpired);
        state.CorrectionAttempts.Count(attempt => attempt.StoreKey == slowKey && attempt.Outcome == "success").ShouldBe(1);
    }

    [Fact]
    public async Task ReadModelDeadLetterStoreIsolatesPartitionsAcrossTenants()
    {
        InMemoryReadModelStore readModelStore = new();
        ReadModelCorrectionPropagationDeadLetterStore deadLetters = new(readModelStore);
        DateTimeOffset now = new(2026, 12, 25, 13, 0, 0, TimeSpan.Zero);
        CorrectionPropagationDeadLetterEntry alpha = new(
            "tenant-alpha", "assoc-1", "corr-1", "wf-alpha", "op-1", "cor-1",
            CorrectionPropagationRetryProfile.VersionV1, 5, "owner_permanent_rejection", ["store-a"],
            "operations", "escalate-to-operations", nameof(RequestFailedWorkflowRetry), now);
        CorrectionPropagationDeadLetterEntry beta = alpha with { TenantId = "tenant-beta", WorkflowInstanceId = "wf-beta" };

        CancellationToken token = TestContext.Current.CancellationToken;
        await deadLetters.RecordAsync(alpha, token);
        await deadLetters.RecordAsync(beta, token);

        CorrectionPropagationDeadLetterEntry? loadedAlpha = await deadLetters.TryGetAsync("tenant-alpha", "wf-alpha", token);
        loadedAlpha.ShouldNotBeNull();
        loadedAlpha.TenantId.ShouldBe("tenant-alpha");
        loadedAlpha.WorkflowInstanceId.ShouldBe("wf-alpha");
        loadedAlpha.RetryProfileVersion.ShouldBe(CorrectionPropagationRetryProfile.VersionV1);
        loadedAlpha.TerminalReasonCode.ShouldBe("owner_permanent_rejection");
        loadedAlpha.RemainingStoreKeys.ShouldBe(["store-a"]);
        loadedAlpha.ManualRecoveryCommand.ShouldBe(nameof(RequestFailedWorkflowRetry));

        (await deadLetters.TryGetAsync("tenant-alpha", "wf-beta", token)).ShouldBeNull();
        (await deadLetters.ListForTenantAsync("tenant-alpha", token)).Select(static e => e.WorkflowInstanceId).ShouldBe(["wf-alpha"]);
        (await deadLetters.ListForTenantAsync("tenant-beta", token)).Select(static e => e.WorkflowInstanceId).ShouldBe(["wf-beta"]);
    }

    [Fact]
    public async Task PoisonWorkflowInOneTenantDoesNotBlockHealthyTenantWorkflow()
    {
        CorrectionPropagationHarness alpha = new(tenant: "tenant-alpha");
        CorrectionPropagationHarness beta = new(tenant: "tenant-beta");
        InMemoryCorrectionPropagationDeadLetterStore sharedDeadLetters = new();

        string poisonKey = alpha.Manifest.StoreKeys[0];
        CorrectionPropagationActivityCatalog alphaCatalog = new(
            alpha.Manifest.Items.DistinctBy(item => item.Kind).Select<CorrectionImpactItem, ICorrectionPropagationStoreActivity>(item =>
                item.StoreKey == poisonKey
                    ? new DelegateStoreActivity(item.Kind, item.ActorId, (req, _) => ValueTask.FromResult(
                        new CorrectionPropagationActivityResult(req.StoreKey, "failed", "owner_permanent_rejection", alpha.UtcNow)))
                    : new ControlledCorrectionOwner(alpha, item.Kind, item.ActorId)));

        Task<CorrectionPropagationWorkflowResult> alphaTask = CorrectionPropagationWorkflowRunner.RunAsync(
            alpha.Request,
            new DeadLetterAwareSteps(alpha, alphaCatalog, sharedDeadLetters));
        Task<CorrectionPropagationWorkflowResult> betaTask = CorrectionPropagationWorkflowRunner.RunAsync(
            beta.Request,
            new DeadLetterAwareSteps(beta, beta.Catalog, sharedDeadLetters));

        CorrectionPropagationWorkflowResult[] results = await Task.WhenAll(alphaTask, betaTask);
        results[0].Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        results[1].Status.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);

        (await alpha.Request.ReadCurrentAsync(alpha)).AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
        (await beta.Request.ReadCurrentAsync(beta)).AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        (await sharedDeadLetters.ListForTenantAsync("tenant-alpha", TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
        (await sharedDeadLetters.ListForTenantAsync("tenant-beta", TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task OperationsSloMonitorEnforcesDelayedP2IdempotentlyAndSurfacesOwnerAndActionOnStatus()
    {
        CorrectionPropagationHarness harness = new();
        OperationStatusWorkflowStatusSink statusSink = new(harness.Status, harness);
        CorrectionPropagationSloMonitor monitor = new(harness, harness.Alerts, harness.Audit, harness, statusSink: statusSink);

        CancellationToken token = TestContext.Current.CancellationToken;
        (await monitor.EvaluateOverdueAsync(harness.Request, cancellationToken: token)).Outcome.ShouldBe("not-overdue");

        harness.UtcNow = harness.Manifest.EstimatedCompletionAtUtc.AddSeconds(5);
        CorrectionPropagationSloMonitorResult first = await monitor.EvaluateOverdueAsync(harness.Request, cancellationToken: token);
        first.Outcome.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        first.IncidentId.ShouldBe(harness.Manifest.IncidentId);
        first.OwnerRole.ShouldBe(DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole);
        first.NextSafeAction.ShouldBe(DaprCorrectionPropagationCoordinator.DelayedNextSafeAction);
        first.ManualRecoveryCommand.ShouldBe(nameof(RequestFailedWorkflowRetry));

        // Second evaluation converges on the exact same committed incident without duplicate alerts or clobbering retry count.
        await statusSink.ReportAsync(harness.Request, CorrectionPropagationWorkflowStatuses.Retrying, 2,
            CorrectionPropagationWorkflowFailureCodes.StoreUnavailable, token);
        int alertsBeforeRepeat = harness.Alerts.Alerts.Count;
        CorrectionPropagationSloMonitorResult second = await monitor.EvaluateOverdueAsync(harness.Request, cancellationToken: token);
        second.Outcome.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        second.IncidentId.ShouldBe(harness.Manifest.IncidentId);
        harness.Alerts.Alerts.Count.ShouldBe(alertsBeforeRepeat);
        OperationStatusRecord statusAfterRepeat = (await harness.Status.TryGetAsync(harness.Request.TenantId, harness.Request.OperationId, token))
            .ShouldNotBeNull();
        statusAfterRepeat.WorkflowRetryCount.ShouldBe(2);

        // Unreadable/missing stream returns typed Unconfirmed instead of throwing.
        CorrectionPropagationSloMonitor unreadableMonitor = new(
            new MissingStreamWriter(), harness.Alerts, harness.Audit, harness, statusSink: statusSink);
        (await unreadableMonitor.EvaluateOverdueAsync(harness.Request, cancellationToken: token))
            .Outcome.ShouldBe(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);

        // Restore delayed status for the query assertion below.
        await statusSink.ReportAsync(harness.Request, CorrectionPropagationWorkflowStatuses.Delayed, 2,
            CorrectionPropagationWorkflowFailureCodes.SloExceeded, token);
        GovernedOperationState state = await harness.Request.ReadCurrentAsync(harness, requireStart: false);
        state.AssociationLifecycleState.ShouldBe(LifecycleState.CorrectionDelayed);
        state.CorrectionIncident!.Severity.ShouldBe("P2");

        QueryEnvelope query = new(
            harness.Request.TenantId,
            "chatbot",
            harness.Request.OperationId,
            ChatBotReadQueryTypes.OperationStatus,
            JsonSerializer.SerializeToUtf8Bytes(new OperationStatusQuery(harness.Request.OperationId, null), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            harness.Request.CorrelationId,
            "actor-alpha");
        QueryResult statusResult = await new OperationStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal()),
            TrustedAuthorityFixture.Authorizer(harness, new SyntheticOwnerAuthorityProvider(harness)),
            harness.Status,
            harness).ExecuteAsync(query, token);
        statusResult.Success.ShouldBeTrue();
        JsonElement payload = statusResult.GetPayload();
        payload.GetProperty("workflowInstanceId").GetString().ShouldBe(harness.Request.WorkflowInstanceId);
        payload.GetProperty("workflowStatus").GetString().ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        payload.GetProperty("ownerRole").GetString().ShouldBe(DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole);
        payload.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe("escalate");
        payload.GetProperty("correlationId").GetString().ShouldBe(harness.Request.CorrelationId);
    }

    private sealed class MissingStreamWriter : ICorrectionPropagationCommandWriter
    {
        public ValueTask<GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult<GovernedOperationState?>(null);

        public ValueTask SubmitAsync<TCommand>(CorrectionPropagationRequest request, string commandType, TCommand command, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private sealed class StubRuntime(CorrectionPropagationWorkflowRuntimeStatus status) : ICorrectionPropagationWorkflowRuntime
    {
        public bool IsAvailable => status.IsAvailable;
        public ValueTask ScheduleAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<CorrectionPropagationWorkflowRuntimeStatus> CheckAsync(CancellationToken cancellationToken) => ValueTask.FromResult(status);
    }

    private sealed class DelegateStoreActivity(
        string storeKey,
        string? actorId,
        Func<CorrectionPropagationActivityRequest, CancellationToken, ValueTask<CorrectionPropagationActivityResult>> handler)
        : ICorrectionPropagationStoreActivity
    {
        public string StoreKey => storeKey;
        public string? ActorId => actorId;
        public ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
            CorrectionPropagationActivityRequest request,
            CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class DeadLetterAwareSteps(
        CorrectionPropagationHarness harness,
        ICorrectionPropagationActivityCatalog catalog,
        ICorrectionPropagationDeadLetterStore deadLetters) : ICorrectionPropagationWorkflowSteps
    {
        public DateTimeOffset CurrentUtc => harness.CurrentUtc;
        public void SetStatus(CorrectionPropagationWorkflowProgress progress) => harness.SetStatus(progress);
        public Task<IReadOnlyList<string>> CallScopeAsync(CorrectionPropagationRequest request) => harness.CallScopeAsync(request);
        public Task<string> CallResolveCorrectedCaseAsync(CorrectionPropagationRequest request) => harness.CallResolveCorrectedCaseAsync(request);
        public Task CallRetryStatusAsync(CorrectionPropagationRetryStatusInput input) => harness.CallRetryStatusAsync(input);
        public Task CallStartAsync(CorrectionPropagationStartInput input) => harness.CallStartAsync(input);
        public Task<CorrectionPropagationActivityResult> CallStoreAsync(CorrectionPropagationStoreActivityInput input)
            => new CorrectionPropagationRunStoreActivity(catalog, harness, audit: harness.Audit, caseResolver: harness, clock: harness)
                .RunAsync(null!, input);
        public Task CreateTimerAsync(TimeSpan delay) => harness.CreateTimerAsync(delay);
        public Task CallCompleteAsync(CorrectionPropagationRequest request) => harness.CallCompleteAsync(request);
        public Task<string> CallDelayAsync(CorrectionPropagationDelayInput input) => harness.CallDelayAsync(input);
        public Task<bool> CallDeadLetterAsync(CorrectionPropagationDeadLetterInput input)
            => new CorrectionPropagationDeadLetterActivity(
                deadLetters,
                harness.Audit,
                harness.Alerts,
                harness,
                statusSink: new OperationStatusWorkflowStatusSink(harness.Status, harness))
                .RunAsync(null!, input);
    }

    private sealed class InMemoryReadModelStore : IReadModelStore
    {
        private readonly Dictionary<string, (string Json, string ETag)> _items = new(StringComparer.Ordinal);
        private int _etag;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            string fullKey = $"{storeName}:{key}";
            if (!_items.TryGetValue(fullKey, out (string Json, string ETag) entry))
            {
                return Task.FromResult(new ReadModelEntry<TValue>(null, null));
            }

            TValue? value = JsonSerializer.Deserialize<TValue>(entry.Json);
            return Task.FromResult(new ReadModelEntry<TValue>(value, entry.ETag));
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            string fullKey = $"{storeName}:{key}";
            if (_items.TryGetValue(fullKey, out (string Json, string ETag) existing) &&
                !string.Equals(existing.ETag, etag, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            string nextTag = (++_etag).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _items[fullKey] = (JsonSerializer.Serialize(value), nextTag);
            return Task.FromResult(true);
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            string fullKey = $"{storeName}:{key}";
            string nextTag = (++_etag).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _items[fullKey] = (JsonSerializer.Serialize(value), nextTag);
            return Task.CompletedTask;
        }
    }
}
