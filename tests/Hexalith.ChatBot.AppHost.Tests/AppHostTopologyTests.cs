using System.Text.Json;

using Shouldly;

namespace Hexalith.ChatBot.AppHost.Tests;

public static class AppHostTopologyTests
{
    [Fact]
    public static void AppHostShouldFailFastWhenDaprAccessControlIsMissing()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));

        source.ShouldContain("ResolveDaprConfigPath");
        source.ShouldContain("throw new FileNotFoundException");
        source.ShouldContain("accesscontrol.local.yaml");
    }

    [Fact]
    public static void LocalAppHostShimShouldOwnOnlyTopologySpecificDaprWiring()
    {
        string appHost = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string module = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Aspire", "ChatBotAspireModule.cs"));

        appHost.ShouldContain("local-development umbrella");
        string appHostProject = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "Hexalith.ChatBot.AppHost",
            "Hexalith.ChatBot.AppHost.csproj"));
        appHostProject.ShouldContain("<IsPublishable>false</IsPublishable>");
        appHostProject.ShouldNotContain("<IsPublishable>true</IsPublishable>");
        module.ShouldContain("AppId = \"chatbot\"");
        module.ShouldContain("ActorStateStoreComponentName = \"statestore\"");
        module.ShouldContain("StateStoreComponentName = \"chatbot-statestore\"");
        module.ShouldContain("WorkflowStateStoreComponentName = \"chatbot-workflow-statestore\"");
        module.ShouldContain("PubSubComponentName = \"chatbot-pubsub\"");
        module.ShouldContain("PubSubTopicName = \"chatbot.events\"");
        module.ShouldContain("DeadLetterTopicName = \"deadletter.chatbot.events\"");
        module.ShouldContain("ChatBotUiAppId = \"chatbot-ui\"");
        module.ShouldContain("LocalWorkloadJwtIssuer = \"hexalith-chatbot-local-workload\"");
        module.ShouldContain("WithLocalWorkloadJwtBearer");
    }

    [Fact]
    public static void LocalAppHostShimShouldDeclareDedicatedDaprComponentConfiguration()
    {
        string module = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Aspire", "ChatBotAspireModule.cs"));

        module.ShouldContain("configuration[\"Dapr:RedisHost\"] ?? DefaultRedisHost");
        module.ShouldContain("Dapr:RedisHost must be a host:port endpoint without credentials or a path.");
        module.ShouldContain("configuration[\"Dapr:SpineAppIdSuffix\"]");
        module.ShouldContain("EventStore__Publisher__PubSubName");
        module.ShouldContain("Authentication__DaprInternal__AllowedCallers__0");
        module.ShouldContain("return new HexalithChatBotResources(actorStateStore, stateStore, workflowStateStore, pubSub, eventStore, tenants, chatBot)");
    }

    [Fact]
    public static void TierThreeEvidenceShouldRequireCanonicalComponentsSidecarsHealthAndEndpoints()
    {
        string evidenceTest = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "tests",
            "Hexalith.ChatBot.IntegrationTests",
            "TrivialGovernedCommandAspireE2eTests.cs"));

        evidenceTest.ShouldContain("RequiredDaprComponentResources");
        evidenceTest.ShouldContain("\"statestore\"");
        evidenceTest.ShouldContain("\"chatbot-statestore\"");
        evidenceTest.ShouldContain("\"chatbot-workflow-statestore\"");
        evidenceTest.ShouldContain("\"chatbot-pubsub\"");
        evidenceTest.ShouldContain("RequiredDaprSidecarResources");
        evidenceTest.ShouldContain("ValidateCanonicalDaprResourceModel(builder)");
        evidenceTest.ShouldContain("WaitForResourceHealthyWithinBudgetAsync");
        evidenceTest.ShouldContain("endpoints.ShouldNotBeEmpty");
        evidenceTest.ShouldContain("ASPIRE_DAPR_TOPOLOGY_EVIDENCE");
    }

    [Fact]
    public static void MemoriesOwnerTopologyShouldPreserveOneConfiguredSidecarAndSecretServiceAuthentication()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        source.ShouldContain("AddHexalithMemoriesSearchIndexServer(");
        source.ShouldContain("daprPlacementHostAddress: builder.Configuration[\"Dapr:PlacementHostAddress\"]");
        source.ShouldContain("daprSchedulerHostAddress: builder.Configuration[\"Dapr:SchedulerHostAddress\"]");
        source.ShouldNotContain("Authentication__DaprInternal__AllowedCallers__1");
        source.ShouldContain("\"memories-api-token\"");
        source.ShouldContain("ChatBot__Memories__ApiToken\", builder.AddParameter(\"memories-api-token\", () => memoriesApiToken, publishValueAsDefault: false, secret: true)");
        source.ShouldContain("WithPlatformOwnerService(\"ChatBot:Memories\", memoriesHttp, security, memoriesOwner)");
        source.ShouldContain("WithLocalWorkloadJwtBearer(");
        source.ShouldContain("Authentication__WorkloadIssuer__Workload\", \"memories\"");
        source.ShouldContain("_ = memories.Server.WithGeneratedEventStoreAppChannelToken();");
        string platform = File.ReadAllText(Path.Combine(RepositoryRoot(), "references", "Hexalith.Platform", "src", "Hexalith.Platform.Composition", "PlatformOwnerServices.cs"));
        platform.ShouldContain("publishValueAsDefault: false, secret: true");
        platform.ShouldContain("__OwnerAuthentication__ClientSecret\", binding.SecretParameter");
        source.ShouldNotContain("Memories:Testing:UseInMemoryCommandStore");
    }

    /// <summary>
    /// Binding Memories <c>APP_API_TOKEN</c> must not collapse the public isolation probe to 401. The probe
    /// presents that token so JWT tenant authorization can still fail closed with Forbidden.
    /// </summary>
    [Fact]
    public static void MemoriesIsolationProbeShouldPresentTheAppChannelTokenBeforeForbidden()
    {
        string probe = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "tests",
            "Hexalith.ChatBot.IntegrationTests",
            "TrivialGovernedCommandAspireE2eTests.cs"));
        probe.ShouldContain("ResolveMemoriesAppChannelTokenAsync");
        probe.ShouldContain("dapr-api-token");
        probe.ShouldContain("forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden)");
        probe.ShouldNotContain("Hexalith:Dapr:ApplicationTokenOverride");
        probe.ShouldNotContain("Hexalith__Dapr__ApplicationTokenOverride");
        probe.IndexOf("dapr-api-token", StringComparison.Ordinal)
            .ShouldBeLessThan(probe.IndexOf("forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden)", StringComparison.Ordinal));
    }

    /// <summary>
    /// The association subscription and SDK <c>/process</c>/<c>/query</c> routes verify the sidecar's
    /// <c>dapr-api-token</c> against the app's <c>APP_API_TOKEN</c>. The topology must give both the same token
    /// after the sidecar exists.
    /// </summary>
    [Fact]
    public static void AppHostShouldShareAGeneratedAppChannelTokenBetweenTheChatBotAndItsSidecar()
    {
        string appHost = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        string endpoint = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "Hexalith.ChatBot.Server",
            "Projections",
            "AssociationProjectionEndpoints.cs"));

        endpoint.ShouldContain("configuration[\"APP_API_TOKEN\"]");
        endpoint.ShouldContain("Headers[\"dapr-api-token\"]");
        const string SidecarAnchor = "builder.AddHexalithChatBot(";
        appHost.ShouldContain(SidecarAnchor);
        const string Wiring = "_ = chatBot.WithGeneratedEventStoreAppChannelToken();";
        const string RunMode = "if (builder.ExecutionContext.IsRunMode)\n{";
        int runModeIndex = appHost.IndexOf(RunMode, StringComparison.Ordinal);
        int wiringIndex = appHost.IndexOf(Wiring, StringComparison.Ordinal);
        int blockEnd = runModeIndex < 0 ? -1 : appHost.IndexOf("\n}", runModeIndex, StringComparison.Ordinal);
        runModeIndex.ShouldBeGreaterThanOrEqualTo(0);
        wiringIndex.ShouldBeGreaterThan(runModeIndex);
        blockEnd.ShouldBeGreaterThan(wiringIndex);
        wiringIndex.ShouldBeGreaterThan(appHost.IndexOf(SidecarAnchor, StringComparison.Ordinal));
    }

    [Fact]
    public static void AppHostShouldInitializeSecurityThroughEventStoreAspireHelpers()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string csproj = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Hexalith.ChatBot.AppHost.csproj"));
        string realm = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "KeycloakRealms", "hexalith-realm.json"));

        csproj.ShouldContain("Hexalith.EventStore.Aspire.csproj");
        csproj.ShouldContain("IsAspireProjectResource=\"false\"");
        source.ShouldContain("AddHexalithEventStoreSecurity");
        source.ShouldContain("PrepareKeycloakRealmImport");
        source.ShouldContain("ChatBotServiceGrants:ExpiresAtUtc");
        source.ShouldContain("Service-client grants expire too soon");
        source.ShouldContain("WithJwtBearerSecurity(security");
        source.ShouldContain("WithEventStoreClientCredentials(");
        source.ShouldNotContain("builder.AddKeycloak");
        source.ShouldNotContain("static void ConfigureJwt");
        source.ShouldContain("\"hexalith-chatbot\"");
        source.ShouldContain("\"hexalith-eventstore\"");
        source.ShouldContain("\"hexalith-tenants\"");
        source.ShouldContain("Authentication__BoundCommand__AllowedDomains__tenants");
        realm.ShouldContain("\"clientId\": \"hexalith-chatbot\"");
        realm.ShouldContain("\"clientId\": \"hexalith-eventstore\"");
        realm.ShouldContain("\"clientId\": \"hexalith-tenants\"");
    }

    /// <summary>
    /// The imported realm must allow the browser's standard OIDC profile request before login can begin.
    /// </summary>
    [Fact]
    public static void BrowserClientShouldAllowStandardProfileScopeWithUserClaims()
    {
        using JsonDocument realm = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "KeycloakRealms", "hexalith-realm.json")));
        JsonElement browserClient = realm.RootElement.GetProperty("clients").EnumerateArray()
            .Single(client => client.GetProperty("clientId").GetString() == "hexalith-chatbot");
        string?[] allowedScopes = new[] { "defaultClientScopes", "optionalClientScopes" }
            .SelectMany(name => browserClient.TryGetProperty(name, out JsonElement scopes)
                ? scopes.EnumerateArray().Select(scope => scope.GetString())
                : [])
            .ToArray();
        allowedScopes.ShouldContain("profile");

        JsonElement profile = realm.RootElement.GetProperty("clientScopes").EnumerateArray()
            .Single(scope => scope.GetProperty("name").GetString() == "profile");
        profile.GetProperty("protocol").GetString().ShouldBe("openid-connect");
        JsonElement usernameMapper = profile.GetProperty("protocolMappers").EnumerateArray()
            .Single(mapper => mapper.GetProperty("config").TryGetProperty("claim.name", out JsonElement claim)
                && claim.GetString() == "preferred_username");
        usernameMapper.GetProperty("protocol").GetString().ShouldBe("openid-connect");
        usernameMapper.GetProperty("protocolMapper").GetString().ShouldBe("oidc-usermodel-attribute-mapper");
        JsonElement mapperConfig = usernameMapper.GetProperty("config");
        mapperConfig.GetProperty("user.attribute").GetString().ShouldBe("username");
        mapperConfig.GetProperty("id.token.claim").GetString().ShouldBe("true");
        mapperConfig.GetProperty("access.token.claim").GetString().ShouldBe("true");
    }

    /// <summary>
    /// The service-grant expiry rendering is verified BEHAVIORALLY, not by source text: this project has no
    /// ProjectReference and cannot run the AppHost. <c>RecoveryValidationTopologyContractTests
    /// .RenderedRealmServiceClientGrantExpiriesAreCanonicalFutureUtcButClaimsAloneCannotAuthorize</c> in the
    /// integration suite renders every grant expiry and verifies its canonical future UTC form while preserving
    /// the resolver's requirement for authoritative dependencies. That is what the previous source-text
    /// guard here could not do — the <c>+00:00</c> rendering bug shipped past a green suite because every resolver
    /// test hand-writes <c>...Z</c> literals and this guard only matched a source expression.
    /// </summary>
    /// <remarks>
    /// What remains asserted here is the AppHost-side policy shape that the consumer test cannot see: the grant
    /// count is derived from the realm rather than hand-maintained, the persistent-container caveat is surfaced,
    /// and the non-production seed-credential policy is recorded next to the gate it justifies.
    /// </remarks>
    [Fact]
    public static void AppHostShouldDeriveServiceGrantPolicyFromTheRealmAndWarnOnReusedKeycloak()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));

        // The expected placeholder count comes from the realm's own grant-expiry mappers, and a mapper that lost its
        // placeholder fails naming the client rather than reporting a count mismatch.
        source.ShouldContain("CountRealmServiceGrantExpiryMappers(realm, grantExpiryMapperName, expiryPlaceholder)");
        source.ShouldNotContain("const int expectedServiceGrantCount");
        source.ShouldContain("Realm client '{clientId}' declares a '{mapperName}' protocol mapper");

        // A reused Keycloak container never re-imports the realm, so the pre-expiry gate can pass against a value
        // Keycloak never received. That must be surfaced, with the documented remedy.
        source.ShouldContain("HexalithEventStoreSecurityOptions.DefaultPersistentConfigurationKey");
        source.ShouldContain("docker rm -f");

        // The recorded local-development seed-credential policy lives next to the gate that enforces it.
        source.ShouldContain("NON-PRODUCTION SEED-CREDENTIAL POLICY");
    }

    [Fact]
    public static void DaprAccessControlShouldBeDenyByDefault()
    {
        string policy = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "DaprComponents", "accesscontrol.yaml"));

        policy.ShouldContain("defaultAction: deny");
        policy.ShouldNotContain("defaultAction: allow");
        policy.ShouldContain("appId: eventstore");
        policy.ShouldContain("appId: chatbot");
        policy.ShouldNotContain("appId: chatbot-ui");
    }

    [Fact]
    public static void AppHostShouldEnableHostedCorrectionPropagationWorkflowRuntime()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));

        source.ShouldContain("ChatBot__UseDaprWorkflowRuntime");
        source.ShouldContain("ChatBot__Workflow__StateStoreName");
        source.ShouldContain("WorkflowStateStoreComponentName");
    }

    [Fact]
    public static void AppHostShouldComposeMemoriesOwnedInfrastructureAndPassOnlyServiceEndpointsToChatBot()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string project = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "Hexalith.ChatBot.AppHost",
            "Hexalith.ChatBot.AppHost.csproj"));

        project.ShouldContain("Hexalith.Memories.Aspire.csproj");
        project.ShouldContain("Hexalith.Memories.Server.csproj");
        source.ShouldContain("AddHexalithMemoriesSearchIndexServer");
        source.ShouldContain("AddDaprComponent(\"pubsub\", \"pubsub.redis\")");
        source.ShouldContain("ChatBotAspireModule.ResolveRedisHost");
        source.ShouldContain("secretstore.memories.yaml");
        source.ShouldContain("llm.memories.yaml");
        source.ShouldContain("WithReference(memories.Server)");
        source.ShouldContain("WaitFor(memories.Server)");
        source.ShouldContain("ChatBot__Memories__UseLiveBacking");
        source.ShouldContain("ChatBot__Memories__Endpoint");
        source.ShouldContain("ChatBot__Projects__Endpoint");
        source.ShouldContain("ChatBot__Projects__ApiToken");
        source.ShouldContain("secret: true");
        source.ShouldNotContain("ConnectionStrings__redis");
        source.ShouldNotContain("ConnectionStrings__falkordb");
    }

    [Fact]
    public static void ChatBotUiShouldRemainAbsentFromTheProductionDaprAcl()
    {
        string accessControl = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "Hexalith.ChatBot.AppHost",
            "DaprComponents",
            "accesscontrol.yaml"));

        accessControl.ShouldContain("defaultAction: deny");
        accessControl.ShouldNotContain("defaultAction: allow");
        accessControl.ShouldNotContain("chatbot-ui");
    }

    [Fact]
    public static void LocalDaprAccessControlShouldBeExplicitlyScopedToSelfHostedAspireOnly()
    {
        string appHost = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string localPolicy = File.ReadAllText(Path.Combine(
            RepositoryRoot(),
            "src",
            "Hexalith.ChatBot.AppHost",
            "DaprComponents",
            "accesscontrol.local.yaml"));

        appHost.ShouldContain("ResolveDaprConfigPath(builder.AppHostDirectory, \"accesscontrol.local.yaml\")");
        localPolicy.ShouldContain("LOCAL DEVELOPMENT ONLY");
        localPolicy.ShouldContain("self-hosted Aspire Tier-3 topology");
        localPolicy.ShouldContain("defaultAction: allow");
        localPolicy.ShouldContain("name: HotReload");
        localPolicy.ShouldContain("enabled: false");
        localPolicy.ShouldNotContain("appId: chatbot-ui");
    }

    [Fact]
    public static void KeycloakRealmShouldDeclareLeastPrivilegeServiceAccountClients()
    {
        string realmPath = Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "KeycloakRealms", "hexalith-realm.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(realmPath));
        JsonElement clients = document.RootElement.GetProperty("clients");
        Dictionary<string, JsonElement> clientsById = clients
            .EnumerateArray()
            .ToDictionary(client => client.GetProperty("clientId").GetString()!, StringComparer.Ordinal);

        string[] required =
        [
            "cli-automation-client",
            "mcp-tool-client",
            "background-worker-client",
            "mailbox-ingestion-client",
            "recovery-validation-mailbox-client",
            "audit-projection-client",
            "ai-action-execution-client",
        ];

        foreach (string clientId in required)
        {
            clientsById.ContainsKey(clientId).ShouldBeTrue(clientId);
            JsonElement client = clientsById[clientId];
            client.GetProperty("enabled").GetBoolean().ShouldBeTrue(clientId);
            client.GetProperty("serviceAccountsEnabled").GetBoolean().ShouldBeTrue(clientId);
            client.GetProperty("publicClient").GetBoolean().ShouldBeFalse(clientId);
            client.GetProperty("directAccessGrantsEnabled").GetBoolean().ShouldBeFalse(clientId);
            client.GetProperty("fullScopeAllowed").GetBoolean().ShouldBeFalse(clientId);
            client.TryGetProperty("realmRoles", out _).ShouldBeFalse(clientId);
            client.TryGetProperty("defaultRoles", out _).ShouldBeFalse(clientId);

            string mapperText = client.GetProperty("protocolMappers").ToString();
            JsonElement audienceMapper = client.GetProperty("protocolMappers").EnumerateArray()
                .Single(mapper => mapper.GetProperty("protocolMapper").GetString() == "oidc-audience-mapper");
            audienceMapper.GetProperty("config").GetProperty("included.client.audience").GetString()
                .ShouldBe("hexalith-chatbot", clientId);
            mapperText.ShouldContain("chatbot:actor-type");
            mapperText.ShouldContain("chatbot:service-client-id");
            mapperText.ShouldContain("chatbot:service-client-class");
            mapperText.ShouldContain("chatbot:service-client-surface");
            mapperText.ShouldContain("eventstore:tenant");
            mapperText.ShouldContain("chatbot:service-client-grant-tenant");
            mapperText.ShouldContain("chatbot:service-client-grant-id");
            mapperText.ShouldContain("chatbot:service-client-grant-expiry");
            mapperText.ShouldContain("chatbot:service-client-scope");
            mapperText.ShouldContain("chatbot:service-client-command");
            mapperText.ShouldContain("chatbot:service-client-command-set-version");
            mapperText.ShouldContain("__HEXALITH_CHATBOT_SERVICE_GRANT_EXPIRES_AT__");
            mapperText.ShouldNotContain("2026-12-31T23:59:59Z");
            mapperText.ShouldNotContain("client-secret", Case.Insensitive);
        }

        JsonElement publicClient = clientsById["hexalith-chatbot"];
        publicClient.GetProperty("publicClient").GetBoolean().ShouldBeTrue();
        publicClient.GetProperty("serviceAccountsEnabled").GetBoolean().ShouldBeFalse();
        publicClient.TryGetProperty("secret", out _).ShouldBeFalse();
        JsonElement projectOwnerMapper = publicClient.GetProperty("protocolMappers")
            .EnumerateArray()
            .Single(mapper => mapper.GetProperty("config").TryGetProperty("claim.name", out JsonElement claimName) &&
                string.Equals(claimName.GetString(), "chatbot:project-owner", StringComparison.Ordinal));
        JsonElement projectOwnerMapperConfig = projectOwnerMapper.GetProperty("config");
        projectOwnerMapper.GetProperty("protocolMapper").GetString().ShouldBe("oidc-usermodel-attribute-mapper");
        projectOwnerMapperConfig.GetProperty("user.attribute").GetString().ShouldBe("chatbot_project_owners");
        projectOwnerMapperConfig.GetProperty("multivalued").GetString().ShouldBe("true");
        projectOwnerMapperConfig.GetProperty("access.token.claim").GetString().ShouldBe("true");

        JsonElement actorAlpha = document.RootElement.GetProperty("users")
            .EnumerateArray()
            .Single(user => string.Equals(user.GetProperty("username").GetString(), "actor-alpha", StringComparison.Ordinal));
        actorAlpha.GetProperty("attributes").GetProperty("chatbot_project_owners")
            .EnumerateArray().Select(static value => value.GetString()).ShouldBe(["project-alpha"]);

        string mcpMapperText = clientsById["mcp-tool-client"].GetProperty("protocolMappers").ToString();
        mcpMapperText.ShouldContain("\"claim.value\": \"mcp-tool-client\"");
        mcpMapperText.ShouldContain("\"claim.value\": \"mcp-tool\"");
        mcpMapperText.ShouldContain("\"claim.value\": \"mcp\"");
        mcpMapperText.ShouldNotContain("\"claim.value\": \"hexalith-chatbot\"");

        foreach (string workloadClientId in new[] { "eventstore", "chatbot", "tenants", "parties", "projects", "memories" })
        {
            JsonElement surfaceMapper = clientsById[workloadClientId].GetProperty("protocolMappers").EnumerateArray()
                .Single(mapper => mapper.GetProperty("name").GetString() == "service-surface-mapper");
            surfaceMapper.GetProperty("protocolMapper").GetString().ShouldBe("oidc-hardcoded-claim-mapper", workloadClientId);
            surfaceMapper.GetProperty("config").GetProperty("claim.name").GetString()
                .ShouldBe("eventstore:surface", workloadClientId);
            surfaceMapper.GetProperty("config").GetProperty("claim.value").GetString()
                .ShouldBe("service", workloadClientId);
            surfaceMapper.GetProperty("config").GetProperty("access.token.claim").GetString()
                .ShouldBe("true", workloadClientId);
        }
    }

    /// <summary>
    /// The dead-letter topic name the Server's shared subscription defaults declare. Mirrored here rather than
    /// referenced because this project has no ProjectReference; the load-bearing equality between this value and
    /// <c>ChatBotAspireModule.DeadLetterTopicName</c> is asserted behaviorally by
    /// <c>ChatBotDeadLetterSubscriptionTopologyTests</c> in the integration suite.
    /// </summary>
    private const string SharedDeadLetterTopicDefault = "deadletter.chatbot.events";

    [Fact]
    public static void AppHostShouldWireSubscriberDeadLetterRoutingIntoDaprDiscovery()
    {
        string root = RepositoryRoot();
        string appHost = File.ReadAllText(Path.Combine(root, "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string projectionsDirectory = Path.Combine(root, "src", "Hexalith.ChatBot.Server", "Projections");
        string endpoints = File.ReadAllText(Path.Combine(
            root,
            "src",
            "Hexalith.ChatBot.Server",
            "Gateway",
            "ChatBotCompatibilityEndpointExtensions.cs"));
        string defaults = File.ReadAllText(Path.Combine(projectionsDirectory, "ChatBotProjectionSubscriptionDefaults.cs"));

        appHost.ShouldContain("ChatBot__Projection__DeadLetterTopic");
        appHost.ShouldContain("GetTenantDeadLetterTopic(\"tenant-alpha\")");

        // The topic literals and their override keys live in one shared place; the call site consumes them.
        defaults.ShouldContain("ChatBot:Projection:DeadLetterTopic");
        defaults.ShouldContain($"DeadLetterTopic = \"{SharedDeadLetterTopicDefault}\"");
        endpoints.ShouldContain("ChatBotProjectionSubscriptionDefaults.Resolve(app.Configuration)");
        endpoints.ShouldNotContain(
            $"?? \"{SharedDeadLetterTopicDefault}\"",
            customMessage: "The dead-letter topic default must not be re-hardcoded as an unshared fallback at the call site.");

        // ONE subscriber carries the shared topic: Dapr.AspNetCore keeps only the first default route per pub/sub
        // topic, so a second family route subscribing to it silently stops receiving events. The fan-out subscription
        // routes poison messages to the configured dead-letter topic and runs every projection family. Families are
        // discovered from disk so an eighth one is covered the day it is added.
        string fanOutSubscriber = File.ReadAllText(Path.Combine(projectionsDirectory, "ChatBotProjectionFanOutEndpoints.cs"));
        fanOutSubscriber.ShouldContain(
            "DeadLetterTopic = deadLetterTopic",
            customMessage: "The fan-out subscription must route poison messages to the configured dead-letter topic.");
        endpoints.ShouldContain("MapChatBotProjectionFanOutEndpoints(pubSubName, topic, deadLetterTopic)");
        string[] familyFiles = [.. Directory
            .EnumerateFiles(projectionsDirectory, "*ProjectionEndpoints.cs", SearchOption.AllDirectories)
            .Where(static path => !Path.GetFileName(path).StartsWith("ChatBotDeadLetter", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
        familyFiles.Length.ShouldBe(
            7,
            "The ChatBot projection family set changed; confirm the fan-out route runs the new family and update "
            + "this count deliberately.");
        foreach (string familyFile in familyFiles)
        {
            string family = Path.GetFileNameWithoutExtension(familyFile);
            File.ReadAllText(familyFile).ShouldNotContain(
                "WithTopic",
                customMessage: $"{family} must not subscribe to the shared topic; the fan-out subscription runs it.");
            fanOutSubscriber.ShouldContain(
                family + ".ProjectAsync(",
                customMessage: $"The fan-out subscription must run {family}.");
        }

        // ... and the dead-letter topic is actually drained, on its own subscription with no dead-letter topic of
        // its own (a DLQ subscription that dead-letters on failure can loop).
        string deadLetterSubscriber = File.ReadAllText(
            Path.Combine(projectionsDirectory, "ChatBotDeadLetterProjectionEndpoints.cs"));
        deadLetterSubscriber.ShouldContain("Name = deadLetterTopic");
        deadLetterSubscriber.ShouldNotContain("DeadLetterTopic =");
        endpoints.ShouldContain("MapChatBotDeadLetterProjectionEndpoints(pubSubName, deadLetterTopic)");
    }

    [Fact]
    public static void AppHostShouldWireEventStoreAdminServerAndAdminUi()
    {
        string appHost = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string module = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Aspire", "ChatBotAspireModule.cs"));
        string csproj = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Hexalith.ChatBot.AppHost.csproj"));

        // Project references generate the typed Projects.* metadata the AppHost adds.
        csproj.ShouldContain("Hexalith.EventStore.Admin.Server.Host.csproj");
        csproj.ShouldContain("Hexalith.EventStore.Admin.UI.csproj");

        // Canonical app-ids match the Hexalith.EventStore AppHost so Admin.Server option defaults
        // (StateStoreName "statestore", EventStoreAppId "eventstore", TenantServiceAppId "tenants") resolve.
        module.ShouldContain("EventStoreAdminAppId = \"eventstore-admin\"");
        module.ShouldContain("EventStoreAdminUiAppId = \"eventstore-admin-ui\"");

        // Admin.Server references the shared actor state store + the EventStore project; Admin.UI is a
        // sidecar-backed, externally-exposed, service-invocation-only surface.
        module.ShouldContain("AddEventStoreAdmin");

        // Program.cs adds both resources, invokes the wiring helper, and surfaces the Admin.Server swagger link.
        appHost.ShouldContain("Projects.Hexalith_EventStore_Admin_Server_Host");
        appHost.ShouldContain("Projects.Hexalith_EventStore_Admin_UI");
        appHost.ShouldContain("AddEventStoreAdmin(resources, eventStoreAdmin, eventStoreAdminUi, accessControlConfigPath)");
        appHost.ShouldContain("EventStore__AdminServer__SwaggerUrl");
    }

    [Fact]
    public static void AppHostShouldAuthenticateEventStoreAdminThroughKeycloak()
    {
        string appHost = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "Program.cs"));
        string realmPath = Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "KeycloakRealms", "hexalith-realm.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(realmPath));

        // Admin.Server validates the operator JWT (audience hexalith-eventstore) via OIDC; Admin.UI acquires its
        // token through the EventStore Aspire client-credentials helper as the realm's global-admin operator.
        appHost.ShouldContain("eventStoreAdmin.WithJwtBearerSecurity(security,");
        appHost.ShouldContain("WithEventStoreClientCredentials(");
        appHost.ShouldContain("security,");
        appHost.ShouldContain("eventStoreAdminUsername = builder.AddParameter(");
        appHost.ShouldContain("eventStoreAdminPassword = builder.AddParameter(");
        appHost.ShouldContain("username: eventStoreAdminUsername");
        appHost.ShouldContain("password: eventStoreAdminPassword");

        JsonElement root = document.RootElement;

        // The realm declares the global-admin user the Admin.UI authenticates as.
        JsonElement adminUser = root.GetProperty("users").EnumerateArray()
            .Single(u => u.GetProperty("username").GetString() == "admin-user");
        adminUser.GetProperty("attributes").GetProperty("global_admin")[0].GetString().ShouldBe("true");

        // The hexalith-eventstore client maps the audience + global_admin claims so the ROPC token authorizes
        // against Admin.Server's claims-transformation policy.
        JsonElement eventStoreClient = root.GetProperty("clients").EnumerateArray()
            .Single(c => c.GetProperty("clientId").GetString() == "hexalith-eventstore");
        string mappers = eventStoreClient.GetProperty("protocolMappers").ToString();
        mappers.ShouldContain("audience-mapper");
        mappers.ShouldContain("included.client.audience");
        mappers.ShouldContain("global-admin-mapper");
        mappers.ShouldContain("global_admin");
    }

    [Theory]
    [InlineData("hexalith-eventstore")]
    [InlineData("hexalith-tenants")]
    public static void GlobalAdministratorClaimShouldBeASignedBoolean(string clientId)
    {
        string realmPath = Path.Combine(RepositoryRoot(), "src", "Hexalith.ChatBot.AppHost", "KeycloakRealms", "hexalith-realm.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(realmPath));
        JsonElement client = document.RootElement.GetProperty("clients").EnumerateArray()
            .Single(candidate => candidate.GetProperty("clientId").GetString() == clientId);
        JsonElement mapper = client.GetProperty("protocolMappers").EnumerateArray()
            .Single(candidate => candidate.GetProperty("name").GetString() == "global-admin-mapper");
        JsonElement config = mapper.GetProperty("config");
        config.GetProperty("claim.name").GetString().ShouldBe("global_admin");
        config.GetProperty("jsonType.label").GetString().ShouldBe("boolean");
        config.GetProperty("multivalued").GetString().ShouldBe("false");
        config.GetProperty("access.token.claim").GetString().ShouldBe("true");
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
