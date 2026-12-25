using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Dapr.Client;
using Dapr.Workflow;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Projections.DerivedStores;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>
/// Live hosted Dapr Workflow + Redis production-topology acceptance suite for Story 2.12 (AC 2, AC 3, AC 4, AC 5, AC 6, AC 7).
/// Exercises real <c>daprd</c>, <c>dapr_placement</c>, <c>dapr_scheduler</c>, Redis <c>chatbot-workflow-statestore</c>,
/// and Redis <c>chatbot-statestore</c> across success, worker+sidecar restart, duplicate start, transient failure + lease expiry,
/// SLO delay + P2 escalation, and poison dead-letter + multi-tenant fairness while keeping A6/A13 release gates intact.
/// </summary>
internal sealed class CorrectionPropagationHostedTopologyLiveTests(ITestOutputHelper output)
{
    private static string ResolveRedisHost()
        => Environment.GetEnvironmentVariable("Dapr__RedisHost") is { Length: > 0 } configured
            ? configured.Trim()
            : "127.0.0.1:6379";

    private static string ResolvePlacementHost()
        => Environment.GetEnvironmentVariable("Dapr__PlacementHostAddress") is { Length: > 0 } configured
            ? configured.Trim()
            : "127.0.0.1:50005";

    private static string ResolveSchedulerHost()
        => Environment.GetEnvironmentVariable("Dapr__SchedulerHostAddress") is { Length: > 0 } configured
            ? configured.Trim()
            : "127.0.0.1:50006";

    internal async Task RunHostedTopologySixScenarioMatrixAsync(CancellationToken cancellationToken)
    {
        TrivialGovernedCommandAspireE2eTests.RequireTier3Runtime(
            "Story 2.12 hosted workflow topology acceptance requires HEXALITH_CHATBOT_TIER3=1, Docker, Redis, and DAPR runtime.");

        string daprdPath = ResolveDaprdExecutable();
        string redisHost = ResolveRedisHost();
        string placementHost = ResolvePlacementHost();
        string schedulerHost = ResolveSchedulerHost();
        string runId = ChatBotCommandId.New().ToString().ToLowerInvariant()[..10];
        string alphaTenant = $"tenant-alpha-{runId}";
        string betaTenant = $"tenant-beta-{runId}";
        string appId = $"chatbot-wf-live-{runId}";
        string componentsDir = CreateComponentsDirectory(runId, redisHost);
        string configPath = Path.Combine(componentsDir, "accesscontrol.local.yaml");

        output.WriteLine(
            $"Story 2.12 live topology run: appId={appId}, redis={redisHost}, placement={placementHost}, "
            + $"scheduler={schedulerHost}, tenants=[{alphaTenant},{betaTenant}], "
            + $"workflowStore={ChatBotReadModelStoreNames.WorkflowStateStoreName}, "
            + $"readModelStore={ChatBotReadModelStoreNames.StateStoreName}, dotnet={Environment.Version}, "
            + $"utc={DateTimeOffset.UtcNow:O}, openGates=[A6,A13,A10,A11]");

        LiveControlledTopologyState shared = new();
        DaprSidecarProcess? sidecar = null;
        IHost? worker = null;

        try
        {
            sidecar = await DaprSidecarProcess.StartAsync(
                daprdPath, appId, componentsDir, configPath, placementHost, schedulerHost, cancellationToken)
                .ConfigureAwait(false);
            worker = await StartWorkerHostAsync(sidecar, shared, cancellationToken).ConfigureAwait(false);

            // Verify sidecar metadata exposes the dedicated workflow store and never EventStore's actor store.
            using (HttpClient metadataClient = new() { BaseAddress = sidecar.HttpUri, Timeout = TimeSpan.FromSeconds(15) })
            {
                string metadata = await metadataClient.GetStringAsync("/v1.0/metadata", cancellationToken).ConfigureAwait(false);
                metadata.ShouldContain($"\"name\":\"{ChatBotReadModelStoreNames.WorkflowStateStoreName}\"");
                metadata.ShouldContain($"\"name\":\"{ChatBotReadModelStoreNames.StateStoreName}\"");
                metadata.ShouldContain("\"name\":\"chatbot-pubsub\"");
                metadata.ShouldNotContain("\"name\":\"statestore\"");
            }

            // Verify live runtime health check reports available + dedicated store + Retry Profile v1.
            ICorrectionPropagationWorkflowRuntime runtime = worker.Services.GetRequiredService<ICorrectionPropagationWorkflowRuntime>();
            CorrectionPropagationWorkflowRuntimeStatus health = await runtime.CheckAsync(cancellationToken).ConfigureAwait(false);
            health.IsAvailable.ShouldBeTrue();
            health.Status.ShouldBe("available");
            health.WorkflowStateStoreName.ShouldBe(ChatBotReadModelStoreNames.WorkflowStateStoreName);
            health.RetryProfileVersion.ShouldBe(CorrectionPropagationRetryProfile.VersionV1);

            // Scenario 1: Success end-to-end across real daprd + Redis chatbot-workflow-statestore + chatbot-statestore.
            await RunSuccessScenarioAsync(worker, sidecar, shared, alphaTenant, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 1 (Success): PASSED");

            // Scenario 2: Worker + daprd sidecar restart mid-propagation without losing acknowledgements or repeating effects.
            (worker, sidecar) = await RunRestartScenarioAsync(
                worker, sidecar, shared, alphaTenant, daprdPath, appId, componentsDir, configPath, placementHost, schedulerHost, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 2 (Worker + Sidecar Restart): PASSED");

            // Scenario 3: Duplicate workflow start convergence on deterministic instance identity.
            await RunDuplicateConvergenceScenarioAsync(worker, shared, alphaTenant, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 3 (Duplicate Start Convergence): PASSED");

            // Scenario 4: Transient failure + activity lease expiry + Retry Profile v1 deterministic jittered backoff.
            await RunTransientFailureAndLeaseExpiryScenarioAsync(worker, shared, alphaTenant, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 4 (Transient Failure & Lease Expiry): PASSED");

            // Scenario 5: SLO breach + CorrectionDelayed P2 + operations monitor idempotency + late recovery.
            await RunDelayAndSloMonitorScenarioAsync(worker, shared, alphaTenant, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 5 (SLO Delay & P2 Escalation): PASSED");

            // Scenario 6: Poison permanent failure -> tenant-partitioned Redis dead-letter + multi-tenant fairness.
            await RunPoisonDeadLetterAndFairnessScenarioAsync(worker, shared, alphaTenant, betaTenant, cancellationToken).ConfigureAwait(false);
            output.WriteLine("Scenario 6 (Terminal Failure / Dead-Letter & Multi-Tenant Fairness): PASSED");
        }
        finally
        {
            if (worker is not null)
            {
                try { await worker.StopAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); } catch { /* best-effort */ }
                worker.Dispose();
            }

            if (sidecar is not null)
            {
                await sidecar.DisposeAsync().ConfigureAwait(false);
            }

            try { Directory.Delete(componentsDir, recursive: true); } catch { /* best-effort */ }
        }
    }

    private static async Task RunSuccessScenarioAsync(
        IHost worker,
        DaprSidecarProcess sidecar,
        LiveControlledTopologyState shared,
        string tenantId,
        CancellationToken cancellationToken)
    {
        CorrectionPropagationRequest request = shared.SeedCorrection(tenantId);
        await SeedInitialOperationStatusAsync(worker, request, cancellationToken).ConfigureAwait(false);

        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);

        WorkflowState state = await WaitForWorkflowTerminalAsync(worker, request.WorkflowInstanceId, TimeSpan.FromSeconds(45), cancellationToken)
            .ConfigureAwait(false);
        state.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);

        GovernedOperationState aggregate = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        aggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);
        aggregate.CorrectionPropagationCompletedAtUtc.ShouldNotBeNull();
        aggregate.CorrectionPropagationCompletedStoreCount.ShouldBe(request.ImpactManifest!.Items.Count);

        // Verify real Redis chatbot-statestore persisted the completed operation status.
        IOperationStatusStore statusStore = worker.Services.GetRequiredService<IOperationStatusStore>();
        OperationStatusRecord status = (await statusStore.TryGetAsync(request.TenantId, request.OperationId, cancellationToken).ConfigureAwait(false))
            .ShouldNotBeNull();
        status.WorkflowInstanceId.ShouldBe(request.WorkflowInstanceId);
        status.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        status.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
        status.CorrelationId.ShouldBe(request.CorrelationId);

        // Verify real Dapr workflow HTTP API state matches and contains no sensitive leakage.
        using HttpClient daprHttp = new() { BaseAddress = sidecar.HttpUri, Timeout = TimeSpan.FromSeconds(15) };
        string payload = await daprHttp.GetStringAsync(
            $"/v1.0-beta1/workflows/dapr/{Uri.EscapeDataString(request.WorkflowInstanceId)}",
            cancellationToken).ConfigureAwait(false);
        payload.ShouldContain("COMPLETED");
        payload.ShouldNotContain("sender@", Case.Insensitive);

        shared.Audit.Envelopes.ShouldContain(envelope =>
            envelope.TenantId == request.TenantId &&
            envelope.ResourceId == request.AssociationId &&
            envelope.SourceEvidenceRefs.Contains($"retry-profile:{CorrectionPropagationRetryProfile.VersionV1}"));
    }

    private static async Task<(IHost Worker, DaprSidecarProcess Sidecar)> RunRestartScenarioAsync(
        IHost worker,
        DaprSidecarProcess sidecar,
        LiveControlledTopologyState shared,
        string tenantId,
        string daprdPath,
        string appId,
        string componentsDir,
        string configPath,
        string placementHost,
        string schedulerHost,
        CancellationToken cancellationToken)
    {
        CorrectionPropagationRequest request = shared.SeedCorrection(tenantId);
        string firstKey = request.ImpactManifest!.StoreKeys[0];
        string secondKey = request.ImpactManifest.StoreKeys[1];
        string lastKey = request.ImpactManifest.StoreKeys[^1];
        TaskCompletionSource secondEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource crashInterrupt = new();

        shared.SetItemHook(request.CorrectionId, secondKey, async (req, attempt, token) =>
        {
            if (attempt == 1)
            {
                secondEntered.TrySetResult();
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(token, crashInterrupt.Token);
                await Task.Delay(TimeSpan.FromSeconds(30), linked.Token).ConfigureAwait(false);
            }

            return null;
        });

        await SeedInitialOperationStatusAsync(worker, request, cancellationToken).ConfigureAwait(false);
        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);

        // Wait until item 1 has committed and item 2 is blocked mid-flight.
        await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);

