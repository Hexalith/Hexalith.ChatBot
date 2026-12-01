using System.Net;
using System.Net.Http.Headers;

using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Primitives;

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
