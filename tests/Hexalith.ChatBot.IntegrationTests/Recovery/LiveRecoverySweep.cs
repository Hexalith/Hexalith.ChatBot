using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using Dapr.Client;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Projections;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>
/// Tier-3 proof that continuity, projection-rebuild, and scoped-outage coordinators run live fault injection and pass
/// the evidence gate.
/// </summary>
/// <param name="createCatalog">The isolated catalog fixture factory, if supplied.</param>
internal sealed class LiveRecoverySweep(Func<CancellationToken, Task<LiveCatalogFixture>>? createCatalog = null)
{
    private readonly Func<CancellationToken, Task<LiveCatalogFixture>> _createCatalog =
        createCatalog ?? LiveCatalogFixture.CreateAsync;

    /// <summary>Environment setting that names the producer's retained evidence artifact.</summary>
    internal const string EvidenceArtifactVariable = "HEXALITH_CHATBOT_RECOVERY_EVIDENCE_ARTIFACT";

    private const string RetentionFailureDirectoryVariable =
        "HEXALITH_CHATBOT_RECOVERY_RETENTION_FAILURE_DIR";

    private static readonly TimeSpan RuntimeProbeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LiveRestorationTimeout = TimeSpan.FromMinutes(3);

    private static readonly string[] DaprInternalGrpcAppIds =
    [
        "eventstore",
        "tenants",
        "chatbot",
        "eventstore-admin",
        "eventstore-admin-ui",
    ];

    private static readonly string[] IsolatedHttpAppIds =
    [
        "eventstore",
        "tenants",
        "chatbot",
        "eventstore-admin",
    ];

