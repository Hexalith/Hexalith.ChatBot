using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Adapters.Conversations;
using Hexalith.ChatBot.Server.Adapters.Folders;
using Hexalith.ChatBot.Server.Adapters.AiProvider;
using Hexalith.ChatBot.Server.Adapters.Mailbox;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Adapters.Projects;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.AiExecution;
using Hexalith.ChatBot.Server.Lifecycle.Retry;
using Hexalith.ChatBot.Server.Notifications;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Operations.PeriodicEnforcement;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Projections.DerivedStores;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Registration;
using Hexalith.EventStore.DomainService;

using Dapr.Workflow;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Gateway;

internal static class CommandGatewayServiceCollectionExtensions
{
    /// <summary>The DAPR app id of the EventStore command gateway the dispatcher invokes via service invocation.</summary>
    private const string EventStoreDaprAppId = "eventstore";

    // The DAPR sidecar/proxy endpoints bind the IPv4 loopback (127.0.0.1). On dual-stack hosts (e.g. WSL2)
    // "localhost" resolves to ::1 first and the connection is refused, so every sidecar endpoint the chatbot
    // dials must use the IPv4 literal.
    private static string Ipv4Loopback(string endpoint)
        => endpoint.Replace("localhost", "127.0.0.1", StringComparison.OrdinalIgnoreCase);

    private static Dapr.Client.DaprClient BuildDaprClient(System.Text.Json.JsonSerializerOptions? jsonSerializerOptions = null)
    {
        Dapr.Client.DaprClientBuilder builder = new();
        if (jsonSerializerOptions is not null)
        {
            _ = builder.UseJsonSerializationOptions(jsonSerializerOptions);
        }

        string? grpcEndpoint = Environment.GetEnvironmentVariable("DAPR_GRPC_ENDPOINT");
        string resolved = Ipv4Loopback(string.IsNullOrWhiteSpace(grpcEndpoint)
            ? $"http://127.0.0.1:{Environment.GetEnvironmentVariable("DAPR_GRPC_PORT") ?? "50001"}"
            : grpcEndpoint);
        _ = builder.UseGrpcEndpoint(resolved);

        string? httpEndpoint = Environment.GetEnvironmentVariable("DAPR_HTTP_ENDPOINT");
        _ = builder.UseHttpEndpoint(Ipv4Loopback(string.IsNullOrWhiteSpace(httpEndpoint)
            ? $"http://127.0.0.1:{Environment.GetEnvironmentVariable("DAPR_HTTP_PORT") ?? "3500"}"
            : httpEndpoint));

        return builder.Build();
    }

    public static IServiceCollection AddChatBotCommandGateway(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpContextAccessor();
        services.TryAddSingleton<ChatBotAuthorityCatalog>();
        services.TryAddSingleton<ChatBotCommandAdmissionCatalog>();
        services.TryAddSingleton<IChatBotAdmissionEvidenceSource, UnavailableChatBotAdmissionEvidenceSource>();
        services.TryAddSingleton<IChatBotAdmissionEvidenceValidator, ChatBotAdmissionEvidenceValidator>();
        services.TryAddSingleton<ServiceClientGrantProjectionCache>();
        services.TryAddScoped<ChatBotRequestContextResolver>();
        services.TryAddScoped<IChatBotOwnerAuthorityProvider, CurrentChatBotOwnerAuthorityProvider>();
        services.TryAddScoped<ChatBotRequestAuthorizer>();
        services.TryAddSingleton<ChatBotAttemptRecorder>();
        services.TryAddScoped<ChatBotStreamReadProofSource>();


        // The section MUST be bound: without it the validator only ever sees the disabled defaults, the named section
        // is never read, and a deployment that sets ChatBot:LiveRecoveryValidation:Enabled=true (or a Production
        // EnvironmentName, or a non-replay-test tenant) is silently ignored instead of failing closed at startup.
        //
        // Validation itself is registered as an IValidateOptions<LiveRecoveryValidationOptions> singleton
        // (LiveRecoveryValidationOptionsValidator) rather than an inline .Validate(...) predicate: the inline builder
        // overload only ever surfaces the fixed generic message passed at registration time, discarding the specific
        // reason LiveRecoveryValidationOptions.Validate() computed.
        _ = services
            .AddOptions<LiveRecoveryValidationOptions>()
            .BindConfiguration("ChatBot:LiveRecoveryValidation")
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LiveRecoveryValidationOptions>, LiveRecoveryValidationOptionsValidator>();
        services.TryAddSingleton<IRecoveryValidationEvidenceSink>(DiscardingRecoveryValidationEvidenceSink.Instance);
        services.TryAddSingleton<IRecoveryValidationEvidenceRetentionFailureSink>(
            DiscardingRecoveryValidationEvidenceRetentionFailureSink.Instance);

        // Local SDK submissions are refused before reaching EventStore while A13 is open. Keep
        // the SDK's Dapr service-invocation handler innermost for reads and catalog calls. The
        // literal sidecar URL must match the endpoint observed by the Development catalog.
        string daprHttpEndpoint = Environment.GetEnvironmentVariable("DAPR_HTTP_ENDPOINT")
            ?? $"http://127.0.0.1:{Environment.GetEnvironmentVariable("DAPR_HTTP_PORT") ?? "3500"}";
        string? daprApiToken = Environment.GetEnvironmentVariable("DAPR_API_TOKEN");
        // Pin the destination at startup so configuration reloads cannot redirect a command retry.
        string eventStoreAppId = configuration?["ChatBot:EventStoreDaprAppId"] ?? EventStoreDaprAppId;
        services.AddTransient<ChatBotCanonicalCommandRefusalHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, ChatBotCanonicalCommandRefusalFilter>());
        _ = services
            .AddEventStoreGatewayClient(options => options.BaseAddress = new Uri(daprHttpEndpoint))
            .AddEventStoreDaprServiceInvocation(eventStoreAppId, daprApiToken);
        _ = services.AddHttpClient<ChatBotBoundOwnerStreamGateway>(client => client.BaseAddress = new Uri(daprHttpEndpoint))
            .AddEventStoreDaprServiceInvocation(eventStoreAppId, daprApiToken);

