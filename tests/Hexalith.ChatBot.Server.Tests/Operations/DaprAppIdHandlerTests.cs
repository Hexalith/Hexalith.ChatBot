using System.Net;

using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Tests.Adapters.OwnerServices;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Operations;

/// <summary>Verifies that retrying a Dapr invocation preserves its configured routing headers.</summary>
public sealed class DaprAppIdHandlerTests
{
    /// <summary>Each send of the same request carries only the configured app ID and optional API token.</summary>
    /// <param name="apiToken">The configured sidecar token, if any.</param>
    /// <param name="hasIncomingHeaders">Whether the request starts with conflicting header values.</param>
    [Theory]
    [InlineData("configured-token", false)]
    [InlineData("configured-token", true)]
    [InlineData(null, true)]
    public async Task RetryingTheSameInvocationUsesOnlyConfiguredRoutingHeaders(string? apiToken, bool hasIncomingHeaders)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost:3500/api/v1/queries/owner-authority/workload");
        if (hasIncomingHeaders)
        {
            request.Headers.TryAddWithoutValidation("dapr-app-id", "other-app");
            request.Headers.TryAddWithoutValidation("dapr-api-token", "other-token");
        }

        int attempts = 0;
        var transport = new OwnerAuthenticationTestTransport((sent, _) =>
        {
            sent.ShouldBeSameAs(request);
            sent.Headers.GetValues("dapr-app-id").ShouldBe(["eventstore"]);
            string[] tokens = sent.Headers.TryGetValues("dapr-api-token", out IEnumerable<string>? values) ? [.. values] : [];
            tokens.ShouldBe(apiToken is null ? [] : [apiToken]);
            return Task.FromResult(new HttpResponseMessage(++attempts == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        });
        using var handler = new DaprAppIdHandler("eventstore", apiToken) { InnerHandler = transport };
        using var pipeline = new HttpMessageInvoker(handler, disposeHandler: false);

        using HttpResponseMessage first = await pipeline.SendAsync(request, TestContext.Current.CancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using HttpResponseMessage retried = await pipeline.SendAsync(request, TestContext.Current.CancellationToken);
        retried.StatusCode.ShouldBe(HttpStatusCode.OK);
        attempts.ShouldBe(2);
    }
}
