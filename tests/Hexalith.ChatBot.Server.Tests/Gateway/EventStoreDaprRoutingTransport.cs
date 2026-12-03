using System.Net;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Records the routing headers and destination observed at the HTTP transport.</summary>
internal sealed class EventStoreDaprRoutingTransport : HttpMessageHandler
{
    /// <summary>Gets the routing details recorded for every send.</summary>
    public List<(Uri? Destination, string[] AppIds, string[] Tokens)> Sends { get; } = [];

    /// <summary>Gets or sets the response factory for the first send. Later sends return 200.</summary>
    public Func<HttpResponseMessage>? FirstResponse { get; set; }

    /// <summary>Gets or sets the fallback response factory when no first-response override applies.</summary>
    public Func<HttpResponseMessage>? Response { get; set; }

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Sends.Add((request.RequestUri, Values(request, "dapr-app-id"), Values(request, "dapr-api-token")));
        HttpResponseMessage response = Sends.Count == 1 && FirstResponse is { } firstResponse
            ? firstResponse()
            : Response?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK);
        return Task.FromResult(response);
    }

    private static string[] Values(HttpRequestMessage request, string name)
        => request.Headers.TryGetValues(name, out IEnumerable<string>? values) ? [.. values] : [];
}
