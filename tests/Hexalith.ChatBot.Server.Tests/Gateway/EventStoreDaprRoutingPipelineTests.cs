using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Primitives;

using Polly.CircuitBreaker;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Verifies that ChatBot's registered EventStore clients reach the Dapr sidecar with SDK-owned routing headers.</summary>
[Collection(EventStoreDaprRoutingEnvironmentCollection.Name)]
public sealed class EventStoreDaprRoutingPipelineTests
{
    private const string Sidecar = "http://localhost:43191";
    private const string HealthPath = "v1.0/healthz";
    private const string AppIdSetting = "ChatBot:EventStoreDaprAppId";
    private const string AppIdEnvironmentVariable = "ChatBot__EventStoreDaprAppId";
    private const string ConfiguredAppId = "eventstore-under-test";
    private const string SyntheticToken = "test-sidecar-token";

    /// <summary>
    /// Resending one request through a registered client retains the startup routing headers after configuration changes.
    /// </summary>
    /// <param name="clientName">The registered HTTP client name.</param>
    /// <param name="configuredAppId">The EventStore app ID supplied at startup, if any.</param>
    /// <param name="apiToken">The synthetic sidecar token supplied at startup, if any.</param>
    [Theory]
    [InlineData(nameof(IEventStoreGatewayClient), null, null)]
    [InlineData(nameof(IEventStoreGatewayClient), null, SyntheticToken)]
    [InlineData(nameof(IEventStoreGatewayClient), ConfiguredAppId, null)]
    [InlineData(nameof(IEventStoreGatewayClient), ConfiguredAppId, SyntheticToken)]
    [InlineData(nameof(ChatBotBoundOwnerStreamGateway), null, null)]
    [InlineData(nameof(ChatBotBoundOwnerStreamGateway), null, SyntheticToken)]
    [InlineData(nameof(ChatBotBoundOwnerStreamGateway), ConfiguredAppId, null)]
    [InlineData(nameof(ChatBotBoundOwnerStreamGateway), ConfiguredAppId, SyntheticToken)]
    public async Task ResendingThroughARegisteredClientRetainsStartupRoutingHeaders(
        string clientName, string? configuredAppId, string? apiToken)
    {
        string[] expectedTokens = apiToken is null ? [] : [apiToken];
        string expectedAppId = configuredAppId ?? "eventstore";
        var transport = new EventStoreDaprRoutingTransport();
        ServiceCollection services = new();
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DAPR_HTTP_ENDPOINT"] = Sidecar,
                [AppIdSetting] = configuredAppId,
            })
            .Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IWorkloadAssertionIssuer, UnusedWorkloadAssertionIssuer>();
        WithRoutingEnvironment(apiToken, appId: null, () => _ = services.AddChatBotCommandGateway(configuration));
        configuration[AppIdSetting] = "eventstore-before-first-send";
        configuration.Reload();
        UseTransport(services, clientName, transport);
        using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
        using var invoker = new HttpMessageInvoker(
            provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(clientName),
            disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, HealthPath);
        _ = request.Headers.TryAddWithoutValidation("dapr-app-id", "other-app");
        _ = request.Headers.TryAddWithoutValidation("dapr-api-token", "other-token");

        using HttpResponseMessage firstResponse = await client.SendAsync(request, TestContext.Current.CancellationToken);
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        configuration[AppIdSetting] = "eventstore-before-retry";
        configuration.Reload();
        // HttpClient resolves the relative URI on the first send. The handler chain can resend that same message.
        using HttpResponseMessage retriedResponse = await invoker.SendAsync(request, TestContext.Current.CancellationToken);
        retriedResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        AssertRouting(transport, expectedSends: 2, expectedAppId, expectedTokens);
    }

    /// <summary>The registered SDK transport refuses before any owner request, even with a valid command marker.</summary>
    [Theory]
    [InlineData(nameof(RecordGovernedNote), false, "api/v1/commands")]
    [InlineData(nameof(RecordGovernedNote), true, "api/v1/commands")]
    [InlineData(nameof(RecordWorkflowReviewTransition), true, "api/v1/commands")]
    [InlineData(nameof(CompleteLowRiskAiAssistance), true, "api/v1/commands")]
    [InlineData(nameof(CompleteAiResponseGenerationCancellation), true, "api/v1/commands")]
    [InlineData(nameof(RecordGovernedNote), false, "relocated/submit")]
    [InlineData(nameof(RecordGovernedNote), true, "api/v1/commands/workload", "workload")]
    [InlineData(nameof(RecordGovernedNote), true, "relocated/workload", "workload")]
    [InlineData(nameof(RecordGovernedNote), true, "api/v1/commands/bound/workload", "bound-workload")]
    [InlineData(nameof(RecordGovernedNote), true, "relocated/bound-workload", "bound-workload")]
    public async Task RegisteredSdkCommandClientRefusesWithoutSendingToOwner(
        string commandType, bool signed, string commandPath, string ingress = "command")
    {
        const string tenant = "tenant-alpha";
        const string actor = "actor-alpha";
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        const string payloadSentinel = "owner-command-payload-must-not-escape";
        JsonElement payload = JsonSerializer.SerializeToElement(new { noteId = operation, sentinel = payloadSentinel });
        DataProtectionChatBotAdmissionMarker marker = new(new EphemeralDataProtectionProvider());
        Dictionary<string, string> extensions = new(StringComparer.Ordinal) { ["actorId"] = actor, ["surfaceOrigin"] = "api" };
        if (signed)
        {
            extensions[DataProtectionChatBotAdmissionMarker.ExtensionKey] = marker.Create(operation, tenant, operation,
                commandType, payload, correlation, actor, "api", null);
        }
        CommandEnvelope envelope = new(operation, tenant, "chatbot", operation, commandType,
            JsonSerializer.SerializeToUtf8Bytes(payload), correlation, null, actor, extensions);
        marker.IsValid(envelope).ShouldBe(signed);

        var transport = new EventStoreDaprRoutingTransport();
        ServiceCollection services = new();
        using var configuration = new ConfigurationManager();
        services.AddSingleton<IConfiguration>(configuration);
        WithRoutingEnvironment(token: null, appId: null, () => _ = services.AddChatBotCommandGateway(configuration));
        services.AddSingleton<IEventStoreGatewayWorkloadAssertionSource, RoutingWorkloadAssertionSource>();
        services.Configure<EventStoreGatewayClientOptions>(options =>
        {
            switch (ingress)
            {
                case "workload":
                    options.WorkloadCommandPath = commandPath;
                    break;
                case "bound-workload":
                    options.BoundWorkloadCommandPath = commandPath;
                    break;
                default:
                    options.CommandPath = commandPath;
                    break;
            }
        });
        UseTransport(services, nameof(IEventStoreGatewayClient), transport);
        using ServiceProvider provider = services.BuildServiceProvider();
        IEventStoreGatewayClient client = provider.GetRequiredService<IEventStoreGatewayClient>();
        SubmitCommandRequest request = new(operation, tenant, "chatbot", operation, commandType, payload,
            CorrelationId: correlation, Extensions: extensions);

        CancellationToken token = TestContext.Current.CancellationToken;
        EventStoreGatewayException refusal = await Should.ThrowAsync<EventStoreGatewayException>(() => ingress switch
        {
            "workload" => client.SubmitWorkloadCommandAsync(request, token),
            "bound-workload" => client.SubmitBoundWorkloadCommandAsync(new(request, actor), "synthetic-proof", token),
            _ => client.SubmitCommandAsync(request, token),
        });

        refusal.StatusCode.ShouldBe((int)HttpStatusCode.ServiceUnavailable);
        refusal.Type.ShouldBe(ChatBotProblemTypes.CanonicalExecutionUnavailable);
        refusal.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        refusal.ReasonCode.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        refusal.Category.ShouldBe("service_unavailable");
        refusal.Retryable.ShouldBe(false);
        refusal.ClientAction.ShouldBe("none");
        refusal.Message.ShouldNotContain(payloadSentinel);
        refusal.Message.ShouldNotContain(actor);
        refusal.CorrelationId.ShouldBeNull();
        transport.Sends.ShouldBeEmpty();
    }

    /// <summary>Canonical aliases refuse even without a configured alias, and validation still reaches the owner.</summary>
    [Theory]
    [InlineData("api/v1/commands", true)]
    [InlineData("api/v1/commands/submit", true)]
    [InlineData("api/v1/commands/workload", true)]
    [InlineData("api/v1/commands/bound/workload", true)]
    [InlineData("api/v1/commands/validate", false)]
    public async Task RegisteredTransportShouldOnlyRefuseExactCommandSubmissions(string path, bool refused)
    {
        var transport = new EventStoreDaprRoutingTransport();
        ServiceCollection services = new();
        using var configuration = new ConfigurationManager();
        services.AddSingleton<IConfiguration>(configuration);
        WithRoutingEnvironment(token: null, appId: null, () => _ = services.AddChatBotCommandGateway(configuration));
        UseTransport(services, nameof(IEventStoreGatewayClient), transport);
        using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IEventStoreGatewayClient));

        using HttpResponseMessage response = await client.PostAsync(path, content: null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(refused ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        if (refused)
        {
            response.RequestMessage.ShouldNotBeNull();
            transport.Sends.ShouldBeEmpty();
        }
        else
        {
            AssertRouting(transport, expectedSends: 1, "eventstore", [], path);
        }
    }

    /// <summary>Verifies that invalid EventStore app IDs fail during registration.</summary>
    /// <param name="appId">The invalid app ID supplied at startup.</param>
    [Theory]
    [InlineData("")]
    [InlineData("eventstore secondary")]
    public void InvalidEventStoreAppIdFailsAtRegistration(string appId)
    {
        using var configuration = new ConfigurationManager();
        configuration[AppIdSetting] = appId;
        ServiceCollection services = new();

        Should.Throw<ArgumentException>(() => services.AddChatBotCommandGateway(configuration))
            .ParamName.ShouldBe("appId");
    }

    /// <summary>Verifies the Server's startup target survives a configuration reload during an SDK retry.</summary>
    [Fact]
    public async Task ServerClientsRetainStartupAppIdDuringAnAutomaticRetry()
    {
        const string updatedAppId = "eventstore-after-change";
        const string catalogPreparePath = "internal/routing/catalog/prepare";
        var gatewayPrimary = new EventStoreDaprRoutingTransport();
        var ownerStreamPrimary = new EventStoreDaprRoutingTransport();
        var gatewayInvocation = new EventStoreDaprRoutingTransport();
        var ownerStreamInvocation = new EventStoreDaprRoutingTransport();
        var invocationTransports = new Dictionary<HttpMessageHandler, HttpMessageHandler>
        {
            [gatewayPrimary] = gatewayInvocation,
            [ownerStreamPrimary] = ownerStreamInvocation,
        };
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                UseTransport(services, nameof(IEventStoreGatewayClient), gatewayPrimary);
                UseTransport(services, nameof(ChatBotBoundOwnerStreamGateway), ownerStreamPrimary);
                _ = services.Configure<RouteCatalogHostOptions>(options =>
                {
                    // Catalog control calls exercise the invocation transport without a live catalog lease.
                    options.ControlPlaneAppIds = [ConfiguredAppId, updatedAppId, "eventstore"];
                    options.InvocationTransportFactory = primary => invocationTransports[primary];
                });
            }));

        gatewayInvocation.FirstResponse = () =>
        {
            var configuration = (IConfigurationRoot)factory.Services.GetRequiredService<IConfiguration>();
            WithRoutingEnvironment(SyntheticToken, updatedAppId, configuration.Reload);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero) },
            };
        };

        WithRoutingEnvironment(SyntheticToken, ConfiguredAppId, () => _ = factory.Services);
        var hostConfiguration = factory.Services.GetRequiredService<IConfiguration>();
        hostConfiguration[AppIdSetting].ShouldBe(ConfiguredAppId);
        IChangeToken startupConfiguration = hostConfiguration.GetReloadToken();
        var clientFactory = factory.Services.GetRequiredService<IHttpClientFactory>();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using HttpClient gateway = clientFactory.CreateClient(nameof(IEventStoreGatewayClient));
        using HttpResponseMessage gatewayResponse = await gateway.PostAsync(catalogPreparePath, content: null, cancellationToken);

        gatewayResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        startupConfiguration.HasChanged.ShouldBeTrue();
        hostConfiguration[AppIdSetting].ShouldBe(updatedAppId);
        gatewayPrimary.Sends.ShouldBeEmpty();
        AssertRouting(gatewayInvocation, expectedSends: 2, ConfiguredAppId, [SyntheticToken], catalogPreparePath);

        using HttpClient ownerStream = clientFactory.CreateClient(nameof(ChatBotBoundOwnerStreamGateway));
        using HttpResponseMessage ownerStreamResponse = await ownerStream.GetAsync(
            RouteCatalogEndpointExtensions.ReadbackMethod, cancellationToken);

        ownerStreamResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        ownerStreamPrimary.Sends.ShouldBeEmpty();
        AssertRouting(ownerStreamInvocation, expectedSends: 1, ConfiguredAppId, [SyntheticToken],
            RouteCatalogEndpointExtensions.ReadbackMethod);
    }

    /// <summary>Proves the Program host's local command refusal neither trips nor depends on the shared read circuit.</summary>
    [Fact]
    public async Task LocalCommandRefusalShouldStayOutsideTheOwnerReadCircuit()
    {
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        const string correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        var primary = new EventStoreDaprRoutingTransport();
        var invocation = new EventStoreDaprRoutingTransport();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                UseTransport(services, nameof(IEventStoreGatewayClient), primary);
                _ = services.Configure<RouteCatalogHostOptions>(options =>
                {
                    options.ControlPlaneAppIds = [ConfiguredAppId];
                    options.InvocationTransportFactory = handler => ReferenceEquals(handler, primary) ? invocation : handler;
                });
                _ = services.Configure<HttpStandardResilienceOptions>($"{nameof(IEventStoreGatewayClient)}-standard", options =>
                {
                    options.Retry.Delay = TimeSpan.Zero;
                    options.Retry.MaxRetryAttempts = 1;
                    options.CircuitBreaker.MinimumThroughput = 3;
                });
            }));
        WithRoutingEnvironment(token: null, appId: ConfiguredAppId, () => _ = factory.Services);
        using HttpClient http = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IEventStoreGatewayClient));
        IEventStoreGatewayClient client = factory.Services.GetRequiredService<IEventStoreGatewayClient>();
        CancellationToken token = TestContext.Current.CancellationToken;
        SubmitCommandRequest request = new(operation, "tenant-alpha", "chatbot", operation, nameof(RecordGovernedNote),
            JsonSerializer.SerializeToElement(new RecordGovernedNote(operation)), CorrelationId: correlation);

        for (int attempt = 0; attempt < 4; attempt++)
        {
            await AssertRefusalAsync();
        }
        invocation.Sends.ShouldBeEmpty();
        primary.Sends.ShouldBeEmpty();
        using HttpResponseMessage read = await http.GetAsync(RouteCatalogEndpointExtensions.ReadbackMethod, token);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertRouting(invocation, expectedSends: 1, ConfiguredAppId, [], RouteCatalogEndpointExtensions.ReadbackMethod);

        invocation.Response = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        using HttpResponseMessage failedRead = await http.GetAsync(RouteCatalogEndpointExtensions.ReadbackMethod, token);
        failedRead.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        await Should.ThrowAsync<BrokenCircuitException>(() => http.GetAsync(RouteCatalogEndpointExtensions.ReadbackMethod, token));
        int sendsWithOpenCircuit = invocation.Sends.Count;
        sendsWithOpenCircuit.ShouldBeGreaterThan(1);
        await AssertRefusalAsync();
        invocation.Sends.Count.ShouldBe(sendsWithOpenCircuit);
        primary.Sends.ShouldBeEmpty();

        async Task AssertRefusalAsync()
        {
            EventStoreGatewayException refusal = await Should.ThrowAsync<EventStoreGatewayException>(
                () => client.SubmitCommandAsync(request, token)).ConfigureAwait(false);
            refusal.StatusCode.ShouldBe((int)HttpStatusCode.ServiceUnavailable);
            refusal.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            refusal.Retryable.ShouldBe(false);
        }
    }

    private static void AssertRouting(
        EventStoreDaprRoutingTransport transport,
        int expectedSends,
        string expectedAppId,
        string[] expectedTokens,
        string requestPath = HealthPath)
    {
        var expectedDestination = new Uri($"{Sidecar}/{requestPath}");
        transport.Sends.Count.ShouldBe(expectedSends);
        foreach ((Uri? destination, string[] appIds, string[] tokens) in transport.Sends)
        {
            destination.ShouldBe(expectedDestination);
            appIds.ShouldBe([expectedAppId]);
            tokens.SequenceEqual(expectedTokens, StringComparer.Ordinal)
                .ShouldBeTrue("Only the expected test token should be sent.");
        }
    }

    private static void UseTransport(IServiceCollection services, string clientName, EventStoreDaprRoutingTransport transport)
        => services.Configure<HttpClientFactoryOptions>(
            clientName,
            options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = transport));

    private static void WithRoutingEnvironment(string? token, string? appId, Action initialize)
    {
        string? originalEndpoint = Environment.GetEnvironmentVariable("DAPR_HTTP_ENDPOINT");
        string? originalToken = Environment.GetEnvironmentVariable("DAPR_API_TOKEN");
        string? originalAppId = Environment.GetEnvironmentVariable(AppIdEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("DAPR_HTTP_ENDPOINT", Sidecar);
            Environment.SetEnvironmentVariable("DAPR_API_TOKEN", token);
            Environment.SetEnvironmentVariable(AppIdEnvironmentVariable, appId);
            initialize();
        }
        finally
        {
            Environment.SetEnvironmentVariable("DAPR_HTTP_ENDPOINT", originalEndpoint);
            Environment.SetEnvironmentVariable("DAPR_API_TOKEN", originalToken);
            Environment.SetEnvironmentVariable(AppIdEnvironmentVariable, originalAppId);
        }
    }
}