        // Verify mid-flight persisted status in real Redis chatbot-statestore BEFORE teardown.
        IOperationStatusStore preRestartStatusStore = worker.Services.GetRequiredService<IOperationStatusStore>();
        OperationStatusRecord preRestartStatus = (await preRestartStatusStore
            .TryGetAsync(request.TenantId, request.OperationId, cancellationToken)
            .ConfigureAwait(false)).ShouldNotBeNull();
        preRestartStatus.WorkflowInstanceId.ShouldBe(request.WorkflowInstanceId);
        preRestartStatus.CorrelationId.ShouldBe(request.CorrelationId);

        // Kill daprd FIRST while item 2 is still blocked so the workflow CANNOT finish before teardown,
        // then interrupt and stop the worker host.
        await sidecar.DisposeAsync().ConfigureAwait(false);
        crashInterrupt.Cancel();
        try { await worker.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { /* expected disconnect */ }
        worker.Dispose();

        // Prove workflow remained genuinely mid-flight after crash/teardown (non-vacuous restart proof).
        GovernedOperationState midState = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        midState.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Correcting);
        midState.CorrectionPropagationStores.ContainsKey(firstKey).ShouldBeTrue();
        midState.CorrectionPropagationStores[firstKey].IsSuccessful.ShouldBeTrue();
        midState.CorrectionPropagationCompletedStoreCount.ShouldBeLessThan(request.ImpactManifest.Items.Count);
        shared.GetOwnerCallCount(request.CorrectionId, firstKey).ShouldBe(1);
        shared.GetOwnerCallCount(request.CorrectionId, lastKey).ShouldBe(0);

