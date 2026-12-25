using System.Text.Json;

using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Acceptance;
using Hexalith.ChatBot.Server.Adapters.Folders;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Correlation;
using Hexalith.ChatBot.Server.Lifecycle.Attachments;
using Hexalith.ChatBot.Server.Lifecycle.AiExecution;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Operations.PeriodicEnforcement;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Routing;
using Hexalith.ChatBot.Server.Projections.DerivedStores;
using Hexalith.EventStore.Client.Registration;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.DomainService;

using Microsoft.AspNetCore.DataProtection;

using OpenTelemetry.Metrics;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

_ = builder.AddEventStoreDomainService(typeof(GovernedOperationAggregate).Assembly);
_ = builder.Services.AddChatBotApplicationBoundaryPolicy();
_ = builder.Services.AddSingleton(new LegacyProjectionCatalogRegistration(ChatBotCatalogDeclarations.LegacyProjections));
_ = builder.Services.AddEventStoreDevelopmentDomainCatalog(builder.Configuration, typeof(ChatBotCatalogDeclarations).Assembly);

// Resolve the identity EventStore negotiates named projections against. The SDK derives an unconfigured AppId
// from DAPR_APP_ID, falling back to the .NET application name ("Hexalith.ChatBot.Server"), which is never the DAPR
// app id EventStore registers and invokes this service under - so the SDK answers 400 UnsupportedCapability on
// every operational-index refresh. Post-cutover that is not a lost optimisation: the projection checkpoint can then
// only advance through the named fenced completion, so it never advances and the poller re-delivers forever.
//
// Precedence matters: an unconditional override would silently kill both EventStore:DomainService binding and
// DAPR_APP_ID, so any per-environment prefix, canary or multi-instance deployment would reintroduce the very
// mismatch this exists to prevent. Explicit configuration wins, then the DAPR-supplied app id, and the pinned
// constant is the fallback for hosts that supply NO value at all.
//
// A supplied-but-malformed value is NOT silently replaced by the constant: it fails ValidateOnStart and the host
// does not boot. That is deliberate. A shape-valid but wrong identity is refused verbatim by EventStore and stalls
// the projection checkpoint forever with nothing logged as an error, so a loud crash-loop is strictly easier to
// diagnose than the outage the alternative produces.
IConfiguration projectionIdentityConfiguration = builder.Configuration;
_ = builder.Services
    .AddOptions<DomainProjectionIdentityOptions>()
    .PostConfigure(options =>
    {
        options.AppId = ChatBotDomainServiceIdentity.ResolveAppId(
            projectionIdentityConfiguration[$"{ChatBotDomainServiceIdentity.ConfigurationSection}:AppId"],
            projectionIdentityConfiguration["EventStore:DomainService:AppId"],
            projectionIdentityConfiguration["DAPR_APP_ID"]);
        options.ServiceVersion = ChatBotDomainServiceIdentity.ResolveServiceVersion(
            projectionIdentityConfiguration[$"{ChatBotDomainServiceIdentity.ConfigurationSection}:ServiceVersion"],
            projectionIdentityConfiguration["EventStore:DomainService:ServiceVersion"]);

        // The gate below validates SHAPE; EventStore compares the VALUE ordinally. Nothing else recorded which
        // identity this host actually resolved, so a well-formed but WRONG value was invisible from the outside --
        // which is how the original capability refusal went unnoticed. Metadata only, emitted once.
        Console.Out.WriteLine(
            $"chatbot.projection-identity appId={options.AppId} serviceVersion={options.ServiceVersion} "
            + $"pinnedAppId={ChatBotDomainServiceIdentity.AppId}");
    })
    .Validate(
        static options => ChatBotDomainServiceIdentity.IsUsableIdentityComponent(options.AppId)
            && ChatBotDomainServiceIdentity.IsUsableIdentityComponent(options.ServiceVersion),
        "The ChatBot projection identity requires an AppId and ServiceVersion that are safe stable identifiers; "
        + "EventStore compares them verbatim and refuses the whole named-projection capability on any mismatch.")
    .ValidateOnStart();
