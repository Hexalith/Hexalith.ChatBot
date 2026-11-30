using System.Net;

using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Verifies that ChatBot's registered EventStore clients reach the Dapr sidecar with SDK-owned routing headers.</summary>
public sealed class EventStoreDaprRoutingPipelineTests
{
    private const string Sidecar = "http://127.0.0.1:3500";

    /// <summary>
    /// Resending one request through a registered client reaches the configured sidecar and carries only the configured
    /// routing headers on every send.
    /// </summary>
    /// <param name="clientName">The registered HTTP client name.</param>
    [Theory]
    [InlineData(nameof(IEventStoreGatewayClient))]
    [InlineData(nameof(ChatBotBoundOwnerStreamGateway))]
    public async Task ResendingThroughARegisteredClientUsesOnlyConfiguredRoutingHeaders(string clientName)
    {
        string? apiToken = Environment.GetEnvironmentVariable("DAPR_API_TOKEN");
        string[] expectedTokens = string.IsNullOrWhiteSpace(apiToken) ? [] : [apiToken];
        var transport = new RecordingTransport();
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DAPR_HTTP_ENDPOINT"] = Sidecar,
                ["ChatBot:EventStoreDaprAppId"] = "eventstore-under-test",
            })
            .Build());
        services.AddSingleton<IWorkloadAssertionIssuer, UnusedWorkloadAssertionIssuer>();
        _ = services.AddChatBotCommandGateway();
        _ = services.Configure<HttpClientFactoryOptions>(
            clientName,
            options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = transport));
        using ServiceProvider provider = services.BuildServiceProvider();
        using var invoker = new HttpMessageInvoker(
            provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(clientName),
            disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, Sidecar + "/v1.0/healthz");
        _ = request.Headers.TryAddWithoutValidation("dapr-app-id", "other-app");
        _ = request.Headers.TryAddWithoutValidation("dapr-api-token", "other-token");

        for (int send = 0; send < 2; send++)
        {
            using HttpResponseMessage response = await invoker.SendAsync(request, TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        transport.Sends.Count.ShouldBe(2);
        foreach ((string[] appIds, string[] tokens) in transport.Sends)
        {
            appIds.ShouldBe(["eventstore-under-test"]);
            tokens.ShouldBe(expectedTokens);
        }
    }

    private sealed class RecordingTransport : HttpMessageHandler
    {
        public List<(string[] AppIds, string[] Tokens)> Sends { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends.Add((Values(request, "dapr-app-id"), Values(request, "dapr-api-token")));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        private static string[] Values(HttpRequestMessage request, string name)
            => request.Headers.TryGetValues(name, out IEnumerable<string>? values) ? [.. values] : [];
    }

    private sealed class UnusedWorkloadAssertionIssuer : IWorkloadAssertionIssuer
    {
        public bool CanBindResources => false;

        public ValueTask<string?> IssueAsync(WorkloadAssertionRequest request, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Routing-only requests do not issue workload assertions.");
    }
}