        // M0 read model is projected into an in-memory, tenant-partitioned store (mirrors the Folders default;
        // the DAPR chatbot-statestore-backed store is the production swap). Projection writes stay idempotent
        // and order-tolerant through the handler.
        services.TryAddSingleton<IGovernedOperationProjectionStore, InMemoryGovernedOperationProjectionStore>();
        services.TryAddSingleton<GovernedOperationProjectionHandler>();
        services.TryAddSingleton<IGovernedControlStateProjectionStore, InMemoryGovernedControlStateProjectionStore>();
        services.TryAddSingleton<GovernedControlStateProjectionHandler>();
        services.TryAddSingleton<IParticipantResolutionProjectionStore, InMemoryParticipantResolutionProjectionStore>();
        services.TryAddSingleton<IParticipantDisplayDirectory, UnavailableParticipantDisplayDirectory>();
        services.TryAddSingleton<ParticipantResolutionProjectionHandler>();
        // Story 10.6b: the project-conversation read model emits a metadata-only projection-changed signal when an AI
        // response progress row is materialized. The no-op publisher is the safe default (no transport); a host enables
        // the DAPR pub/sub relay to EventStore's ProjectionChangedHub via AddChatBotProjectionChangeNotifications.
        services.TryAddSingleton<IProjectConversationChangePublisher, NoOpProjectConversationChangePublisher>();
        services.TryAddSingleton<IMailboxAssociationChangePublisher, NoOpMailboxAssociationChangePublisher>();
        services.TryAddSingleton<MailboxAssociationProjectionBindings>();
        services.TryAddSingleton<MailboxAssociationProjectionDiagnostics>();
        services.TryAddScoped<MailboxAssociationSourceReader>();
        services.TryAddScoped<MailboxAssociationContextReader>();
        services.AddKeyedScoped<Hexalith.EventStore.Client.Streams.IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey,
            (provider, _) => new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(
                provider.GetRequiredService<ChatBotBoundOwnerStreamGateway>(), TimeProvider.System, TimeSpan.FromSeconds(5), requireNativeProof: true));
        services.TryAddSingleton<IProjectConversationProjectionStore, InMemoryProjectConversationProjectionStore>();
        services.TryAddSingleton<IMailboxAttachmentContentSource, UnavailableMailboxAttachmentContentSource>();
        // Story 9.4 (FR95/FR95a): replay/simulation outbound isolation. The production outbound sender stays the
        // existing UnavailableOutboundMailboxSender (the only production impl today). The tenant-aware
        // ReplayAwareOutboundMailboxSender is the single IOutboundMailboxSender the dispatcher resolves: it routes a
        // TEST tenant (ReplayTenantPolicy.IsTestTenant) to the TestModeOutboundMailboxSender (intercept + record to the
        // tenant-partitioned outbound-trace store, never send) and every PRODUCTION tenant to the production sender
        // unchanged. Production tenants are never reachable to the test-mode adapter — one decision point, by construction.
        services.TryAddSingleton<IOutboundTraceStore, InMemoryOutboundTraceStore>();
        services.TryAddSingleton<UnavailableOutboundMailboxSender>();
        services.TryAddSingleton<TestModeOutboundMailboxSender>();
        services.TryAddSingleton<IOutboundMailboxSender>(static provider => new ReplayAwareOutboundMailboxSender(
            provider.GetRequiredService<UnavailableOutboundMailboxSender>(),
            provider.GetRequiredService<TestModeOutboundMailboxSender>()));
        // Story 9.5 (FR55a/NFR9a): the tenant-partitioned-by-construction derived-store seam (vector index, embedding
        // store, prompt-context cache, candidate-ranking cache). The in-memory default keeps one partition per
        // {tenant}:{derived-class} so a cross-tenant read is a key miss at the store layer — the M2 live
        // Redis-Vector/FalkorDB binding is an additive IDerivedStore behind this same interface (DerivedStorePartition).
        services.TryAddSingleton<IDerivedStore, InMemoryDerivedStore>();
        services.TryAddSingleton<IFolderStore, UnavailableFolderStore>();
        services.TryAddSingleton<IAttachmentScanner, PassThroughAttachmentScanner>();
        services.TryAddSingleton<IAttachmentUnsafeHandlingResolver, DefaultAttachmentUnsafeHandlingResolver>();
        services.TryAddSingleton<IAttachmentSafetyPolicy, DefaultAttachmentSafetyPolicy>();
        services.TryAddSingleton<IAttachmentAuthorizationService, ProjectionAttachmentAuthorizationService>();
        services.TryAddSingleton<IAttachmentCaptureCoordinator, AttachmentCaptureCoordinator>();
        services.TryAddSingleton<IProjectAiContextPackageAssembler, DefaultProjectAiContextPackageAssembler>();
        services.TryAddSingleton<IA5ProviderGateEvaluator, OpenA5ProviderGateEvaluator>();
        services.TryAddSingleton<IUntrustedInstructionGuard, UntrustedInstructionGuard>();
        services.TryAddSingleton<IAiSummaryContentSource, UnavailableAiSummaryContentSource>();
        services.TryAddSingleton<ITenantAiPolicySnapshotProvider, UnavailableTenantAiPolicySnapshotProvider>();
        services.TryAddSingleton<IAiActionPolicyEvaluator, DefaultAiActionPolicyEvaluator>();
        services.TryAddSingleton<IAiAssistanceProvider, DisabledAiAssistanceProvider>();
        services.TryAddSingleton<IAiExecutionWorkStore, InMemoryAiExecutionWorkStore>();
        services.TryAddSingleton<AiExecutionCoordinator>();
        services.TryAddSingleton<IAiExecutionCoordinator>(static provider => provider.GetRequiredService<AiExecutionCoordinator>());
        services.TryAddSingleton<IApprovedAiActionCommandAllowlist, ApprovedAiActionCommandAllowlist>();
        services.TryAddScoped<Hexalith.EventStore.Client.Streams.IAuthoritativeEventStreamReader>(provider =>
            new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(provider.GetRequiredService<ChatBotBoundOwnerStreamGateway>(),
                TimeProvider.System, TimeSpan.FromSeconds(5)));
        services.AddKeyedScoped<Hexalith.EventStore.Client.Streams.IAuthoritativeEventStreamReader>("review-queue-native", (provider, _) =>
            new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(provider.GetRequiredService<ChatBotBoundOwnerStreamGateway>(),
                TimeProvider.System, TimeSpan.FromSeconds(5), requireNativeProof: true));
        services.AddKeyedScoped<Hexalith.EventStore.Client.Streams.IAuthoritativeEventStreamReader>(
            Governance.Policy.NativeAssociationPolicySource.ReaderKey, (provider, _) =>
                new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(
                    provider.GetRequiredService<ChatBotBoundOwnerStreamGateway>(), TimeProvider.System,
                    TimeSpan.FromSeconds(5), requireNativeProof: true));
        services.TryAddScoped<Governance.Policy.IAssociationPolicySource, Governance.Policy.NativeAssociationPolicySource>();
        services.TryAddScoped<Governance.Policy.AssociationPolicyResolver>();
        services.TryAddScoped<Governance.Policy.ReviewQueueDisclosurePolicy>();
        services.TryAddScoped<ReviewQueueAggregateReader>();
        services.TryAddSingleton<IConversationWriter, MetadataOnlyConversationWriter>();
        services.TryAddSingleton<IAssociationProjectionStore, InMemoryAssociationProjectionStore>();
        services.TryAddSingleton<Association.Scoring.ICorrectionLearnedSignalStore, Association.Scoring.InMemoryCorrectionLearnedSignalStore>();
        services.TryAddSingleton<IAiActionProposalInvalidationCoordinator, AiActionProposalInvalidationCoordinator>();
        services.TryAddSingleton<AssociationProjectionHandler>();
        services.TryAddSingleton<AiOutcomeProjectionHandler>();
        services.TryAddSingleton<TaskIntentProjectionHandler>();
        services.TryAddSingleton<ApprovalProjectionHandler>();
        services.TryAddSingleton<IMailboxMessageContentSource, UnavailableMailboxMessageContentSource>();
        services.TryAddSingleton<Governance.IntentDetection.ITaskIntentDetector, Governance.IntentDetection.TaskIntentDetector>();
        services.TryAddSingleton<IMemoriesCaseResolver, UnavailableMemoriesCaseResolver>();
        services.TryAddSingleton<IIngestionBindingWorkflowRuntime, UnavailableIngestionBindingWorkflowRuntime>();
        services.TryAddSingleton<IIngestionBindingCoordinator, DaprIngestionBindingCoordinator>();
        services.AddChatBotCorrectionPropagation();
        services.AddChatBotPeriodicEnforcement();

        return services
            .AddScoped<IAuthenticationStage, ClaimsAuthenticationStage>()
            .AddScoped<ITenantBindingStage, ClaimsTenantBindingStage>()
            .AddScoped<IServiceClientGrantResolver, ClaimsServiceClientGrantResolver>()
            .AddScoped<IServiceClientControlStateProvider, ProjectionBackedServiceClientControlStateProvider>()
            .AddScoped<IAiActorControlStateProvider, ProjectionBackedAiActorControlStateProvider>()
            .AddScoped<ICommandCapabilityControlStateProvider, ProjectionBackedCommandCapabilityControlStateProvider>()
            .AddScoped<IOutboundChannelControlStateProvider, ProjectionBackedOutboundChannelControlStateProvider>()
            .AddScoped<IServiceClientRateLimitProvider, ProjectionBackedServiceClientRateLimitProvider>()
            .AddScoped<IServiceClientCommandHistory, ProjectionBackedServiceClientCommandHistory>()
            .AddScoped<IAiActorRateLimitProvider, ProjectionBackedAiActorRateLimitProvider>()
            .AddScoped<IAiActorProposalHistory, ProjectionBackedAiActorProposalHistory>()
            .AddScoped<ICommandCapabilityRateLimitProvider, ProjectionBackedCommandCapabilityRateLimitProvider>()
            .AddScoped<ICommandCapabilityCommandHistory, ProjectionBackedCommandCapabilityCommandHistory>()
            .AddScoped<IOutboundChannelRateLimitProvider, ProjectionBackedOutboundChannelRateLimitProvider>()
            .AddScoped<IOutboundChannelSendHistory, ProjectionBackedOutboundChannelSendHistory>()
            .AddScoped<IServiceClientGrantValidator, ServiceClientGrantValidator>()
            .AddSingleton<IAssociationCorrectionDependencyReadiness, DefaultAssociationCorrectionDependencyReadiness>()
            .AddScoped<IAuthorizationStage, ParticipantAuthorizationStage>()
            .AddScoped<IRiskClassifier, DeterministicAiActionRiskClassifier>()
            .AddScoped<IApprovalGate, AiActionApprovalGate>()
            .AddScoped<IParticipantDirectory, UnavailableParticipantDirectory>()
            .AddScoped<IParticipantResolutionOrchestrator, ParticipantResolutionOrchestrator>()
            .AddScoped<IProjectDirectory, UnavailableProjectDirectory>()
            .AddScoped<IAssociationScoringOrchestrator, AssociationScoringOrchestrator>()
            .AddSingleton(static _ => BuildDaprClient())
            // Coarse idempotency records embed generated enums; their dedicated DAPR client persists EnumMember wire
            // values (integer tokens are still accepted, interpreted with the current generated numbering) while the
            // shared client keeps the DAPR web defaults.
            .AddKeyedSingleton(
                CoarseIdempotencyStateJson.DaprClientKey,
                static (_, _) => BuildDaprClient(CoarseIdempotencyStateJson.Options))
            .AddSingleton<IIdempotencyStore>(static services => new DaprCoarseIdempotencyStore(
                services.GetRequiredKeyedService<Dapr.Client.DaprClient>(CoarseIdempotencyStateJson.DaprClientKey),
                services.GetRequiredService<ISystemClock>(),
                services.GetRequiredService<IAuditHistoryReader>(),
                services.GetRequiredService<Hexalith.EventStore.Client.Gateway.IEventStoreGatewayClient>()))
            .AddSingleton<InMemoryAuditWriter>()
            // Story 9.1 (NFR49a): the WORM hash-chain store sits behind the post-commit audit seam via the
            // ChainedAuditWriter decorator (fail-open-then-reconcile). The in-process append-only store is the M0
            // test/dev default; the production swap is an immutable/WORM object store behind the same interface.
            .AddSingleton<InMemoryWormAuditStore>()
            .AddSingleton<IWormAuditStore>(static services => services.GetRequiredService<InMemoryWormAuditStore>())
            .AddSingleton<ChainedAuditWriter>(static services => new ChainedAuditWriter(
                services.GetRequiredService<InMemoryAuditWriter>(),
                services.GetRequiredService<IWormAuditStore>()))
            .AddSingleton<IAuditWriter>(static services => services.GetRequiredService<ChainedAuditWriter>())
            // The audit-history surface (Story 1.9) reads the inner writer's metadata-only envelopes directly.
            .AddSingleton<IAuditHistoryReader>(static services => services.GetRequiredService<InMemoryAuditWriter>())
            // Story 9.1 GDPR erasure (AC3): separate-KMS redaction-key store, encrypted-original store, projection
            // tombstone store, the nightly chain verifier's broken-chain alert coordinator, and the redaction service.
            .AddSingleton<IKmsRedactionKeyStore, InMemoryKmsRedactionKeyStore>()
            .AddSingleton<IEncryptedAuditOriginalStore, InMemoryEncryptedAuditOriginalStore>()
            .AddSingleton<IRedactionProjectionStore, InMemoryRedactionProjectionStore>()
            .AddSingleton<AuditChainVerificationCoordinator>()
            // Story 9.2 (NFR50a): audit completeness as a production observable. The reconstructor + measurer + budget
            // evaluator are stateless/pure (no DI needed); the measurer reads the WORM chain and the governed-operation
            // projection read-only, and the audit-then-deliver alert coordinator mirrors the AuditChainVerificationCoordinator
            // registration. Story 8.7b's periodic enforcement runtime calls MeasureAllTenantsAndAlertAsync and
            // publishes the measured sweep into IAuditCompletenessSource when the production flag is enabled.
            .AddSingleton<AuditCompletenessMeasurer>()
            .AddSingleton<AuditCompletenessAlertCoordinator>()
            // Story 9.4 (FR95a): the nightly replay-isolation probe coordinator, modeled directly on the 9.1 chain
            // verifier — pure verifier + fail-closed audit-then-deliver. Story 12.14 wired the trigger: the always-on
            // PeriodicEnforcementBackgroundService calls SweepAllProductionTenantsAsync once per cadence partition.
            // Its fresh zero-breach-over-non-zero-coverage result is published on the token-gated M2 endpoint and
            // asserted by release.yml's required topology-acceptance job before semantic-release.
            .AddSingleton<ReplayIsolationProbeCoordinator>()
            // Story 9.5 (FR55a/NFR9a/NFR59): the synthetic cross-tenant derived-store isolation probe coordinator,
            // modeled directly on the 9.4 replay probe — pure verifier + fail-closed audit-then-deliver. Story 12.14
            // wired the trigger: the always-on PeriodicEnforcementBackgroundService calls SweepAllTenantPairsAsync
            // once per cadence partition; release.yml asserts its fresh result and real pair coverage through the
            // token-gated /health/chatbot/periodic-enforcement/m2 endpoint.
            .AddSingleton<DerivedStoreIsolationProbeCoordinator>()
            // Story 9.11 (NFR56/A10): the continuity-drill coordinator, modeled directly on the 9.5 derived-store probe
            // — a pure evaluator (ContinuityDrillEvaluator) + fail-closed audit-then-deliver, no always-on
            // BackgroundService. Story 12.15's serialized Tier-3/release workflow calls RunAllScenariosAsync and
            // constructs the separate live runner. Product DI deliberately retains this inert default so the Server
            // never acquires AppHost/DCP fault authority; its throw maps to unmeasurable, never a fabricated met.
            .AddSingleton<IContinuityDrillScenarioRunner, DeferredContinuityDrillScenarioRunner>()
            .AddSingleton<ContinuityDrillCoordinator>()
            // Story 9.12 (NFR57/NFR49a): the projection-rebuild validation coordinator, modeled directly on the 9.11
            // continuity drill — a pure evaluator (ProjectionRebuildEquivalenceEvaluator) + fail-closed audit-then-deliver,
            // no always-on BackgroundService. Story 12.15's serialized Tier-3/release workflow calls RunAllAsync and
            // constructs the separate live rebuild driver. Product DI deliberately retains this inert default; its
            // throw maps to unmeasurable, never a fabricated equivalent.
            .AddSingleton<IProjectionRebuildDriver, DeferredProjectionRebuildDriver>()
            .AddSingleton<ProjectionRebuildValidationCoordinator>()
            // Story 9.13 (NFR58/NFR59/NFR41): the scoped-outage degradation validation coordinator, modeled directly on
            // the 9.12 projection-rebuild validation — a pure evaluator (ScopedOutageDegradationEvaluator) + fail-closed
            // audit-then-deliver, no always-on BackgroundService. Story 12.15's serialized Tier-3/release workflow calls
            // RunAllScenariosAsync and constructs the separate live driver. Product DI deliberately retains this inert
            // default; its throw maps to unmeasurable, never a fabricated contained.
            .AddSingleton<IScopedOutageInjectionDriver, DeferredScopedOutageInjectionDriver>()
            .AddSingleton<ScopedOutageDegradationValidationCoordinator>()
            .AddSingleton<AuditRedactionService>()
            .AddSingleton<InMemoryAuditReplayIntentQueue>()
            .AddSingleton<IAuditReplayIntentQueue>(static services => services.GetRequiredService<InMemoryAuditReplayIntentQueue>())
            .AddSingleton<InMemoryOperatorAlertSink>()
            .AddSingleton<IOperatorAlertSink>(static services => services.GetRequiredService<InMemoryOperatorAlertSink>())
            .AddSingleton<InMemoryNotificationSink>()
            .AddSingleton<INotificationSink>(static services => services.GetRequiredService<InMemoryNotificationSink>())
            .AddSingleton<InMemoryNotificationDeliveryHistoryStore>()
            .AddSingleton<INotificationDeliveryHistoryStore>(static services => services.GetRequiredService<InMemoryNotificationDeliveryHistoryStore>())
            .AddSingleton<InMemoryNotificationDigestStore>()
            .AddSingleton<INotificationDigestStore>(static services => services.GetRequiredService<InMemoryNotificationDigestStore>())
            .AddSingleton<IOperationStatusStore, InMemoryOperationStatusStore>()
            .AddSingleton<ISystemClock, SystemClock>()
            .AddSingleton<RetryFailureAlertEmitter>()
            .AddSingleton<EscalationEvaluationCoordinator>()
            .AddSingleton<NotificationThrottleCoordinator>()
            .AddSingleton<ReviewerBacklogAlertCoordinator>()
            .AddSingleton<ApprovalRubberStampRateCoordinator>()
            .AddSingleton<InMemoryUserFacingMessageTelemetry>()
            .AddSingleton<IUserFacingMessageTelemetry>(static services => services.GetRequiredService<InMemoryUserFacingMessageTelemetry>())
            // Story 8.2: the always-on operational metrics seam. The audit-projection-lag source defaults to the
            // fail-safe Unavailable feed (no fabricated lag) until a real per-tenant checkpoint source is swapped in.
            .AddSingleton<IAuditProjectionLagSource, UnavailableAuditProjectionLagSource>()
            // Story 9.2: the completeness gauge's read-only source. Defaults to the fail-safe Unavailable feed (no
            // fabricated fraction) until a periodic sweep publishes MeasureAllTenantsAsync results into it.
            .AddSingleton<IAuditCompletenessSource, UnavailableAuditCompletenessSource>()
            // Story 8.4: tenant-safe operational alert wiring. The retry-exhaustion source and authorization-failure
            // counter are in-process singletons (mirroring the audit-projection-lag source); the wiring coordinator
            // mirrors the ReviewerBacklogAlertCoordinator registration.
            .AddSingleton<IRetryExhaustionAlertSource, InMemoryRetryExhaustionAlertSource>()
            .AddSingleton<IAuthorizationFailureCounter, InMemoryAuthorizationFailureCounter>()
            .AddSingleton<OperationalAlertWiringCoordinator>()
            .AddSingleton<MailboxSourceActivationEvaluator>()
            .AddSingleton<MailboxSourceActivationCoordinator>()
            .AddSingleton(static _ => new MailboxAuthenticityEvaluator())
            .AddSingleton(static _ => new MailboxIntakeConsentEvaluator())
            .AddSingleton(static _ => new MailboxSourceDataClassContractEvaluator())
            .AddSingleton<IChatBotMetrics, ChatBotMetrics>()
            .AddScoped<IUserFacingRedactionStage, CoarseUserFacingRedactionStage>()
            .AddScoped<IChatBotProblemDetailsFactory, ChatBotProblemDetailsFactory>()
            .AddScoped<ILifecycleTransitionGuard, CommandSubmissionLifecycleTransitionGuard>()
            .AddSingleton<ISpineCommandAllowlist, ChatBotSpineCommandAllowlist>()
            .AddSingleton<IChatBotAdmissionMarker, DataProtectionChatBotAdmissionMarker>()
            .AddScoped<ICommandDispatcher, AcceptedCommandDispatcher>()
            .AddScoped<ChatBotCommandAdmissionPipeline>()
            .AddEventStoreDomainAdmissionStage<ChatBotDomainServiceAdmissionStage>()
            .AddScoped(static services => new CommandGateway(
                services.GetRequiredService<ChatBotCommandAdmissionPipeline>(),
                services.GetRequiredService<IIdempotencyStore>(),
                services.GetRequiredService<IAuditWriter>(),
                services.GetRequiredService<IAuditReplayIntentQueue>(),
                services.GetRequiredService<IOperatorAlertSink>(),
                services.GetRequiredService<IOperationStatusStore>(),
                services.GetRequiredService<ISystemClock>(),
                services.GetRequiredService<ICommandDispatcher>(),
                services.GetRequiredService<IChatBotProblemDetailsFactory>()));
    }

    public static IServiceCollection AddChatBotCorrectionPropagation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<ICorrectionPropagationCommandWriter, EventStoreCorrectionPropagationCommandWriter>();
        services.TryAddSingleton<ICorrectionPropagationActivityCatalog, CorrectionPropagationActivityCatalog>();
        services.TryAddSingleton<ICorrectionPropagationDeadLetterStore, InMemoryCorrectionPropagationDeadLetterStore>();
        services.TryAddSingleton<ICorrectionPropagationActiveTracker, InMemoryCorrectionPropagationActiveTracker>();
        services.TryAddSingleton<ICorrectionPropagationWorkflowRuntime, UnavailableCorrectionPropagationWorkflowRuntime>();
        services.TryAddSingleton<ICorrectionPropagationWorkflowStatusSink, OperationStatusWorkflowStatusSink>();
        services.TryAddSingleton<ICorrectionPropagationCoordinator, DaprCorrectionPropagationCoordinator>();
        services.TryAddSingleton<CorrectionPropagationSloMonitor>();
        services.TryAddSingleton<ICorrectedContextReadinessPolicy, ProjectionCorrectedContextReadinessPolicy>();
        services.AddSingleton<ICorrectionPropagationStoreActivity>(static services =>
            new MetadataOnlyCorrectionPropagationStoreActivity(Association.CorrectionPropagationStoreKeys.AssociationRouting, services.GetRequiredService<ISystemClock>()));
        services.AddSingleton<ICorrectionPropagationStoreActivity>(static services =>
            new MetadataOnlyCorrectionPropagationStoreActivity(Association.CorrectionPropagationStoreKeys.EvidenceSnapshot, services.GetRequiredService<ISystemClock>()));
        services.AddSingleton<ICorrectionPropagationStoreActivity>(static services =>
            new MetadataOnlyCorrectionPropagationStoreActivity(Association.CorrectionPropagationStoreKeys.OperationStatus, services.GetRequiredService<ISystemClock>()));
        services.AddSingleton<ICorrectionPropagationStoreActivity>(static services =>
            new MetadataOnlyCorrectionPropagationStoreActivity(Association.CorrectionPropagationStoreKeys.AiContextReadiness, services.GetRequiredService<ISystemClock>()));

        // Story 9.6 (AC1/AC2): wire the vector-reindex M2 derived-store activity in alongside the four metadata-only M0
        // activities, so correction propagation reaches the derived stores. IDerivedStore is already registered
        // (Story 9.5); the version-guard ledger and the in-memory ReindexVectors reindexer plug in behind their seams.
        // The live Hexalith.Memories Redis-Vector/FalkorDB reindex binding is the additive deferred-M2 swap.
        services.TryAddSingleton<IVectorReindexLedger, InMemoryVectorReindexLedger>();
        services.TryAddSingleton<IVectorReindexer, InMemoryVectorReindexer>();
        services.AddSingleton<ICorrectionPropagationStoreActivity>(static services =>
            new VectorReindexCorrectionPropagationStoreActivity(services.GetRequiredService<IVectorReindexer>()));

        return services;
    }

    public static IServiceCollection AddChatBotCorrectionPropagationWorkflow(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ReviewRetryScheduler>();

        services.RemoveAll<ICorrectionPropagationWorkflowRuntime>();
        services.RemoveAll<IIngestionBindingWorkflowRuntime>();
        services.AddSingleton<ICorrectionPropagationWorkflowRuntime, DaprCorrectionPropagationWorkflowRuntime>();
        services.AddSingleton<IIngestionBindingWorkflowRuntime, DaprIngestionBindingWorkflowRuntime>();
        services.AddDaprWorkflow(static options =>
        {
            options.RegisterWorkflow<CorrectionPropagationWorkflow>();
            options.RegisterWorkflow<IngestionBindingWorkflow>();
            options.RegisterWorkflow<ReviewedIngestionBindingWorkflow>();
            options.RegisterWorkflow<ReviewRetryWorkflow>();
            options.RegisterActivity<RejoinReviewOperationActivity>();
            options.RegisterActivity<CorrectionPropagationScopeActivity>();
            options.RegisterActivity<CorrectionPropagationResolveCaseActivity>();
            options.RegisterActivity<CorrectionPropagationRetryStatusActivity>();
            options.RegisterActivity<CorrectionPropagationClockActivity>();
            options.RegisterActivity<CorrectionPropagationStartActivity>();
            options.RegisterActivity<CorrectionPropagationRunStoreActivity>();
            options.RegisterActivity<CorrectionPropagationCompleteActivity>();
            options.RegisterActivity<CorrectionPropagationDelayActivity>();
            options.RegisterActivity<CorrectionPropagationDeadLetterActivity>();
            options.RegisterActivity<IngestionBindingResolveActivity>();
            options.RegisterActivity<IngestionBindingStartSourceActivity>();
            options.RegisterActivity<IngestionBindingGetStatusActivity>();
            options.RegisterActivity<IngestionBindingFinalizeActivity>();
            options.RegisterActivity<IngestionReviewActivity>();
        });

        return services;
    }

    /// <summary>
    /// Production swap (gated on a DAPR sidecar being present): project chatbot read models into the DAPR
    /// <c>chatbot-statestore</c> (Redis) instead of the in-memory M0 defaults, so operation and association
    /// propagation views survive across the topology and are inspectable end-to-end.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddChatBotDaprStateStores(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.RemoveAll<IGovernedOperationProjectionStore>();
        services.RemoveAll<IGovernedControlStateProjectionStore>();
        services.RemoveAll<IAssociationProjectionStore>();
        services.RemoveAll<Association.Scoring.ICorrectionLearnedSignalStore>();
        services.RemoveAll<IProjectConversationProjectionStore>();
        services.RemoveAll<IOperationStatusStore>();
        services.RemoveAll<IAiExecutionWorkStore>();
        services.RemoveAll<ICorrectionPropagationDeadLetterStore>();
        return services
            .AddSingleton<ReviewQueueStore>()
            .AddSingleton<IWorkflowReviewCommandWriter, WorkflowReviewCommandWriter>()
            .AddSingleton<IReadModelStore, DaprReadModelStore>()
            .AddSingleton<IGovernedOperationProjectionStore, ReadModelGovernedOperationViewStore>()
            .AddSingleton<IGovernedControlStateProjectionStore, ReadModelGovernedControlStateProjectionStore>()
            .AddSingleton<IAssociationProjectionStore, ReadModelAssociationProjectionStore>()
            .AddSingleton<Association.Scoring.ICorrectionLearnedSignalStore, Association.Scoring.ReadModelCorrectionLearnedSignalStore>()
            .AddSingleton<IProjectConversationProjectionStore, ReadModelProjectConversationProjectionStore>()
            .AddSingleton<IAiExecutionWorkStore, ReadModelAiExecutionWorkStore>()
            .AddSingleton<IOperationStatusStore, ReadModelOperationStatusStore>()
            .AddSingleton<ICorrectionPropagationDeadLetterStore, ReadModelCorrectionPropagationDeadLetterStore>();
    }

    /// <summary>Enables the restart-recovering persisted AI execution loop for a production host.</summary>
    public static IServiceCollection AddChatBotAiExecutionCoordinatorHostedService(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IHostedService>(static provider => provider.GetRequiredService<AiExecutionCoordinator>());
        return services;
    }
}