_ = builder.Services.AddChatBotCommandGateway(builder.Configuration);
if ((builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")) &&
    string.Equals(builder.Configuration[PolicyRefusalQualificationObservation.EnabledConfigurationKey], "true", StringComparison.OrdinalIgnoreCase))
{
    _ = builder.Services.AddSingleton<PolicyRefusalQualificationObservation>();
}

_ = builder.Services.AddScoped<ChatBotDomainServiceAdmissionStage>();
_ = builder.Services.AddEventStoreDomainServiceTerminalRefusal<ChatBotDomainServiceAdmissionStage>(
    "chatbot", nameof(Hexalith.ChatBot.Contracts.Commands.ExecuteAdminQueueOperation),
    static (stage, context, token) => stage.RefuseUnsupportedAsync(context, token),
    static profile => profile.Add<ChatBotDomainServiceAdmissionRejected>(
        typeof(ChatBotDomainServiceAdmissionRejected).FullName!, "json", 1024,
        static (value, stream, token) => JsonSerializer.SerializeAsync(stream, value, cancellationToken: token)));
_ = builder.Services.AddChatBotNativeFolders(builder.Configuration, builder.Environment);
_ = builder.Services.AddChatBotMemoriesDerivedStores(builder.Configuration, builder.Environment);
_ = builder.Services.AddStory132AcceptanceFixture(builder.Configuration, builder.Environment);
_ = builder.Services.AddChatBotAiExecutionCoordinatorHostedService();
_ = builder.AddEventStoreDomainTelemetry("chatbot");
_ = builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter(ChatBotMetrics.MeterName, ChatBotMessageCatalog.FallbackMeterName));
_ = builder.Services
    .AddOptions<CorrectionPropagationWorkflowOptions>()
    .Bind(builder.Configuration.GetSection(CorrectionPropagationWorkflowOptions.SectionName))
    .Validate(
        static options =>
        {
            try
            {
                _ = options.ValidateAndResolveProfile();
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        },
        "ChatBot:Workflow requires an isolated workflow state store (never 'statestore' or 'chatbot-statestore') "
        + "and retry settings equal to or strictly tighter than Retry Profile v1.")
    .ValidateOnStart();

bool useDaprWorkflowRuntime = string.Equals(
    builder.Configuration["ChatBot:UseDaprWorkflowRuntime"],
    "true",
    StringComparison.OrdinalIgnoreCase);

IHealthChecksBuilder healthChecks = builder.Services
    .AddHealthChecks()
    .AddEventStoreDomainStateStoreHealthCheck(
        "chatbot",
        stateStoreName: ChatBotReadModelStoreNames.StateStoreName,
        tags: ["ready", "chatbot"]);

if (useDaprWorkflowRuntime)
{
    CorrectionPropagationWorkflowOptions workflowOptions = new();
    builder.Configuration.GetSection(CorrectionPropagationWorkflowOptions.SectionName).Bind(workflowOptions);
    _ = workflowOptions.ValidateAndResolveProfile();
    _ = healthChecks
        .AddEventStoreDomainStateStoreHealthCheck(
            "chatbot-workflow",
            stateStoreName: workflowOptions.StateStoreName.Trim(),
            probeKey: "workflow-health-probe",
            tags: ["ready", "chatbot", "workflows"])
        .AddCheck<CorrectionPropagationWorkflowHealthCheck>(
            CorrectionPropagationWorkflowHealthCheck.CheckName,
            tags: ["ready", "chatbot", "workflows"]);
}
ConfigureChatBotDataProtection(builder);
_ = builder.Services.AddEventStoreQueryCursorCodec("Hexalith.ChatBot.QueryCursor.v1");
_ = builder.Services.Configure<PeriodicEnforcementOptions>(builder.Configuration.GetSection("ChatBot:PeriodicEnforcement"));

bool jwtAuthentication = ChatBotJwtAuthentication.IsConfigured(builder.Configuration);
_ = builder.Services.AddChatBotJwtAuthentication(builder.Configuration);
_ = builder.Services.AddChatBotM2ReleaseGateAuthentication(builder.Configuration);

if (useDaprWorkflowRuntime)
{
    _ = builder.Services.AddChatBotCorrectionPropagationWorkflow();
}

// Both spellings enable the hosted runtime. The top-level key is what the Aspire topology sets; the nested key is the
// one an operator naturally reaches for, since every other periodic-enforcement setting lives under that section and
// binds to the identically-named option. Honouring only the top-level key made the nested spelling a silent no-op:
// IOptions reported UsePeriodicEnforcementRuntime = true while the hosted service was never registered, so nothing ran
// and — because the health check lives inside that loop — nothing reported that nothing ran.
if (string.Equals(builder.Configuration["ChatBot:UsePeriodicEnforcementRuntime"], "true", StringComparison.OrdinalIgnoreCase) ||
    string.Equals(builder.Configuration["ChatBot:PeriodicEnforcement:UsePeriodicEnforcementRuntime"], "true", StringComparison.OrdinalIgnoreCase))
{
    _ = builder.Services.Configure<PeriodicEnforcementOptions>(
        options => options.UsePeriodicEnforcementRuntime = true);
    _ = builder.Services.AddChatBotPeriodicEnforcementHostedService();
}

bool useDaprStateStores = string.Equals(
    builder.Configuration["ChatBot:UseDaprStateStores"],
    "true",
    StringComparison.OrdinalIgnoreCase);
AiExecutionStoreConfiguration.RequireDurableStore(builder.Environment.IsProduction(), useDaprStateStores);

if (useDaprStateStores)
{
    _ = builder.Services.AddChatBotDaprStateStores();
}

// Story 10.6b transport: ChatBot-owned SignalR hub. When enabled, server-verified AI response progress changes are
// broadcast to subscribed UI clients (which re-query the typed read state) over the colocated ChatBot hub. Off by
// default (no-op publisher, no hub mapped); the host (Aspire topology / deployment) sets
// ChatBot:ProjectionChangeNotifications:Enabled=true.
bool projectionChangeNotificationsEnabled = string.Equals(
    builder.Configuration["ChatBot:ProjectionChangeNotifications:Enabled"],
    "true",
    StringComparison.OrdinalIgnoreCase);
if (projectionChangeNotificationsEnabled)
{
    _ = builder.Services.AddChatBotProjectionChangeNotifications();
}

WebApplication app = builder.Build();

if (jwtAuthentication)
{
    _ = app.UseAuthentication();
}

_ = app.UseChatBotCorrelation();
if (app.Services.GetService<EventStoreDomainEventProcessor>() is null)
{
    _ = app.UseCloudEvents();
}

// Let the existing compatibility routes own shared subscription discovery. If a dedicated SDK consumer
// is enrolled, the SDK reuses discovery but installs its own trusted CloudEvent forwarding and callback.
_ = app.MapChatBotProjectionSubscriptionCompatibilityEndpoints();
_ = app.UseEventStoreDomainService();
_ = app.MapChatBotCompatibilityEndpoints();
_ = app.MapAiExecutionRecoveryEndpoints();

if (projectionChangeNotificationsEnabled)
{
    _ = app.MapHub<ChatBotProjectConversationHub>(ChatBotProjectConversationHub.HubPath,
        options => options.CloseOnAuthenticationExpiration = true)
        .RequireAuthorization(ChatBotApplicationBoundaryPolicy.Name);
}

app.Run();

static void ConfigureChatBotDataProtection(WebApplicationBuilder builder)
{
    IDataProtectionBuilder dataProtection = builder.Services.AddDataProtection().SetApplicationName("Hexalith.ChatBot");
    string? keyRingPath = builder.Configuration["ChatBot:DataProtection:KeyRingPath"];
    if (!string.IsNullOrWhiteSpace(keyRingPath))
    {
        _ = dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
        return;
    }

    bool singleReplicaOnly = string.Equals(
        builder.Configuration["ChatBot:DataProtection:SingleReplicaOnly"],
        "true",
        StringComparison.OrdinalIgnoreCase);
    if (builder.Environment.IsProduction() && !singleReplicaOnly)
    {
        throw new InvalidOperationException(
            "Production ChatBot deployments must configure ChatBot:DataProtection:KeyRingPath or explicitly set "
            + "ChatBot:DataProtection:SingleReplicaOnly=true. The admission marker and query cursor key ring "
            + "cannot be ephemeral for multi-replica or restart-surviving topology claims.");
    }
}

public partial class Program
{
    internal static readonly JsonSerializerOptions QueryJsonOptions = new(JsonSerializerDefaults.Web);
}