    internal async Task RunAsync()
    {
        await RequireTier3RuntimeAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        TimeSpan workflowTimeout = RecoveryWorkflowTimeout(
            Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES"));
        // Setup and scenarios draw from the same in-process budget. Start it before
        // creating the isolated backend so there is time to restore before SIGINT.
        using CancellationTokenSource workflowDeadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        workflowDeadline.CancelAfter(workflowTimeout);
        CancellationToken cancellationToken = workflowDeadline.Token;
        string runId = ChatBotCorrelationId.New().Value;

        // Reset the reserved marker and summary files before topology startup. Their names are stable across
        // attempts, so stale files would otherwise reach the same fail-closed gate as current evidence.
        string? producerRoot = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_RECOVERY_PRODUCER_ROOT");
        if (producerRoot is not null && !Path.IsPathFullyQualified(producerRoot))
        {
            throw new InvalidOperationException("HEXALITH_CHATBOT_RECOVERY_PRODUCER_ROOT must be an absolute directory.");
        }

        string canonicalEvidenceDirectory = Path.Combine(
            producerRoot ?? Path.Combine(RepositoryRoot(), "TestResults", "live-recovery"), runId);
        string markerRoot = PrepareRetentionFailureDirectory(canonicalEvidenceDirectory);
        await RunPreparedAttemptAsync(
            runId, canonicalEvidenceDirectory, markerRoot, workflowTimeout, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Runs the live topology and sweep within the independent attempt-retention boundary.</summary>
    /// <param name="runId">The attempt identifier.</param>
    /// <param name="canonicalEvidenceDirectory">The run-scoped canonical evidence directory.</param>
    /// <param name="markerRoot">The prepared independent evidence directory.</param>
    /// <param name="workflowTimeout">The total workflow budget.</param>
    /// <param name="cancellationToken">The workflow cancellation token.</param>
    internal ValueTask RunPreparedAttemptAsync(
        string runId,
        string canonicalEvidenceDirectory,
        string markerRoot,
        TimeSpan workflowTimeout,
        CancellationToken cancellationToken)
    {
        DateTimeOffset attemptStartedAtUtc = DateTimeOffset.UtcNow;
        InMemoryOperatorAlertSink alerts = new();
        return RunRecoveryAttemptAsync(
            () => RunTopologyAndScenariosAsync(
                runId, canonicalEvidenceDirectory, markerRoot, workflowTimeout,
                attemptStartedAtUtc, alerts, cancellationToken),
            markerRoot, enabled: true, runId, attemptStartedAtUtc, alerts, LiveRestorationTimeout);
    }

    private async ValueTask RunTopologyAndScenariosAsync(
        string runId,
        string canonicalEvidenceDirectory,
        string markerRoot,
        TimeSpan workflowTimeout,
        DateTimeOffset attemptStartedAtUtc,
        InMemoryOperatorAlertSink alerts,
        CancellationToken cancellationToken)
    {
        string tenantRef = RecoveryValidationTopology.LogicalTenantRef;
        // Minted from a CSPRNG, not from the ULID correlation-id generator. ULIDs are time-ordered with a predictable
        // timestamp prefix and the same generator produces the runId that is published in evidence artifacts, so a
        // ULID-derived secret leaked far more structure than a credential should.
        string controllerSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        // Distinct from the controller secret on purpose: the fault-injection header must never double as the
        // Keycloak confidential-client secret that mints CaptureMailboxMessageIntake service-client tokens.
        string mailboxClientSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        LiveCatalogFixture catalog = await _createCatalog(cancellationToken).ConfigureAwait(true);
        await RunWithTeardownAsync(RunWithCatalogAsync, catalog.DisposeAsync).ConfigureAwait(true);

        async ValueTask RunWithCatalogAsync()
        {
            using PortReservationSet internalGrpcReservations = PortReservationSet.Reserve(DaprInternalGrpcAppIds.Length);
            List<string> arguments =
            [
                "--environment=Development",
                "--EnableKeycloak=true",
                "--KeycloakPersistent=false",
                "--DevelopmentRouteCatalog:PrepareOwners=true",
                $"--Dapr:RedisHost={catalog.RedisHost}",
                "--LiveRecoveryValidation:Enabled=true",
                "--LiveRecoveryValidation:EnvironmentName=Testing",
                $"--LiveRecoveryValidation:TestTenantRef={tenantRef}",
                $"--LiveRecoveryValidation:StorageTenantRef={RecoveryValidationTopology.StorageTenantRef}",
                $"--LiveRecoveryValidation:ControllerCapability={LiveRecoveryValidationOptions.AspireControllerCapability}",
                $"--LiveRecoveryValidation:ControllerSecret={controllerSecret}",

                // Recovery validates ChatBot's isolated stores, not Projects or Memories API reads. Supply the
                // AppHost's required service configuration with unreachable/invalid values so an unexpected
                // cross-context request still fails closed instead of silently using another local service.
                "--ChatBot:Projects:Endpoint=http://localhost:65535",
                $"--ChatBot:Projects:ApiToken={new string('b', 32)}",
                "--ChatBot:Memories:Endpoint=http://localhost:65535",
                $"--ChatBot:Memories:ApiToken={new string('c', 32)}",

                // ChatBot:LiveRecoveryValidation:MailboxClientSecret is the primary key (aligned with the Server
                // section binding); the legacy AppHost-only LiveRecoveryValidation:MailboxClientSecret key is also
                // supplied so both resolution paths stay exercised.
                $"--ChatBot:LiveRecoveryValidation:MailboxClientSecret={mailboxClientSecret}",
                $"--LiveRecoveryValidation:MailboxClientSecret={mailboxClientSecret}",
            ];
            arguments.AddRange(DaprInternalGrpcAppIds.Select((appId, index) =>
                $"--Dapr:InternalGrpcPorts:{appId}={internalGrpcReservations.Ports[index]}"));
            IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
                .CreateAsync<global::Projects.Hexalith_ChatBot_AppHost>(arguments.ToArray(), cancellationToken)
                .ConfigureAwait(true);
            await RunWithTeardownAsync(
                () => RunWithBuilderAsync(builder, internalGrpcReservations),
                builder.DisposeAsync).ConfigureAwait(true);
        }

        async ValueTask RunWithBuilderAsync(
            IDistributedApplicationTestingBuilder builder,
            PortReservationSet internalGrpcReservations)
        {
            // The canonical projects declare fixed launch-profile HTTP ports. A concurrently running Aspire app can
            // already own one (notably EventStore's :8080), so this validation topology must bind its own listeners.
            // Hold the reservations through model construction, then release them immediately before startup.
            IReadOnlySet<int> declaredPorts = builder.Resources
                .SelectMany(static resource => resource.Annotations.OfType<EndpointAnnotation>())
                .Where(static endpoint => endpoint.Port.HasValue)
                .Select(static endpoint => endpoint.Port!.Value)
                .ToHashSet();
            using PortReservationSet httpReservations = PortReservationSet.Reserve(IsolatedHttpAppIds.Length, declaredPorts);
            for (int index = 0; index < IsolatedHttpAppIds.Length; index++)
            {
                IResource resource = builder.Resources.Single(candidate =>
                    string.Equals(candidate.Name, IsolatedHttpAppIds[index], StringComparison.Ordinal));
                EndpointAnnotation endpoint = resource.Annotations.OfType<EndpointAnnotation>()
                    .Single(candidate => string.Equals(candidate.Name, "http", StringComparison.Ordinal));
                if (endpoint.IsProxied)
                {
                    throw new InvalidOperationException($"The {resource.Name}/http recovery endpoint must be proxyless for DAPR.");
                }

                endpoint.Port = httpReservations.Ports[index];
                endpoint.TargetPort = httpReservations.Ports[index];
            }
            _ = builder.AddRecoverySandbox(
                "Testing",
                tenantRef,
                RecoveryValidationTopology.StorageTenantRef,
                LiveRecoveryValidationOptions.AspireControllerCapability,
                controllerSecret,
                runId);
            IResource eventStore = builder.Resources.Single(resource => string.Equals(resource.Name, "eventstore", StringComparison.Ordinal));
            IResource security = builder.Resources.Single(resource => string.Equals(resource.Name, "security", StringComparison.Ordinal));
            IResource chatBot = builder.Resources.Single(resource => string.Equals(resource.Name, "chatbot", StringComparison.Ordinal));
            LiveRecoveryTopologyConfiguration.ConfigureEventStore(eventStore);
            chatBot.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
            {
                context.EnvironmentVariables["ChatBot__Projection__Topic"] = $"{RecoveryValidationTopology.StorageTenantRef}.chatbot.events";
                context.EnvironmentVariables["ChatBot__Projection__DeadLetterTopic"] = $"deadletter.{RecoveryValidationTopology.StorageTenantRef}.chatbot.events";
            }));
            await catalog.ConfigureAsync(builder, cancellationToken, enableProjectionWorkers: true).ConfigureAwait(true);

            DistributedApplication application = await builder.BuildAsync(cancellationToken).ConfigureAwait(true);
            DaprClient? recoveryDaprClient = null;
            IReadOnlyList<string>? rebuildFreshKeys = null;
            IReadModelConditionalEraser? rebuildEraser = null;
            TimeSpan rebuildEraseTimeout = LiveRestorationTimeout;
            string? freshPartitionTenant = null;
            await RunWithTeardownAsync(RunApplicationAsync, TeardownApplicationAsync).ConfigureAwait(true);

            async ValueTask RunApplicationAsync()
            {
                using CancellationTokenSource startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                // Sized to the bounded work that actually runs under it, not to a round number: the global-administrator
                // token loop and the writer-protocol activation are each budgeted at 3 minutes, and four resource-health
                // waits plus two further token loops follow. A 5-minute deadline was already exceeded by the first two
                // steps alone, so the lane could expire mid-provisioning and surface a bare OperationCanceledException.
                // The mailbox owner seed runs under the same deadline with its own bounded budget, reserved on top so it
                // cannot consume the provisioning steps' share and reports its own timeout with the step it reached.
                startup.CancelAfter(TimeSpan.FromMinutes(15) + RecoveryMailboxOwnerProvisioner.SeedBudget);
                internalGrpcReservations.Release();
                httpReservations.Release();
                await application.StartAsync(startup.Token).ConfigureAwait(true);

                // Started FIRST, before provisioning and before the readiness waits. Tails that begin after the health
                // gate cannot diagnose a startup failure, which is the only failure class they were introduced for --
                // the freshClientHealth=503 the recovery lane kept reporting with no cause.
                ResourceLoggerService resourceLoggers = application.Services.GetRequiredService<ResourceLoggerService>();
                RecoveryResourceLogTail chatBotLogTail = await RecoveryResourceLogTail
                    .StartAsync("chatbot", resourceLoggers.WatchAsync("chatbot"), 400, startup.Token)
                    .ConfigureAwait(true);
                await RunWithTeardownAsync(RunWithEventStoreLogAsync, chatBotLogTail.DisposeAsync).ConfigureAwait(true);

                async ValueTask RunWithEventStoreLogAsync()
                {
                    RecoveryResourceLogTail eventStoreLogTail = await RecoveryResourceLogTail
                        .StartAsync("eventstore", resourceLoggers.WatchAsync("eventstore"), 200, startup.Token)
                        .ConfigureAwait(true);
                    await RunWithTeardownAsync(
                        () => RunWithResourceLogsAsync(startup.Token, chatBotLogTail, eventStoreLogTail),
                        eventStoreLogTail.DisposeAsync).ConfigureAwait(true);
                }
            }

            async ValueTask RunWithResourceLogsAsync(
                CancellationToken startupToken,
                RecoveryResourceLogTail chatBotLogTail,
                RecoveryResourceLogTail eventStoreLogTail)
            {
                string ServerDiagnostics() => string.Join(
                    Environment.NewLine,
                    chatBotLogTail.Render(),
                    eventStoreLogTail.Render());

                // A fresh store reports EventStore Unhealthy until the writer protocol is activated.
                await catalog.ActivateWriterProtocolAsync(application, startupToken).ConfigureAwait(true);

                foreach (string resource in new[] { "security", "eventstore", "chatbot", "recovery-sandbox" })
                {
                    await application.ResourceNotifications.WaitForResourceHealthyAsync(resource, startupToken).ConfigureAwait(true);
                }

                string mailboxAccessToken = await RecoveryAccessTokenProvider
                    .AcquireMailboxAsync(application, mailboxClientSecret, startupToken)
                    .ConfigureAwait(true);
                string controlAccessToken = await RecoveryAccessTokenProvider
                    .AcquireControlAsync(application, startupToken)
                    .ConfigureAwait(true);
                await RecoveryMailboxOwnerProvisioner.SeedAsync(application, mailboxAccessToken, startupToken)
                    .ConfigureAwait(true);
                using (HttpClient mailboxAdmissionClient = application.CreateHttpClient("chatbot"))
                {
                    await AssertMailboxTokenAdmissionAsync(mailboxAdmissionClient, mailboxAccessToken, ServerDiagnostics, startupToken)
                        .ConfigureAwait(true);
                }

                await AssertInvalidMailboxBearerIsRejectedBeforeAdmissionAsync(application, startupToken).ConfigureAwait(true);
                recoveryDaprClient = new DaprClientBuilder()
                    .UseGrpcEndpoint(application.GetEndpoint("chatbot-dapr-cli", "grpc").ToString())
                    .UseHttpEndpoint(application.GetEndpoint("chatbot-dapr-cli", "http").ToString())
                    .Build();
                DaprReadModelStore recoveryReadModels = new(recoveryDaprClient);
                rebuildEraser = recoveryReadModels;
                string evidenceDirectory = canonicalEvidenceDirectory;
                string retentionFailureDirectory = markerRoot;
                LiveRecoveryValidationOptions options = new()
                {
                    Enabled = true,
                    EnvironmentName = "Testing",
                    TestTenantRef = tenantRef,
                    DatasetRef = "recovery-baseline",
                    DatasetVersion = "v1",
                    DatasetVolume = 6,
                    ProjectionSchemaVersion = "chatbot.project-conversation-source-email.v1",
                    ValidationPartitionRef = "recovery-partition-v1",
                    ControllerCapability = LiveRecoveryValidationOptions.AspireControllerCapability,
                    ControllerSecret = controllerSecret,
                    // A reachable per-scenario budget rather than the 4-hour recovery target: ten serial scenarios plus
                    // topology margin have to fit inside WorkflowTimeout, so a 4-hour per-scenario budget was nominal and
                    // silently truncated by the outer deadline. RestorationTimeout remains the lane's measurable recovery
                    // ceiling and is published in every manifest. Twenty rather than the previous twenty-five minutes
                    // because the tenth scenario has to fit the smallest configured workflow window (20 x 10 + 30 min
                    // topology margin = 230 <= 250); both values already exceed MaxRpo, so the controlled-loss channel
                    // can still retain a measured 901-second miss instead of canceling at 900. See
                    // LiveContinuityAspireE2eContractTests.HostedControlledLossBudgetCanMeasurePastRpoTargetWithinSmallestWorkflowWindow.
                    PerScenarioTimeout = TimeSpan.FromMinutes(20),
                    RestorationTimeout = LiveRestorationTimeout,
                    WorkflowTimeout = workflowTimeout,
                    EvidenceDirectory = evidenceDirectory,
                    EvidenceLocator = EvidenceArtifactLocator(),
                };
                options.Validate().ShouldBeNull();
                using EventStoreDurableStateProbe durableState = new(
                    application.GetEndpoint("eventstore-dapr-cli", "http"), options);
                durableState.PresenceWindow.ShouldBe(options.RestorationTimeout);
                durableState.RequestTimeout.ShouldBe(options.RestorationTimeout);
                rebuildEraseTimeout = options.RestorationTimeout;

                CancellationToken workflowToken = cancellationToken;
                AspireRecoverySandboxOperations operations = new(
                    application,
                    eventStore,
                    controllerSecret,
                    mailboxClientSecret,
                    recoveryReadModels,
                    recoveryReadModels,
                    durableState);
                LiveContinuityDrillScenarioRunner liveRunner = new(operations, options);
                CapturingContinuityDrillScenarioRunner runner = new(liveRunner);
                FileRecoveryValidationEvidenceSink evidence = new(
                    options,
                    RecoveryRepositoryCommitResolver.Resolve(),
                    await InstalledDaprRuntimeVersionAsync(cancellationToken).ConfigureAwait(true),
                    ResolvedAspireVersion(),
                    ResolvedAppHostVersion());
                FileRecoveryValidationEvidenceRetentionFailureSink retentionFailures = new(
                    retentionFailureDirectory,
                    evidenceDirectory);
                InMemoryAuditWriter audit = new();
                await RunScenariosAsync().ConfigureAwait(true);

                async ValueTask RunScenariosAsync()
                {
                    ContinuityDrillCoordinator coordinator = new(
                        runner,
                        audit,
                        alerts,
                        new SystemClock(),
                        evidence,
                        retentionFailures);

                    ContinuityDrillOutcome outcome = await coordinator
                        .RunAllScenariosAsync(tenantRef, runId, workflowToken)
                        .ConfigureAwait(true);

                    if (runner.Failures.Count > 0)
                    {
                        throw new AggregateException("Live continuity validation produced unmeasurable scenario failures.", runner.Failures);
                    }

                    AspireControlledLossPathOperations controlledLossOperations = new(operations);
                    LiveControlledLossPathRunner controlledLossRunner = new(controlledLossOperations, options);
                    ControlledLossPathReport controlledLossReport = await RunControlledLossAndRetainAsync(
                        token => controlledLossRunner.RunAsync(tenantRef, runId, token),
                        evidence.RecordAsync,
                        retentionFailures,
                        runId,
                        options.RestorationTimeout,
                        workflowToken).ConfigureAwait(true);

                    string recoveryDatasetPath = Path.Combine(
                        RepositoryRoot(),
                        "tests",
                        "Hexalith.ChatBot.IntegrationTests",
                        "Recovery",
                        "Datasets",
                        "recovery-baseline-v1.json");
                    RecoveryValidationDataset seedDataset = RecoveryValidationDataset.Load(recoveryDatasetPath, tenantRef);
                    RecoveryValidationDataset rebuildDataset = RecoveryValidationDataset.Load(recoveryDatasetPath, tenantRef);
                    RecoveryValidationDatasetDescriptor dataset = rebuildDataset.Descriptor;
                    dataset.Validate(
                        options.DatasetRef,
                        options.DatasetVersion,
                        options.DatasetVolume,
                        options.ProjectionSchemaVersion,
                        options.ValidationPartitionRef).ShouldBeNull();
                    seedDataset.ShouldNotBeSameAs(rebuildDataset);
                    seedDataset.SourceRecords.ShouldNotBeSameAs(rebuildDataset.SourceRecords);
                    InMemoryWormAuditStore seedWorm = new();
                    foreach (AuditEnvelope envelope in seedDataset.AuditEnvelopes)
                    {
                        _ = await seedWorm.AppendAsync(envelope, workflowToken).ConfigureAwait(true);
                    }

                    InMemoryWormAuditStore rebuildWorm = new();
                    foreach (AuditEnvelope envelope in rebuildDataset.AuditEnvelopes)
                    {
                        _ = await rebuildWorm.AppendAsync(envelope, workflowToken).ConfigureAwait(true);
                    }

                    ProjectionRebuildBaselineEvidence baselineEvidence = await LiveProjectionRebuildDriver.SeedBaselineAsync(
                        recoveryReadModels,
                        tenantRef,
                        seedDataset.Descriptor,
                        seedDataset.SourceRecords,
                        seedWorm.EnumerateChain(tenantRef),
                        workflowToken).ConfigureAwait(true);
                    freshPartitionTenant = LiveProjectionRebuildDriver.FreshPartitionTenant(
                        tenantRef,
                        options.ValidationPartitionRef,
                        runId);
                    rebuildFreshKeys = LiveProjectionRebuildDriver.ProjectionKeys(
                        freshPartitionTenant,
                        rebuildDataset.SourceRecords,
                        rebuildWorm.EnumerateChain(tenantRef).ToArray());
                    LiveProjectionRebuildDriver rebuildDriver = new(
                        rebuildDataset.SourceRecords,
                        rebuildWorm,
                        baselineEvidence,
                        recoveryReadModels,
                        recoveryReadModels,
                        dataset,
                        options,
                        new SystemClock());
                    CapturingProjectionRebuildDriver capturingRebuildDriver = new(rebuildDriver);
                    ProjectionRebuildValidationCoordinator rebuildCoordinator = new(
                        capturingRebuildDriver,
                        audit,
                        alerts,
                        new SystemClock(),
                        evidence,
                        retentionFailures);

                    ProjectionRebuildOutcome rebuildOutcome = await rebuildCoordinator
                        .RunAllAsync(tenantRef, [options.DatasetRef], runId, workflowToken)
                        .ConfigureAwait(true);

                    if (capturingRebuildDriver.Failures.Count > 0)
                    {
                        throw new AggregateException(
                            "Live projection-rebuild validation produced unmeasurable scenario failures.",
                            capturingRebuildDriver.Failures);
                    }

                    AspireScopedOutageOperations scopedOperations = new(
                        application,
                        security,
                        controlAccessToken,
                        mailboxClientSecret,
                        controllerSecret,
                        recoveryReadModels,
                        recoveryReadModels,
                        durableState);
                    LiveScopedOutageInjectionDriver liveScopedDriver = new(scopedOperations, options);
                    CapturingScopedOutageInjectionDriver scopedDriver = new(liveScopedDriver);
                    ScopedOutageDegradationValidationCoordinator scopedCoordinator = new(
                        scopedDriver,
                        audit,
                        alerts,
                        new SystemClock(),
                        evidence,
                        retentionFailures);

                    ScopedOutageDegradationOutcome scopedOutcome = await scopedCoordinator
                        .RunAllScenariosAsync(tenantRef, runId, workflowToken)
                        .ConfigureAwait(true);

                    if (scopedDriver.Failures.Count > 0)
                    {
                        throw new AggregateException(
                            "Live scoped-outage validation produced unmeasurable scenario failures.",
                            scopedDriver.Failures.Values);
                    }

                    int expectedEvidence = ContinuityDrillScenarios.All.Count + 2 + ScopedOutageDependencies.All.Count;

                    // The sinks' failure path writes a SECOND report+manifest pair for a substituted Unmeasurable report, so an
                    // exact count turned a genuine sink/manifest error into an opaque count mismatch. Require at least one pair
                    // per scenario and let the manifest contents (asserted below and by the gate) carry the real verdict.
                    // Directory enumeration itself can be the canonical failure. Treat an unreadable/disappearing root as
                    // zero evidence so the independent attempt summary below is still retained with a failed outcome.
                    string[] reportFiles = CanonicalEvidenceFiles(evidenceDirectory, "*.report.json");
                    string[] manifestFiles = CanonicalEvidenceFiles(evidenceDirectory, "*.manifest.json");

                    DateTimeOffset attemptCompletedAtUtc = DateTimeOffset.UtcNow;

                    // Derived from what the run actually produced, not asserted. This field is the one the gate branches on
                    // first, so hand-setting it to true meant the gate was handed its own answer. Continuity Missed and
                    // rebuild equivalence are part of success — not only Unmeasurable/Contained tallies.
                    bool attemptSucceeded =
                        runner.Failures.Count == 0 &&
                        capturingRebuildDriver.Failures.Count == 0 &&
                        scopedDriver.Failures.Count == 0 &&
                        outcome.Unmeasurable == 0 &&
                        outcome.Missed == 0 &&
                        outcome.Met == ContinuityDrillScenarios.All.Count &&
                        string.Equals(controlledLossReport.Verdict, ControlledLossPathVerdicts.Met, StringComparison.Ordinal) &&
                        controlledLossReport.MeasuredRpo > TimeSpan.Zero &&
                        rebuildOutcome.Unmeasurable == 0 &&
                        rebuildOutcome.Equivalent == 1 &&
                        rebuildOutcome.Divergent == 0 &&
                        rebuildOutcome.DurationExceeded == 0 &&
                        scopedOutcome.Unmeasurable == 0 &&
                        scopedOutcome.Contained == ScopedOutageDependencies.All.Count &&
                        scopedOutcome.Breached == 0 &&
                        scopedOutcome.ScopeRecordingExceeded == 0 &&
                        scopedOutcome.Alerted == 0 &&
                        manifestFiles.Length >= expectedEvidence;

                    Dictionary<string, int> alertsDeliveredByJob = new(StringComparer.Ordinal)
                    {
                        [LiveRecoveryValidationJobs.Continuity] = outcome.Alerted,
                        [LiveRecoveryValidationJobs.ControlledLossPath] = 0,
                        [LiveRecoveryValidationJobs.ProjectionRebuild] = rebuildOutcome.Alerted,
                        [LiveRecoveryValidationJobs.ScopedOutage] = scopedOutcome.Alerted,
                    };

                    // Retain the run's own observations in the independent workflow-owned side-channel root so the release
                    // gate can still reconstruct total canonical-directory loss from a fresh process. Alert counts and sweep
                    // completion are facts only this run can see; every threshold they are judged by comes from the release
                    // path's policy, not from here. The workflow stages this root once under `retention-failures`, yielding
                    // exactly one uploaded summary without depending on the canonical evidence directory.
                    // Enabled mirrors the configured option rather than a literal, and the summary is written BEFORE the
                    // outcome assertions below: hand-setting it to true, then only reaching the write on a fully passing run,
                    // made the gate's `live_validation_disabled` and `latest_attempt_incomplete` branches unreachable from any
                    // real artifact. A breached/missed/divergent sweep must still retain a summary saying so.
                    await WriteAttemptSummaryAsync(
                        retentionFailureDirectory,
                        options.Enabled,
                        runId,
                        attemptStartedAtUtc,
                        attemptCompletedAtUtc,
                        attemptSucceeded,
                        alertsDeliveredByJob,
                        cancellationToken).ConfigureAwait(true);

                    // Parse normal evidence only after the independent summary is durable. A truncated, unreadable, or
                    // concurrently removed canonical file must not erase the attempt-level observations needed by replay.
                    List<RecoveryValidationEvidenceManifest> manifests = [];
                    foreach (string manifestFile in manifestFiles)
                    {
                        FileStream stream = File.OpenRead(manifestFile);
                        await using ConfiguredAsyncDisposable streamScope = stream.ConfigureAwait(true);
                        RecoveryValidationEvidenceManifest? manifest = await JsonSerializer
                            .DeserializeAsync<RecoveryValidationEvidenceManifest>(
                                stream,
                                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                                cancellationToken)
                            .ConfigureAwait(true);
                        manifests.Add(manifest.ShouldNotBeNull());
                    }

                    // Load through the SAME bounded loader the out-of-process gate uses. A separate ad-hoc deserialize loop
                    // here applied neither the size bound nor the closed-schema rejection, so identical retained bytes could be
                    // accepted in-process and rejected after upload — and a corrupt marker threw instead of becoming an invalid
                    // candidate the gate can classify.
                    IReadOnlyList<RecoveryValidationEvidenceRetentionFailureMarker?> retentionFailureMarkers =
                        await LiveRecoveryEvidenceGateReplayTests
                            .LoadRetentionFailureMarkersFromDirectoryAsync(
                                retentionFailureDirectory,
                                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                                cancellationToken)
                            .ConfigureAwait(true);

                    // Asserted only after the summary is durable, so a breached/missed/divergent sweep still leaves retained
                    // evidence for the independent gate to reject rather than failing here with nothing written.
                    outcome.ScenariosRun.ShouldBe(ContinuityDrillScenarios.All.Count);
                    outcome.Unmeasurable.ShouldBe(0);
                    outcome.Missed.ShouldBe(0);
                    outcome.Met.ShouldBe(ContinuityDrillScenarios.All.Count);
                    outcome.Alerted.ShouldBe(0);
                    controlledLossReport.Verdict.ShouldBe(ControlledLossPathVerdicts.Met);
                    controlledLossReport.MeasuredRpo.ShouldBeGreaterThan(TimeSpan.Zero);
                    controlledLossReport.MeasuredRpo.ShouldBeLessThanOrEqualTo(RecoveryTargets.MaxRpo);
                    controlledLossReport.PreFaultRetained.ShouldBeTrue();
                    controlledLossReport.CandidateRejected.ShouldBeTrue();
                    controlledLossReport.CandidateAbsent.ShouldBeTrue();
                    controlledLossReport.PostRecoveryRetained.ShouldBeTrue();
                    rebuildOutcome.TenantsValidated.ShouldBe(1);
                    rebuildOutcome.Equivalent.ShouldBe(1);
                    rebuildOutcome.Divergent.ShouldBe(0);
                    rebuildOutcome.DurationExceeded.ShouldBe(0);
                    rebuildOutcome.Unmeasurable.ShouldBe(0);
                    rebuildOutcome.Alerted.ShouldBe(0);
                    scopedOutcome.ScenariosValidated.ShouldBe(ScopedOutageDependencies.All.Count);
                    scopedOutcome.Contained.ShouldBe(ScopedOutageDependencies.All.Count);
                    scopedOutcome.Breached.ShouldBe(0);
                    scopedOutcome.ScopeRecordingExceeded.ShouldBe(0);
                    scopedOutcome.Unmeasurable.ShouldBe(0);
                    scopedOutcome.Alerted.ShouldBe(0);

                    LiveRecoveryValidationEvidenceAttempt attempt = new(
                        Enabled: options.Enabled,
                        RunId: runId,
                        StartedAtUtc: attemptStartedAtUtc,
                        CompletedAtUtc: attemptCompletedAtUtc,
                        LatestAttemptCompletedSuccessfully: attemptSucceeded,
                        Evidence: manifests,
                        RetentionFailureMarkers: retentionFailureMarkers,
                        AlertsDeliveredByJob: alertsDeliveredByJob);

                    // Evaluate at a real wall-clock instant rather than reusing attemptCompletedAtUtc. Passing the completion
                    // timestamp back in made evaluatedAtUtc - CompletedAtUtc identically zero, so neither the attempt-level nor
                    // the per-manifest staleness branch could ever fire.
                    //
                    // This in-process evaluation is a fast smoke check only. The authoritative, independent evaluation runs in
                    // a separate nightly process after the producer exits, using only the retained bundle and pinned policy.
                    LiveRecoveryValidationEvidenceGateDecision gate = LiveRecoveryValidationEvidenceGate.Evaluate(
                        attempt,
                        new LiveRecoveryValidationGatePolicy(
                            ConfiguredProjectionDatasets: [options.DatasetRef],
                            TargetDeviationsBlockRelease: true,
                            RequiredDriverMode: RecoveryValidationEvidenceManifest.LiveDriverMode,
                            MaximumEvidenceAge: options.MaximumEvidenceAge,
                            ExpectedDatasetVersion: options.DatasetVersion,
                            MinimumDatasetVolume: options.DatasetVolume,
                            MaximumMeasurableRecoveryCeilingSeconds: options.RestorationTimeout.TotalSeconds),
                        DateTimeOffset.UtcNow);
                    gate.IsStopShip.ShouldBeFalse(string.Join(',', gate.StopShipReasons));
                    gate.TargetDeviationReasons.ShouldBeEmpty();

                    reportFiles.Length.ShouldBeGreaterThanOrEqualTo(expectedEvidence);
                    manifestFiles.Length.ShouldBe(
                        reportFiles.Length,
                        "Every retained report must have a matching evidence manifest.");
                }
            }

            ValueTask TeardownApplicationAsync()
                => RunWithTeardownAsync(
                    () => new ValueTask(EraseRebuildPartitionAndDisposeClientAsync(
                        recoveryDaprClient,
                        rebuildEraser,
                        rebuildFreshKeys,
                        rebuildEraseTimeout,
                        runId,
                        freshPartitionTenant)),
                    application.DisposeAsync);
        }
    }

    /// <summary>Runs recovery work and its teardown while preserving failures from both phases.</summary>
    /// <param name="run">The recovery work to execute.</param>
    /// <param name="teardown">The teardown to perform after recovery work finishes or fails.</param>
    internal static async ValueTask RunWithTeardownAsync(Func<ValueTask> run, Func<ValueTask> teardown)
    {
        ExceptionDispatchInfo? runFailure = null;
        try
        {
            await run().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            runFailure = ExceptionDispatchInfo.Capture(exception);
        }

        try
        {
            await teardown().ConfigureAwait(true);
        }
        catch (Exception teardownFailure) when (runFailure is not null)
        {
            throw new AggregateException("Recovery work and teardown both failed.",
                runFailure.SourceException, teardownFailure);
        }

        runFailure?.Throw();
    }

    /// <summary>Performs post-capture compensation while the read-model client is still available.</summary>
    /// <param name="recoveryClient">The client owned by the recovery attempt, when construction succeeded.</param>
    /// <param name="rebuildEraser">The conditional eraser backed by the client, when available.</param>
    /// <param name="rebuildFreshKeys">The exact keys that the rebuild could have written.</param>
    /// <param name="rebuildEraseTimeout">The independent cleanup deadline.</param>
    /// <param name="runId">The attempt identifier for cleanup diagnostics.</param>
    /// <param name="freshPartitionTenant">The rebuild partition identifier for cleanup diagnostics.</param>
    internal static async Task EraseRebuildPartitionAndDisposeClientAsync(
        IDisposable? recoveryClient,
        IReadModelConditionalEraser? rebuildEraser,
        IReadOnlyList<string>? rebuildFreshKeys,
        TimeSpan rebuildEraseTimeout,
        string runId,
        string? freshPartitionTenant)
    {
        using (recoveryClient)
        {
            // Decision 2 option 1: Task 4 may have left failed-partition keys; erase after evidence capture attempt.
            if (rebuildEraser is not null && rebuildFreshKeys is { Count: > 0 })
            {
                try
                {
                    await LiveProjectionRebuildDriver
                        .ErasePartitionAsync(rebuildEraser, rebuildFreshKeys, rebuildEraseTimeout)
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // Prefer disposing the topology; stranded keys are still better than blocking teardown. Log
                    // rather than silently discard: a repeated failure here is exactly the "stranded fresh-partition
                    // keys poison later runs" scenario this compensating erase exists to prevent, and nothing else
                    // connects a later poisoned run back to this cause.
                    Console.Error.WriteLine(
                        $"Post-rebuild compensating erase failed for run '{runId}', partition '{freshPartitionTenant}' " +
                        $"({rebuildFreshKeys.Count} keys): {exception}");
                }
            }
        }
    }

    /// <summary>Retains an incomplete independent attempt summary after a failure within the prepared attempt.</summary>
    /// <param name="run">The complete coordinator sequence, including setup and final assertions.</param>
    /// <param name="directory">The workflow-owned independent summary directory.</param>
    /// <param name="enabled">Whether the live attempt is enabled.</param>
    /// <param name="runId">The attempt's correlation identifier.</param>
    /// <param name="startedAtUtc">The original attempt start.</param>
    /// <param name="alerts">Successfully delivered alerts observed by this attempt.</param>
    /// <param name="summaryTimeout">The independent failure-retention budget.</param>
    /// <returns>Completion after the sequence, or the original failure after retention.</returns>
    internal static async ValueTask RunRecoveryAttemptAsync(
        Func<ValueTask> run,
        string directory,
        bool enabled,
        string runId,
        DateTimeOffset startedAtUtc,
        InMemoryOperatorAlertSink alerts,
        TimeSpan summaryTimeout)
    {
        try
        {
            await run().ConfigureAwait(false);
        }
        catch (Exception primaryFailure)
        {
            IReadOnlyList<OperatorAlert> delivered = alerts.Alerts
                .Where(alert => string.Equals(alert.CorrelationId, runId, StringComparison.Ordinal)).ToArray();
            Dictionary<string, int> counts = new(StringComparer.Ordinal)
            {
                [LiveRecoveryValidationJobs.Continuity] = delivered.Count(alert => alert.Kind == OperatorAlertKind.ContinuityDrillTargetMissed),
                [LiveRecoveryValidationJobs.ControlledLossPath] = 0,
                [LiveRecoveryValidationJobs.ProjectionRebuild] = delivered.Count(alert => alert.Kind == OperatorAlertKind.ProjectionRebuildValidationFailed),
                [LiveRecoveryValidationJobs.ScopedOutage] = delivered.Count(alert => alert.Kind == OperatorAlertKind.ScopedOutageDegradationBreach),
            };
            try
            {
                using CancellationTokenSource deadline = new(summaryTimeout);
                if (summaryTimeout == TimeSpan.Zero)
                {
                    await deadline.CancelAsync().ConfigureAwait(false);
                }

                deadline.Token.ThrowIfCancellationRequested();
                await WriteAttemptSummaryAsync(directory, enabled, runId, startedAtUtc, DateTimeOffset.UtcNow,
                    latestAttemptCompletedSuccessfully: false, counts, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception retentionFailure)
            {
                throw new AggregateException("The recovery attempt failed and its summary could not be retained.",
                    primaryFailure, retentionFailure);
            }

            throw;
        }
    }

    /// <summary>Runs and retains controlled-loss evidence, writing the fourth-job marker before any failure escapes.</summary>
    internal static async ValueTask<ControlledLossPathReport> RunControlledLossAndRetainAsync(
        Func<CancellationToken, ValueTask<ControlledLossPathReport>> run,
        Func<ControlledLossPathReport, CancellationToken, ValueTask> retain,
        IRecoveryValidationEvidenceRetentionFailureSink retentionFailures,
        string runId,
        TimeSpan markerTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(retain);
        ArgumentNullException.ThrowIfNull(retentionFailures);
        try
        {
            ControlledLossPathReport report = await run(cancellationToken).ConfigureAwait(false);
            await retain(report, cancellationToken).ConfigureAwait(false);
            return report;
        }
        catch (Exception primaryFailure)
        {
            Exception? markerFailure = null;
            try
            {
                using CancellationTokenSource markerDeadline = new(markerTimeout);
                await retentionFailures.RecordAsync(
                    RecoveryValidationEvidenceRetentionFailureMarker.Create(
                        runId,
                        LiveRecoveryValidationJobs.ControlledLossPath,
                        ControlledLossPathReport.SubscriptionNotificationRejectionScenario,
                        DateTimeOffset.UtcNow),
                    markerDeadline.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                markerFailure = exception;
            }

            if (markerFailure is not null)
            {
                throw new AggregateException(
                    "Controlled-loss evidence failed and its retention-failure marker could not be written.",
                    primaryFailure,
                    markerFailure);
            }

            throw;
        }
    }

    private static async ValueTask WriteAttemptSummaryAsync(
        string directory,
        bool enabled,
        string runId,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        bool latestAttemptCompletedSuccessfully,
        IReadOnlyDictionary<string, int> alertsDeliveredByJob,
        CancellationToken cancellationToken)
    {
        LiveRecoveryValidationAttemptSummary summary = new()
        {
            Enabled = enabled,
            RunId = runId,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = completedAtUtc,
            LatestAttemptCompletedSuccessfully = latestAttemptCompletedSuccessfully,
            AlertsDeliveredByJob = alertsDeliveredByJob,
        };
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(
            Path.Combine(directory, LiveRecoveryValidationAttemptSummary.FileName),
            JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the locator naming the workflow artifact this run's evidence is actually uploaded as. It was a literal
    /// (<c>artifact:live-recovery-validation</c>) that matched neither uploaded artifact name, so every retained
    /// manifest pointed a reviewer at nothing; <see cref="RecoveryValidationEvidenceManifest.IsSafeArtifactLocator"/>
    /// is a syntax check and cannot catch that.
    /// </summary>
    private static string EvidenceArtifactLocator()
    {
        string? configured = Environment.GetEnvironmentVariable(EvidenceArtifactVariable);
        string locator = $"artifact:{(string.IsNullOrWhiteSpace(configured) ? "live-recovery-validation-evidence" : configured.Trim())}";
        if (!RecoveryValidationEvidenceManifest.IsSafeArtifactLocator(locator))
        {
            throw new InvalidOperationException(
                "HEXALITH_CHATBOT_RECOVERY_EVIDENCE_ARTIFACT is not a safe artifact locator.");
        }

        return locator;
    }

    private static string PrepareRetentionFailureDirectory(string evidenceDirectory)
    {
        string? configured = Environment.GetEnvironmentVariable(RetentionFailureDirectoryVariable);
        if (string.IsNullOrWhiteSpace(configured) || !Path.IsPathFullyQualified(configured))
        {
            throw new InvalidOperationException(
                $"{RetentionFailureDirectoryVariable} must name an absolute workflow-owned runner-temp directory.");
        }

        return FileRecoveryValidationEvidenceRetentionFailureSink.PrepareForAttempt(configured, evidenceDirectory);
    }

    private static string[] CanonicalEvidenceFiles(string evidenceDirectory, string pattern)
    {
        try
        {
            return Directory.Exists(evidenceDirectory)
                ? Directory.GetFiles(evidenceDirectory, pattern)
                : [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static TimeSpan RecoveryWorkflowTimeout(string? configured)
    {
        const int DefaultMinutes = 300;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return TimeSpan.FromMinutes(DefaultMinutes);
        }

        string normalized = configured.Trim();
        if (!int.TryParse(
                normalized,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int minutes)
            || minutes is < 1 or > DefaultMinutes)
        {
            throw new InvalidOperationException(
                "HEXALITH_CHATBOT_RECOVERY_WORKFLOW_TIMEOUT_MINUTES must be an integer from 1 through 300.");
        }

        return TimeSpan.FromMinutes(minutes);
    }

    private static async Task RequireTier3RuntimeAsync(CancellationToken cancellationToken)
    {
        bool available = string.Equals(Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TIER3"), "1", StringComparison.Ordinal) &&
            await CommandSucceedsAsync("docker", "info", cancellationToken).ConfigureAwait(false) &&
            await CommandSucceedsAsync("dapr", "--version", cancellationToken).ConfigureAwait(false);
        bool required = string.Equals(Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TIER3_REQUIRED"), "1", StringComparison.Ordinal);
        if (required && !available)
        {
            throw new InvalidOperationException("The required live-recovery Tier-3 runtime is unavailable.");
        }

        Assert.SkipUnless(available, "Set HEXALITH_CHATBOT_TIER3=1 with Docker and DAPR available to run live recovery validation.");
    }

    private static async Task<bool> CommandSucceedsAsync(string fileName, string arguments, CancellationToken cancellationToken)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return false;
            }

            _ = await RecoveryRuntimeProcess.ReadOutputAsync(process, RuntimeProbeTimeout, cancellationToken)
                .ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    /// <summary>Reads the AppHost assembly version so a bump cannot silently leave a hardcoded provenance token.</summary>
    private static string ResolvedAppHostVersion()
    {
        System.Reflection.Assembly assembly = System.Reflection.Assembly.Load("Hexalith.ChatBot.AppHost");
        string informational = assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? string.Empty;

        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        string version = plus < 0 ? informational : informational[..plus];
        return AuditMetadata.IsSafeStableIdentifier(version)
            ? version
            : throw new InvalidOperationException("The AppHost version was not a safe evidence token.");
    }

    /// <summary>Reads the Aspire version from the loaded assembly so a package bump cannot silently invalidate it.</summary>
    private static string ResolvedAspireVersion()
    {
        string informational = typeof(DistributedApplication).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion
            ?? typeof(DistributedApplication).Assembly.GetName().Version?.ToString()
            ?? string.Empty;

        // Informational versions can carry a '+<sha>' build metadata suffix that is not a safe evidence token.
        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        string version = plus < 0 ? informational : informational[..plus];
        return AuditMetadata.IsSafeStableIdentifier(version)
            ? version
            : throw new InvalidOperationException("The Aspire version was not a safe evidence token.");
    }

    private static async Task<string> InstalledDaprRuntimeVersionAsync(CancellationToken cancellationToken)
    {
        using Process? process = Process.Start(new ProcessStartInfo("dapr", "--version")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        });
        if (process is null)
        {
            throw new InvalidOperationException("The DAPR runtime version could not be resolved for live evidence.");
        }

        string stdout;
        try
        {
            stdout = await RecoveryRuntimeProcess.ReadOutputAsync(process, RuntimeProbeTimeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            throw new InvalidOperationException("The DAPR runtime version could not be resolved for live evidence.", exception);
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("The DAPR runtime version could not be resolved for live evidence.");
        }

        string? runtimeLine = stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SingleOrDefault(line => line.StartsWith("Runtime version:", StringComparison.OrdinalIgnoreCase));
        string runtimeVersion = runtimeLine?["Runtime version:".Length..].Trim() ?? string.Empty;
        return AuditMetadata.IsSafeStableIdentifier(runtimeVersion)
            ? runtimeVersion
            : throw new InvalidOperationException("The DAPR runtime version was not a safe evidence token.");
    }

    /// <summary>
    /// Proves the recovery mailbox bearer is admitted by the running ChatBot, not by a re-implementation of admission
    /// inside the test process. The previous version base64-decoded the JWT payload WITHOUT verifying its signature,
    /// hand-built a <see cref="ClaimsPrincipal"/>, and ran the admission stages locally — so signature, issuer,
    /// audience, expiry and server-side scope enforcement were all invisible, and ChatBot could have stopped
    /// validating token signatures entirely while this probe still passed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The problem type proves the bearer cleared authentication, trusted tenant binding, authorization and its
    /// service-client grant. Production currently returns <c>503 canonical-execution-unavailable</c> at the owner
    /// evidence/atomic-participation boundary, before any dispatch or mutation. The historical
    /// <c>503 dispatch-unavailable</c> path also follows those checks and remains recognized.
    /// Neither response proves accepted mutation or owner execution.
    /// </para>
    /// <para>
    /// A <c>400</c>/<c>422</c> is never admission proof. Authentication precedes OpenAPI request validation, and
    /// validation precedes admission, so a contract-invalid body answers the versioned <c>400</c> after authentication
    /// but before admission: it proves at most authentication. The retired probe body (an incomplete mailbox source)
    /// proved nothing, because contract validation then preceded authentication and its <c>400</c> answered any token.
    /// The probe now sends <see cref="MailboxAdmissionProbeBody"/>, which satisfies the published contract and is
    /// invalid only after admission. <c>ServerBootstrapApiTests</c> pins this authentication/validation/admission
    /// order in-process.
    /// </para>
    /// </remarks>
    /// <param name="client">The HTTP client connected to the ChatBot command endpoint.</param>
    /// <param name="accessToken">The mailbox bearer.</param>
    /// <param name="serverDiagnostics">Provides server diagnostics if the probe fails.</param>
    /// <param name="cancellationToken">Cancellation for the existing startup budget.</param>
    internal static async Task AssertMailboxTokenAdmissionAsync(
        HttpClient client,
        string accessToken,
        Func<string> serverDiagnostics,
        CancellationToken cancellationToken)
    {
        // Contract-valid but deliberately non-executable: Auth must pass; atomic participation remains unavailable
        // and IntakeId is not a ULID if dispatch is ever reached. The command must not be Accepted.
        string body = MailboxAdmissionProbeBody(ChatBotCommandId.New().Value);
        HttpStatusCode? lastStatus = null;
        // The probe used to report only the status code, so a persistent 503 could not be told apart from a slow
        // start and never named its own reason code. ChatBot answers this path with a redacted ProblemDetails whose
        // `type` distinguishes dispatch-unavailable from audit-unavailable (both deliberately reuse the same safe
        // catalog code); retaining a bounded copy of the last document turns the failure into a diagnosis. It is
        // test output only and never reaches an evidence artifact.
        string? lastProblemDetails = null;
        while (true)
        {
            try
            {
                using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.Add("X-Correlation-Id", ChatBotCorrelationId.New().Value);
                using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

                // This probe proves only that the bearer crossed the authority boundary. A recognized 503 can
                // return immediately; it does not establish EventStore/DAPR readiness or successful mutation.
                lastStatus = response.StatusCode;
                string problemDetails = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                lastProblemDetails = problemDetails.Length > 512
                    ? problemDetails[..512]
                    : problemDetails;

                // The only boundary proof (see the remarks above): these problem types are emitted only after
                // authentication, tenant binding and authorization, so observing one proves the bearer passed that
                // boundary -- not that any mutation was admitted.
                if (ProvesMailboxAdmission(response.StatusCode, problemDetails))
                {
                    return;
                }

                if (!IsTransientMailboxAdmissionStatus(response.StatusCode))
                {
                    throw new InvalidOperationException(
                        $"The recovery mailbox admission probe returned an unexpected status {(int)response.StatusCode}. "
                        + $"Response: {lastProblemDetails}{Environment.NewLine}{serverDiagnostics()}");
                }
            }
            catch (HttpRequestException)
            {
                // The endpoint or its DAPR command path is still starting; retry inside the existing startup budget.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A per-request HttpClient timeout is transient while the command path warms up.
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException(
                    "The recovery mailbox admission probe never admitted inside the startup budget; last observed "
                    + (lastStatus is null
                        ? "no HTTP response."
                        : $"status {(int)lastStatus.Value}. Response: {lastProblemDetails}")
                    + Environment.NewLine
                    + serverDiagnostics());
            }
        }
    }

    /// <summary>
    /// Recognises the bounded problem types emitted after the mailbox authentication and authority checks.
    /// </summary>
    /// <param name="problemDetails">The verbatim response body.</param>
    /// <returns><see langword="true"/> for a canonical-execution-unavailable or dispatch-unavailable problem.</returns>
    internal static bool IsPostAuthorizationUnavailableProblem(string problemDetails)
    {
        if (string.IsNullOrWhiteSpace(problemDetails))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(problemDetails);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("type", out JsonElement type)
                && type.ValueKind == JsonValueKind.String
                && (type.GetString() is ChatBotProblemTypes.DispatchUnavailable or ChatBotProblemTypes.CanonicalExecutionUnavailable);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // JSON parsing can succeed before GetString rejects an invalid escaped surrogate.
            // An unreadable problem type leaves the response subject to the existing startup retry budget.
            return false;
        }
    }

    /// <summary>Whether a response pair proves the caller was admitted past the auth boundary.</summary>
    /// <remarks>
    /// Both halves are required: a matching post-authorization problem document under another HTTP status
    /// does not prove the mailbox boundary checks. Exposed rather than inlined so the contract test can drive this
    /// decision instead of re-implementing it -- an inline copy asserted itself and left the production
    /// conjunction unpinned.
    /// </remarks>
    /// <param name="statusCode">The observed status.</param>
    /// <param name="problemDetails">The verbatim response body.</param>
    /// <returns><see langword="true"/> when the pair proves admission.</returns>
    internal static bool ProvesMailboxAdmission(HttpStatusCode statusCode, string problemDetails)
        => statusCode == HttpStatusCode.ServiceUnavailable
            && IsPostAuthorizationUnavailableProblem(problemDetails);

    /// <summary>Classifies only startup statuses that can become healthy without changing the probe request.</summary>
    /// <remarks>
    /// Enumerated rather than a <c>&gt;= 500</c> catch-all. The catch-all subsumed every explicitly listed 5xx clause
    /// and contradicted this summary: it also retried statuses that never become healthy on their own -- notably
    /// <c>501 NotImplemented</c> and <c>505 HttpVersionNotSupported</c> -- burning the whole startup budget on a
    /// permanent misconfiguration and discarding the status code that would have named it.
    /// <c>500 InternalServerError</c> stays transient: the command spine genuinely returns it while warming.
    /// </remarks>
    internal static bool IsTransientMailboxAdmissionStatus(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.InsufficientStorage;

    /// <summary>
    /// The probe's fixed intake identity: deliberately not a ULID so an admitted probe fails in dispatch planning, and
    /// the exact resource <see cref="RecoveryMailboxOwnerProvisioner"/> seeds the mailbox operation grant for.
    /// </summary>
    internal const string MailboxAdmissionProbeIntakeId = "not-a-ulid";

    /// <summary>
    /// The contract-valid mailbox admission probe body: every published <c>CaptureMailboxMessageIntake</c> member is
    /// present with its declared type, so an authenticated request passes OpenAPI validation and reaches admission.
    /// Once its owner grants are seeded, live admission refuses it with the canonical-execution <c>503</c> before
    /// dispatch. While A6/A13 stay open the gateway refuses those grants too, so the seed fails fast and the probe is
    /// not sent (see <see cref="RecoveryMailboxOwnerProvisioner"/>). As a backstop, the intake identity is
    /// deliberately not a ULID, so a request admitted past that refusal fails in dispatch planning before any
    /// external write. The provider message identity embeds the command ID so a probe never shares its
    /// mailbox-intake deduplication key with an earlier run against the same persistent state store.
    /// </summary>
    /// <param name="commandId">The caller-stable command identifier.</param>
    /// <returns>The JSON request body.</returns>
    internal static string MailboxAdmissionProbeBody(string commandId)
        => $$"""
            {"commandId":"{{commandId}}","commandType":"CaptureMailboxMessageIntake","command":{"intakeId":"{{MailboxAdmissionProbeIntakeId}}","source":{"providerMessageId":"recovery-admission-probe-{{commandId}}","internetMessageId":"<recovery-admission-probe-{{commandId}}@example.test>","conversationId":"recovery-admission-probe-{{commandId}}","threadId":null,"mailboxId":"recovery-admission-probe","sender":{"address":"probe@example.test","displayName":null},"receivedAt":"2026-08-01T00:00:00Z","sentAt":null,"createdAt":null,"sourceTimezone":null,"sourceContext":"mailbox:metadata","sourceSchemaVersion":1},"recipients":[],"attachments":[]},"origin":"mailbox","requestSchemaVersion":"v1"}
            """;

    /// <summary>
    /// Companion to <see cref="AssertMailboxTokenAdmissionAsync"/>: proves an invalid bearer is rejected at the
    /// authentication boundary, before admission, by sending the identical contract-valid probe body with a forged
    /// bearer and requiring <c>401</c>. Authentication precedes contract validation; using the same body holds the
    /// request contract constant between the valid- and invalid-bearer probes.
    /// </summary>
    private static async Task AssertInvalidMailboxBearerIsRejectedBeforeAdmissionAsync(
        DistributedApplication application,
        CancellationToken cancellationToken)
    {
        using HttpClient client = application.CreateHttpClient("chatbot");
        string body = MailboxAdmissionProbeBody(ChatBotCommandId.New().Value);
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        request.Headers.Add("X-Correlation-Id", ChatBotCorrelationId.New().Value);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException(
                $"An invalid mailbox bearer returned {(int)response.StatusCode} instead of 401 for a contract-valid body — " +
                "the authentication boundary did not reject it before admission.");
        }
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
    }
}