        // Clear the mid-flight block and bring up a fresh daprd + fresh worker host on the same appId & Redis store.
        shared.ClearItemHook(request.CorrectionId, secondKey);
        DaprSidecarProcess restartedSidecar = await DaprSidecarProcess
            .StartAsync(daprdPath, appId, componentsDir, configPath, placementHost, schedulerHost, cancellationToken)
            .ConfigureAwait(false);
        IHost restartedWorker = await StartWorkerHostAsync(restartedSidecar, shared, cancellationToken)
            .ConfigureAwait(false);

        WorkflowState resumed = await WaitForWorkflowTerminalAsync(
            restartedWorker, request.WorkflowInstanceId, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
        resumed.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);

        // Item 1 committed before restart and MUST NOT be re-executed; final item MUST have executed after restart.
        shared.GetOwnerCallCount(request.CorrectionId, firstKey).ShouldBe(1);
        shared.GetOwnerCallCount(request.CorrectionId, lastKey).ShouldBe(1);

        GovernedOperationState finalAggregate = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        finalAggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);
        finalAggregate.CorrectionPropagationCompletedStoreCount.ShouldBe(request.ImpactManifest.Items.Count);

        IOperationStatusStore statusStore = restartedWorker.Services.GetRequiredService<IOperationStatusStore>();
        OperationStatusRecord status = (await statusStore.TryGetAsync(request.TenantId, request.OperationId, cancellationToken).ConfigureAwait(false))
            .ShouldNotBeNull();
        status.WorkflowInstanceId.ShouldBe(request.WorkflowInstanceId);
        status.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        status.CorrelationId.ShouldBe(request.CorrelationId);

        return (restartedWorker, restartedSidecar);
    }

    private static async Task RunDuplicateConvergenceScenarioAsync(
        IHost worker,
        LiveControlledTopologyState shared,
        string tenantId,
        CancellationToken cancellationToken)
    {
        CorrectionPropagationRequest request = shared.SeedCorrection(tenantId);
        string firstKey = request.ImpactManifest!.StoreKeys[0];
        await SeedInitialOperationStatusAsync(worker, request, cancellationToken).ConfigureAwait(false);

        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);
        // Duplicate start on the same deterministic WorkflowInstanceId must converge without throwing or duplicating effects.
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);

        WorkflowState state = await WaitForWorkflowTerminalAsync(worker, request.WorkflowInstanceId, TimeSpan.FromSeconds(45), cancellationToken)
            .ConfigureAwait(false);
        state.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);
        shared.GetOwnerCallCount(request.CorrectionId, firstKey).ShouldBe(1);

        GovernedOperationState aggregate = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        aggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);
    }

    private static async Task RunTransientFailureAndLeaseExpiryScenarioAsync(
        IHost worker,
        LiveControlledTopologyState shared,
        string tenantId,
        CancellationToken cancellationToken)
    {
        CorrectionPropagationRequest request = shared.SeedCorrection(tenantId) with
        {
            ActivityLeaseDuration = TimeSpan.FromMilliseconds(250),
            InitialBackoff = TimeSpan.FromMilliseconds(350),
            MaxBackoff = TimeSpan.FromSeconds(2),
            RetryProfileVersion = CorrectionPropagationRetryProfile.VersionV1,
        };
        string flakyKey = request.ImpactManifest!.StoreKeys[0];
        shared.SetItemHook(request.CorrectionId, flakyKey, async (req, attempt, token) =>
        {
            if (attempt == 1)
            {
                // Exceed bounded 250ms activity lease to trigger explicit LeaseExpired.
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            }

            if (attempt == 2)
            {
                return new CorrectionPropagationActivityResult(
                    req.StoreKey,
                    "failed",
                    CorrectionPropagationWorkflowFailureCodes.StoreUnavailable,
                    shared.UtcNow);
            }

            return null;
        });

        await SeedInitialOperationStatusAsync(worker, request, cancellationToken).ConfigureAwait(false);
        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);

        WorkflowState state = await WaitForWorkflowTerminalAsync(worker, request.WorkflowInstanceId, TimeSpan.FromSeconds(60), cancellationToken)
            .ConfigureAwait(false);
        state.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);

        shared.GetOwnerCallCount(request.CorrectionId, flakyKey).ShouldBe(3);
        GovernedOperationState aggregate = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        aggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);
        aggregate.CorrectionAttempts.ShouldContain(a =>
            a.StoreKey == flakyKey && a.FailureReasonCode == CorrectionPropagationWorkflowFailureCodes.LeaseExpired);
        aggregate.CorrectionAttempts.ShouldContain(a =>
            a.StoreKey == flakyKey && a.FailureReasonCode == CorrectionPropagationWorkflowFailureCodes.StoreUnavailable);
        aggregate.CorrectionAttempts.Count(a => a.StoreKey == flakyKey && a.Outcome == "success").ShouldBe(1);
    }

    private static async Task RunDelayAndSloMonitorScenarioAsync(
        IHost worker,
        LiveControlledTopologyState shared,
        string tenantId,
        CancellationToken cancellationToken)
    {
        // Seed correction whose 10m M0/M1 deadline has already been breached under the shared clock so the workflow
        // immediately transitions through CorrectionDelayed + P2 and verifies operations-monitor idempotency.
        DateTimeOffset pastStart = shared.UtcNow.AddMinutes(-12);
        CorrectionPropagationRequest request = shared.SeedCorrection(tenantId, startedAtUtc: pastStart) with
        {
            InitialBackoff = TimeSpan.FromMilliseconds(350),
            MaxBackoff = TimeSpan.FromSeconds(2),
        };
        await SeedInitialOperationStatusAsync(worker, request, cancellationToken).ConfigureAwait(false);

        // Operations-owned monitor invokes DelayMailboxAssociationCorrectionPropagation first.
        CorrectionPropagationSloMonitor monitor = worker.Services.GetRequiredService<CorrectionPropagationSloMonitor>();
        CorrectionPropagationSloMonitorResult monitorResult = await monitor
            .EvaluateOverdueAsync(request, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        monitorResult.Outcome.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        monitorResult.IncidentId.ShouldBe(request.ImpactManifest!.IncidentId);
        monitorResult.OwnerRole.ShouldBe(DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole);
        monitorResult.NextSafeAction.ShouldBe(DaprCorrectionPropagationCoordinator.DelayedNextSafeAction);
        monitorResult.ManualRecoveryCommand.ShouldBe(nameof(RequestFailedWorkflowRetry));

        // Verify delayed status & owner role in real Redis chatbot-statestore before workflow completes late recovery.
        IOperationStatusStore statusStore = worker.Services.GetRequiredService<IOperationStatusStore>();
        OperationStatusRecord delayedStatus = (await statusStore.TryGetAsync(request.TenantId, request.OperationId, cancellationToken).ConfigureAwait(false))
            .ShouldNotBeNull();
        delayedStatus.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Delayed);
        delayedStatus.OwnerRole.ShouldBe(DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole);

        // Now start the hosted workflow; it must converge idempotently on the existing P2 incident and complete late recovery.
        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await coordinator.StartAsync(request, cancellationToken).ConfigureAwait(false);

        WorkflowState state = await WaitForWorkflowTerminalAsync(worker, request.WorkflowInstanceId, TimeSpan.FromSeconds(45), cancellationToken)
            .ConfigureAwait(false);
        state.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);

        GovernedOperationState aggregate = (await shared.ReadAsync(request, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        aggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);
        aggregate.CorrectionIncident.ShouldNotBeNull();
        aggregate.CorrectionIncident.IncidentId.ShouldBe(request.ImpactManifest.IncidentId);
        aggregate.CorrectionIncident.Severity.ShouldBe("P2");
    }

    private static async Task RunPoisonDeadLetterAndFairnessScenarioAsync(
        IHost worker,
        LiveControlledTopologyState shared,
        string alphaTenant,
        string betaTenant,
        CancellationToken cancellationToken)
    {
        CorrectionPropagationRequest alphaPoison = shared.SeedCorrection(alphaTenant);
        CorrectionPropagationRequest betaHealthy = shared.SeedCorrection(betaTenant);
        string poisonKey = alphaPoison.ImpactManifest!.StoreKeys[0];

        shared.SetItemHook(alphaPoison.CorrectionId, poisonKey, (req, _, _) => ValueTask.FromResult<CorrectionPropagationActivityResult?>(
            new CorrectionPropagationActivityResult(req.StoreKey, "failed", "owner_permanent_rejection", shared.UtcNow)));

        await SeedInitialOperationStatusAsync(worker, alphaPoison, cancellationToken).ConfigureAwait(false);
        await SeedInitialOperationStatusAsync(worker, betaHealthy, cancellationToken).ConfigureAwait(false);

        ICorrectionPropagationCoordinator coordinator = worker.Services.GetRequiredService<ICorrectionPropagationCoordinator>();
        await Task.WhenAll(
            coordinator.StartAsync(alphaPoison, cancellationToken).AsTask(),
            coordinator.StartAsync(betaHealthy, cancellationToken).AsTask()).ConfigureAwait(false);

        WorkflowState alphaWorkflow = await WaitForWorkflowTerminalAsync(worker, alphaPoison.WorkflowInstanceId, TimeSpan.FromSeconds(45), cancellationToken)
            .ConfigureAwait(false);
        WorkflowState betaWorkflow = await WaitForWorkflowTerminalAsync(worker, betaHealthy.WorkflowInstanceId, TimeSpan.FromSeconds(45), cancellationToken)
            .ConfigureAwait(false);

        alphaWorkflow.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);
        betaWorkflow.RuntimeStatus.ShouldBe(WorkflowRuntimeStatus.Completed);

        // Alpha poison obligation failed permanently on attempt 1 (zero blind retries) and remains blocked.
        shared.GetOwnerCallCount(alphaPoison.CorrectionId, poisonKey).ShouldBe(1);
        GovernedOperationState alphaAggregate = (await shared.ReadAsync(alphaPoison, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        alphaAggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Correcting);
        alphaAggregate.CorrectionPropagationCompletedAtUtc.ShouldBeNull();

        // Beta healthy workflow completed without starvation.
        GovernedOperationState betaAggregate = (await shared.ReadAsync(betaHealthy, cancellationToken).ConfigureAwait(false)).ShouldNotBeNull();
        betaAggregate.AssociationLifecycleState.ShouldBe(Contracts.Enums.LifecycleState.Corrected);

        // Real Redis chatbot-statestore holds alpha's tenant-partitioned dead-letter entry and isolates beta.
        ICorrectionPropagationDeadLetterStore deadLetters = worker.Services.GetRequiredService<ICorrectionPropagationDeadLetterStore>();
        CorrectionPropagationDeadLetterEntry alphaDeadLetter = (await deadLetters
            .TryGetAsync(alphaTenant, alphaPoison.WorkflowInstanceId, cancellationToken)
            .ConfigureAwait(false)).ShouldNotBeNull();
        alphaDeadLetter.RetryProfileVersion.ShouldBe(CorrectionPropagationRetryProfile.VersionV1);
        alphaDeadLetter.TerminalReasonCode.ShouldBe("owner_permanent_rejection");
        alphaDeadLetter.RemainingStoreKeys.ShouldBe([poisonKey]);
        alphaDeadLetter.ManualRecoveryCommand.ShouldBe(nameof(RequestFailedWorkflowRetry));

        (await deadLetters.TryGetAsync(betaTenant, alphaPoison.WorkflowInstanceId, cancellationToken).ConfigureAwait(false))
            .ShouldBeNull();
        (await deadLetters.ListForTenantAsync(betaTenant, cancellationToken).ConfigureAwait(false))
            .ShouldBeEmpty();
    }

    private static async Task SeedInitialOperationStatusAsync(
        IHost worker,
        CorrectionPropagationRequest request,
        CancellationToken cancellationToken)
    {
        IOperationStatusStore statusStore = worker.Services.GetRequiredService<IOperationStatusStore>();
        await statusStore.UpsertAsync(
            OperationStatusRecord.Accepted(
                request.TenantId,
                new Client.Generated.CommandSubmissionResponse
                {
                    CommandId = request.OperationId,
                    OperationId = request.OperationId,
                    CorrelationId = request.CorrelationId,
                    AcceptedAt = request.StartedAtUtc,
                    LifecycleState = Client.Generated.LifecycleState.Correcting,
                },
                auditReconciliationRequired: false,
                request.StartedAtUtc,
                "correction"),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<WorkflowState> WaitForWorkflowTerminalAsync(
        IHost worker,
        string instanceId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        DaprWorkflowClient client = worker.Services.GetRequiredService<DaprWorkflowClient>();
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WorkflowState state = await client
                .GetWorkflowStateAsync(instanceId, getInputsAndOutputs: false, cancellation: cancellationToken)
                .ConfigureAwait(false);
            if (state.Exists && state.RuntimeStatus is WorkflowRuntimeStatus.Completed or WorkflowRuntimeStatus.Failed or WorkflowRuntimeStatus.Terminated)
            {
                return state;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Workflow '{instanceId}' did not reach a terminal state within {timeout}.");
    }

    private static async Task<IHost> StartWorkerHostAsync(
        DaprSidecarProcess sidecar,
        LiveControlledTopologyState shared,
        CancellationToken cancellationToken)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        DaprClient daprClient = new DaprClientBuilder()
            .UseHttpEndpoint(sidecar.HttpUri.ToString())
            .UseGrpcEndpoint(sidecar.GrpcUri.ToString())
            .Build();

        builder.Services.AddSingleton(daprClient);
        builder.Services.AddSingleton<ISystemClock>(shared);
        builder.Services.AddSingleton<IAuditWriter>(shared.Audit);
        builder.Services.AddSingleton<IOperatorAlertSink>(shared.Alerts);
        builder.Services.AddSingleton<IMemoriesCaseResolver>(shared);
        builder.Services.AddSingleton<IChatBotMetrics>(NullChatBotMetrics.Instance);
        builder.Services.AddSingleton<ICorrectionPropagationCommandWriter>(shared);
        builder.Services.AddSingleton<ICorrectionPropagationActivityCatalog>(shared.Catalog);
        builder.Services.AddSingleton<ICorrectionPropagationWorkflowStatusSink, OperationStatusWorkflowStatusSink>();
        builder.Services.AddSingleton<ICorrectionPropagationCoordinator, DaprCorrectionPropagationCoordinator>();
        builder.Services.AddSingleton<CorrectionPropagationSloMonitor>();
        builder.Services.AddChatBotDaprStateStores();

        builder.Services.Configure<CorrectionPropagationWorkflowOptions>(static options =>
        {
            options.StateStoreName = ChatBotReadModelStoreNames.WorkflowStateStoreName;
            options.RetryProfileVersion = CorrectionPropagationRetryProfile.VersionV1;
        });

        // Pin DaprWorkflowClient and worker gRPC/HTTP endpoints to this test's dedicated daprd sidecar,
        // overriding any ambient DAPR_*_ENDPOINT variables that take precedence over ports in the Dapr SDK.
        string? priorGrpcPort = Environment.GetEnvironmentVariable("DAPR_GRPC_PORT");
        string? priorHttpPort = Environment.GetEnvironmentVariable("DAPR_HTTP_PORT");
        string? priorGrpcEndpoint = Environment.GetEnvironmentVariable("DAPR_GRPC_ENDPOINT");
        string? priorHttpEndpoint = Environment.GetEnvironmentVariable("DAPR_HTTP_ENDPOINT");
        Environment.SetEnvironmentVariable("DAPR_GRPC_PORT", sidecar.GrpcPort.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("DAPR_HTTP_PORT", sidecar.HttpPort.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("DAPR_GRPC_ENDPOINT", sidecar.GrpcUri.ToString());
        Environment.SetEnvironmentVariable("DAPR_HTTP_ENDPOINT", sidecar.HttpUri.ToString());
        try
        {
            builder.Services.AddChatBotCorrectionPropagationWorkflow();
            IHost host = builder.Build();
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            // Allow the workflow gRPC stream to register with daprd before scheduling.
            await Task.Delay(TimeSpan.FromMilliseconds(750), cancellationToken).ConfigureAwait(false);
            return host;
        }
        finally
        {
            Environment.SetEnvironmentVariable("DAPR_GRPC_PORT", priorGrpcPort);
            Environment.SetEnvironmentVariable("DAPR_HTTP_PORT", priorHttpPort);
            Environment.SetEnvironmentVariable("DAPR_GRPC_ENDPOINT", priorGrpcEndpoint);
            Environment.SetEnvironmentVariable("DAPR_HTTP_ENDPOINT", priorHttpEndpoint);
        }
    }

    private static string ResolveDaprdExecutable()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string defaultPath = Path.Combine(home, ".dapr", "bin", OperatingSystem.IsWindows() ? "daprd.exe" : "daprd");
        if (File.Exists(defaultPath))
        {
            return defaultPath;
        }

        return "daprd";
    }

    private static string CreateComponentsDirectory(string runId, string redisHost)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"hexalith-chatbot-wf-live-{runId}");
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "chatbot-workflow-statestore.yaml"), $"""
            apiVersion: dapr.io/v1alpha1
            kind: Component
            metadata:
              name: {ChatBotReadModelStoreNames.WorkflowStateStoreName}
            spec:
              type: state.redis
              version: v1
              metadata:
                - name: redisHost
                  value: {redisHost}
                - name: actorStateStore
                  value: "true"
                - name: keyPrefix
                  value: name
            """);

        File.WriteAllText(Path.Combine(dir, "chatbot-statestore.yaml"), $"""
            apiVersion: dapr.io/v1alpha1
            kind: Component
            metadata:
              name: {ChatBotReadModelStoreNames.StateStoreName}
            spec:
              type: state.redis
              version: v1
              metadata:
                - name: redisHost
                  value: {redisHost}
                - name: keyPrefix
                  value: name
            """);

        File.WriteAllText(Path.Combine(dir, "chatbot-pubsub.yaml"), $"""
            apiVersion: dapr.io/v1alpha1
            kind: Component
            metadata:
              name: chatbot-pubsub
            spec:
              type: pubsub.redis
              version: v1
              metadata:
                - name: redisHost
                  value: {redisHost}
            """);

        File.WriteAllText(Path.Combine(dir, "accesscontrol.local.yaml"), """
            apiVersion: dapr.io/v1alpha1
            kind: Configuration
            metadata:
              name: chatbot-accesscontrol-local
            spec:
              features:
                - name: HotReload
                  enabled: false
              accessControl:
                defaultAction: allow
                trustDomain: "public"
            """);

        return dir;
    }

    private sealed class DaprSidecarProcess : IAsyncDisposable
    {
        private readonly Process _process;

        private DaprSidecarProcess(Process process, int httpPort, int grpcPort)
        {
            _process = process;
            HttpPort = httpPort;
            GrpcPort = grpcPort;
            HttpUri = new Uri($"http://127.0.0.1:{httpPort}");
            GrpcUri = new Uri($"http://127.0.0.1:{grpcPort}");
        }

        public int HttpPort { get; }
        public int GrpcPort { get; }
        public Uri HttpUri { get; }
        public Uri GrpcUri { get; }

        public static async Task<DaprSidecarProcess> StartAsync(
            string daprdPath,
            string appId,
            string componentsDir,
            string configPath,
            string placementHost,
            string schedulerHost,
            CancellationToken cancellationToken)
        {
            int httpPort = ReserveFreePort();
            int grpcPort = ReserveFreePort();
            int internalGrpcPort = ReserveFreePort();
            int metricsPort = ReserveFreePort();

            ProcessStartInfo startInfo = new(daprdPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("--app-id");
            startInfo.ArgumentList.Add(appId);
            startInfo.ArgumentList.Add("--dapr-http-port");
            startInfo.ArgumentList.Add(httpPort.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--dapr-grpc-port");
            startInfo.ArgumentList.Add(grpcPort.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--dapr-internal-grpc-port");
            startInfo.ArgumentList.Add(internalGrpcPort.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--metrics-port");
            startInfo.ArgumentList.Add(metricsPort.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--resources-path");
            startInfo.ArgumentList.Add(componentsDir);
            startInfo.ArgumentList.Add("--config");
            startInfo.ArgumentList.Add(configPath);
            startInfo.ArgumentList.Add("--placement-host-address");
            startInfo.ArgumentList.Add(placementHost);
            startInfo.ArgumentList.Add("--scheduler-host-address");
            startInfo.ArgumentList.Add(schedulerHost);
            startInfo.ArgumentList.Add("--log-level");
            startInfo.ArgumentList.Add("warn");

            Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start daprd process.");
            List<string> stderr = [];
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (stderr) { stderr.Add(e.Data); } } };
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();

            DaprSidecarProcess sidecar = new(process, httpPort, grpcPort);
            using HttpClient healthClient = new() { BaseAddress = sidecar.HttpUri, Timeout = TimeSpan.FromSeconds(5) };
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(30))
            {
                if (process.HasExited)
                {
                    string log;
                    lock (stderr) { log = string.Join(Environment.NewLine, stderr); }
                    throw new InvalidOperationException($"daprd exited early ({process.ExitCode}): {log}");
                }

                try
                {
                    using HttpResponseMessage response = await healthClient.GetAsync("/v1.0/healthz/outbound", cancellationToken)
                        .ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NoContent || response.IsSuccessStatusCode)
                    {
                        return sidecar;
                    }
                }
                catch
                {
                    // retry until healthy
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
            }

            await sidecar.DisposeAsync().ConfigureAwait(false);
            throw new TimeoutException($"daprd sidecar '{appId}' did not become healthy within 30s.");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
            }
            catch
            {
                // best-effort cleanup
            }
            finally
            {
                _process.Dispose();
            }
        }

        private static int ReserveFreePort()
        {
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    /// <summary>
    /// Durable in-test controlled stream + owner-adapter state shared across worker & sidecar restarts so the real
    /// Dapr Workflow runtime, Redis workflow store, and Redis read-model store are exercised end-to-end while A13 stays closed.
    /// </summary>
    private sealed class LiveControlledTopologyState : ICorrectionPropagationCommandWriter, ISystemClock, IMemoriesCaseResolver
    {
        private readonly object _gate = new();
        private readonly Dictionary<(string Tenant, string Association), List<StreamReadEvent>> _streams = [];
        private readonly Dictionary<string, CorrectionImpactManifest> _manifests = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<(string CorrectionId, string StoreKey), int> _ownerCalls = new();
        private readonly ConcurrentDictionary<(string CorrectionId, string StoreKey),
            Func<CorrectionPropagationActivityRequest, int, CancellationToken, ValueTask<CorrectionPropagationActivityResult?>>> _hooks = new();

        public LiveControlledTopologyState()
        {
            string[] allKinds =
            [
                .. CorrectionPropagationStoreKeys.RequiredM0,
                "candidate-ranking",
                "ai-proposals",
                "operational-queue",
                "conversation-record",
                "conversation-index",
                "folder-record",
                "folder-index",
                "approved-action",
                "executed-action",
                "appended-message",
                "converted-intent",
                "sent-mail",
                "external-effect",
                "tool-effect",
                "file-disclosure",
            ];
            Catalog = new CorrectionPropagationActivityCatalog(
                allKinds.Select(kind => new ControlledLiveOwnerActivity(this, kind, $"owner-{kind}")));
        }

        public CorrectionPropagationActivityCatalog Catalog { get; }
        public InMemoryAuditWriter Audit { get; } = new();
        public InMemoryOperatorAlertSink Alerts { get; } = new();
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public void SetItemHook(
            string correctionId,
            string storeKey,
            Func<CorrectionPropagationActivityRequest, int, CancellationToken, ValueTask<CorrectionPropagationActivityResult?>> hook)
            => _hooks[(correctionId, storeKey)] = hook;

        public void ClearItemHook(string correctionId, string storeKey)
            => _hooks.TryRemove((correctionId, storeKey), out _);

        public int GetOwnerCallCount(string correctionId, string storeKey)
            => _ownerCalls.GetValueOrDefault((correctionId, storeKey));

        public CorrectionPropagationRequest SeedCorrection(string tenantId, DateTimeOffset? startedAtUtc = null)
        {
            string associationId = AssociationWorkflowId.New().Value;
            string intakeId = MailboxMessageIntakeId.New().Value;
            string operationId = ChatBotCommandId.New().Value;
            string correlationId = ChatBotCommandId.New().Value;
            const long version = 2;
            DateTimeOffset started = (startedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
            // Truncate to milliseconds for clean JSON round-tripping across Dapr workflow serialization.
            started = new DateTimeOffset(started.Ticks - (started.Ticks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

            string correctionId = DaprCorrectionPropagationCoordinator.CorrectionIdFor(associationId, version);
            CorrectionImpactManifest manifest = BuildM0Manifest(
                tenantId, associationId, intakeId, correctionId, "project-old", "project-new", operationId, correlationId, version, started);
            _manifests[correctionId] = manifest;

            string digest = AssociationRoutingAudit.Digest("live-decision");
            MailboxEmailAssociatedToProject associated = new(
                associationId, intakeId, tenantId, "project-old", null, "mailbox-live", "conv-live",
                null, [], [], 0.94, AssociationThresholdBand.Auto, [], "policy-v1", "kernel-v1", started,
                "metadata_only", "collaboration_input", 1, "v1", correlationId);
            MailboxEmailAssociationCorrected corrected = new(
                associationId, intakeId, tenantId, "reviewer", "human", "mailbox-live", "conv-live",
                null, AssociationCorrectionKind.ProjectReassignment, "project-old", "project-new", null,
                associationId, associationId, ["project-old", "project-new"],
                [new("association:correction", digest, "association-correction",
                    VisibilityState: "available", RedactionState: "metadata_only", FreshnessState: "fresh") { RetentionClass = "collaboration_input" }],
                [], 0.94, AssociationThresholdBand.Auto, [], "policy-v1", "kernel-v1", started, started, "source-live",
                "metadata_only", "collaboration_input", version, "v1", correlationId, "ui", null, "metadata_only", "policy-v1",
                CorrectionPropagationStatuses.Pending)
            {
                CorrectionId = correctionId,
                ImpactManifest = manifest,
                DecisionAudit = new(
                    operationId, "reviewer", "human", "ui", correlationId, digest,
                    AssociationDecisionSlot.ForRound(associationId, version - 1), version - 1, digest,
                    digest, digest, digest, 1, digest, started, started.AddMinutes(1),
                    "project-reassignment", "wait-for-propagation", null, null, null, null)
                {
                    ImpactManifestDigest = manifest.InventoryDigest,
                },
            };

            lock (_gate)
            {
                List<StreamReadEvent> stream = [];
                _streams[(tenantId, associationId)] = stream;
                AppendLocked(stream, associated, started, correlationId);
                AppendLocked(stream, corrected, started, correlationId);
            }

            return new CorrectionPropagationRequest(
                tenantId,
                "reviewer",
                associationId,
                intakeId,
                correctionId,
                manifest.WorkflowInstanceId,
                manifest.PriorProjectId,
                manifest.CorrectedProjectId,
                version,
                correlationId,
                started,
                manifest.EstimatedCompletionAtUtc,
                OperationId: operationId,
                OperationAcceptedAtUtc: started,
                OperationClass: "correction")
            {
                ImpactManifest = manifest,
                ExpectedRevision = version - 1,
                AuthorityReference = digest,
                PolicySnapshotVersion = "policy-v1",
                RetryProfileVersion = CorrectionPropagationRetryProfile.VersionV1,
            };
        }

        public async ValueTask<GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
        {
            List<StreamReadEvent>? snapshot;
            lock (_gate)
            {
                snapshot = _streams.TryGetValue((request.TenantId, request.AssociationId), out List<StreamReadEvent>? list)
                    ? [.. list]
                    : null;
            }

            MailboxAssociationSourceReader reader = new(new InMemoryStreamReader(identity =>
                identity.TenantId == request.TenantId && identity.AggregateId == request.AssociationId && snapshot is not null
                    ? new AuthoritativeEventStream(identity, snapshot.Count, UtcNow, snapshot, "live-controlled")
                    : null));
            return await reader.ReadDecisionStateAsync(request.TenantId, request.AssociationId, null, cancellationToken)
                .ConfigureAwait(false);
        }

        public async ValueTask SubmitAsync<TCommand>(
            CorrectionPropagationRequest request,
            string commandType,
            TCommand command,
            CancellationToken cancellationToken)
        {
            GovernedOperationState? state = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
            CommandEnvelope envelope = CreateEnvelope(request, commandType, CorrectionImpactManifest.Coordinator);
            DomainResult result = command switch
            {
                StartMailboxAssociationCorrectionPropagation start => GovernedOperationAggregate.Handle(start, state, envelope),
                DelayMailboxAssociationCorrectionPropagation delayed => GovernedOperationAggregate.Handle(delayed, state, envelope),
                AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack => GovernedOperationAggregate.Handle(ack, state, envelope),
                _ => throw new InvalidOperationException($"Unexpected workflow command: {commandType}"),
            };
            Commit(request.TenantId, request.AssociationId, request.CorrelationId, result);
        }

        public async ValueTask<CorrectionPropagationActivityResult> ExecuteOwnerAsync(
            CorrectionPropagationActivityRequest request,
            string actorId,
            CancellationToken cancellationToken)
        {
            int callCount = _ownerCalls.AddOrUpdate((request.CorrectionId, request.StoreKey), 1, static (_, c) => c + 1);
            if (_hooks.TryGetValue((request.CorrectionId, request.StoreKey), out var hook))
            {
                CorrectionPropagationActivityResult? overrideResult = await hook(request, callCount, cancellationToken)
                    .ConfigureAwait(false);
                if (overrideResult is not null)
                {
                    return overrideResult;
                }
            }

            CorrectionImpactManifest manifest = _manifests[request.CorrectionId];
            CorrectionImpactItem item = request.ImpactItem
                ?? manifest.Items.Single(member => member.StoreKey == request.StoreKey);

            string outcome = item.RequiredOutcome == "disposition" ? "contained" : "success";
            long newVersion = outcome == "contained" ? item.SourceVersion : manifest.SourceVersion;
            DateTimeOffset completedAt = UtcNow;
            if (completedAt < request.StartedAtUtc)
            {
                completedAt = request.StartedAtUtc;
            }

            AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack = new(
                request.AssociationId,
                request.CorrectionId,
                request.WorkflowInstanceId,
                request.StoreKey,
                request.SourceVersion,
                request.PriorProjectId,
                request.CorrectedProjectId,
                request.StartedAtUtc,
                completedAt,
                outcome,
                null,
                "metadata_only",
                "collaboration_input",
                DaprCorrectionPropagationCoordinator.SchemaVersion);
            string evidenceDigest = AssociationRoutingAudit.Digest(new
            {
                manifest.CorrectionId,
                item.ItemId,
                outcome,
                newVersion,
            });
            CorrectionImpactProof proof = new(
                item.ItemId,
                manifest.OperationId,
                request.ExpectedRevision,
                item.SourceVersion,
                newVersion,
                actorId,
                evidenceDigest,
                string.Empty)
            {
                ObservedAtUtc = completedAt,
            };
            CorrectionImpactProof? recorded = await proof.RecordAsync(Audit, manifest, ack, cancellationToken)
                .ConfigureAwait(false);
            recorded.ShouldNotBeNull();

            CorrectionPropagationRequest readRequest = new(
                request.TenantId,
                "reviewer",
                request.AssociationId,
                request.IntakeId,
                request.CorrectionId,
                request.WorkflowInstanceId,
                request.PriorProjectId,
                request.CorrectedProjectId,
                request.SourceVersion,
                request.CorrelationId,
                manifest.StartedAtUtc,
                manifest.EstimatedCompletionAtUtc,
                OperationId: manifest.OperationId)
            {
                ImpactManifest = manifest,
            };
            GovernedOperationState? state = await ReadAsync(readRequest, cancellationToken).ConfigureAwait(false);
            CommandEnvelope envelope = CreateEnvelope(readRequest, nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated), actorId);
            DomainResult result = GovernedOperationAggregate.Handle(ack with { ImpactProof = recorded }, state, envelope);
            Commit(request.TenantId, request.AssociationId, request.CorrelationId, result);
            return new CorrectionPropagationActivityResult(request.StoreKey, outcome, null, completedAt, Confirmed: true);
        }

        public ValueTask<string> ResolveCaseIdAsync(string tenantId, string projectId, string correlationId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult("live-resolved-case");

        private void Commit(string tenantId, string associationId, string correlationId, DomainResult result)
        {
            result.IsSuccess.ShouldBeTrue(
                $"Aggregate transition failed: {string.Join(", ", result.Events.Select(static e => e.GetType().Name))}");
            lock (_gate)
            {
                List<StreamReadEvent> stream = _streams[(tenantId, associationId)];
                foreach (IEventPayload ev in result.Events)
                {
                    AppendLocked(stream, ev, UtcNow, correlationId);
                }
            }
        }

        private static void AppendLocked(List<StreamReadEvent> stream, IEventPayload ev, DateTimeOffset timestamp, string correlationId)
            => stream.Add(new StreamReadEvent(
                stream.Count + 1,
                ev.GetType().FullName!,
                JsonSerializer.SerializeToUtf8Bytes(ev, ev.GetType(), JsonSerializerOptions.Web),
                "json",
                1,
                $"event-{stream.Count + 1}",
                correlationId,
                null,
                timestamp,
                null));

        private static CommandEnvelope CreateEnvelope(CorrectionPropagationRequest request, string commandType, string actorId)
            => new(
                "message",
                request.TenantId,
                "chatbot",
                request.AssociationId,
                commandType,
                [],
                request.CorrelationId,
                null,
                actorId,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["actorId"] = actorId,
                    ["actorType"] = actorId == CorrectionImpactManifest.Coordinator ? "system" : "service",
                    ["surfaceOrigin"] = actorId == CorrectionImpactManifest.Coordinator ? "workflow" : "worker",
                    ["workflowInstanceId"] = request.WorkflowInstanceId,
                });

        private static CorrectionImpactManifest BuildM0Manifest(
            string tenantId,
            string associationId,
            string intakeId,
            string correctionId,
            string priorProjectId,
            string correctedProjectId,
            string operationId,
            string correlationId,
            long sourceVersion,
            DateTimeOffset startedAtUtc)
        {
            string[] baseStores = [.. CorrectionPropagationStoreKeys.RequiredM0, "candidate-ranking", "ai-proposals", "operational-queue"];
            string[] ownerFamilies =
            [
                "conversation-record", "conversation-index", "folder-record", "folder-index", "approved-action",
                "executed-action", "appended-message", "converted-intent", "sent-mail", "external-effect",
                "tool-effect", "file-disclosure",
            ];

            List<CorrectionImpactItem> items = [];
            List<CorrectionImpactCoverage> coverage = [];
            foreach (string kind in baseStores)
            {
                string resourceId = $"{associationId}:{kind}";
                CorrectionImpactItem raw = new(string.Empty, kind, "ChatBot", resourceId, sourceVersion - 1, null, "rebuild", $"owner-{kind}");
                items.Add(raw with { ItemId = raw.Identity(tenantId, correctionId) });
                coverage.Add(new CorrectionImpactCoverage(kind, 1, AssociationRoutingAudit.Digest($"cov:{kind}")));
            }

            foreach (string kind in ownerFamilies)
            {
                coverage.Add(new CorrectionImpactCoverage(kind, 0, AssociationRoutingAudit.Digest($"cov:{kind}")));
            }

            CorrectionImpactManifest draft = new(
                tenantId,
                associationId,
                intakeId,
                correctionId,
                priorProjectId,
                correctedProjectId,
                operationId,
                correlationId,
                sourceVersion,
                startedAtUtc,
                startedAtUtc + CorrectionPropagationSlo.M0M1P95Target,
                IncludesVector: false,
                items,
                coverage,
                string.Empty,
                CorrectionImpactManifest.Schema);
            return draft with { InventoryDigest = draft.Digest() };
        }
    }

    private sealed class ControlledLiveOwnerActivity(
        LiveControlledTopologyState state,
        string storeKey,
        string actorId) : ICorrectionPropagationStoreActivity
    {
        public string StoreKey => storeKey;
        public string? ActorId => actorId;

        public ValueTask<CorrectionPropagationActivityResult> InvalidateAndRebuildAsync(
            CorrectionPropagationActivityRequest request,
            CancellationToken cancellationToken)
            => state.ExecuteOwnerAsync(request, actorId, cancellationToken);
    }

    private sealed class InMemoryStreamReader(Func<AggregateIdentity, AuthoritativeEventStream?> read) : IAuthoritativeEventStreamReader
    {
        public Task<AuthoritativeStreamReadResult> ReadAsync(AggregateIdentity identity, CancellationToken cancellationToken = default)
            => Task.FromResult(new AuthoritativeStreamReadResult(read(identity), null));
    }
}
