using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.EventStore.Client.Gateway;

using Microsoft.Extensions.Options;

namespace Hexalith.ChatBot.Server.Gateway;

/// <summary>Refuses local SDK submissions before EventStore can record a rejection on the owner stream.</summary>
internal sealed class ChatBotCanonicalCommandRefusalHandler(
    IOptions<EventStoreGatewayClientOptions> clientOptions) : DelegatingHandler
{
    private const string CommandRoute = "/api/v1/commands";

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Method != HttpMethod.Post || request.RequestUri is not { IsAbsoluteUri: true } uri || !IsCommandSubmission(uri))
        {
            return base.SendAsync(request, cancellationToken);
        }

        // The EventStore actor persists a rejection from the SDK admission stage. Stop here while A13
        // is open, including for signed internal workload calls. Do not parse or echo the payload.
        string code = ChatBotCommandAdmissionPipeline.RefuseUnavailableOwnerTransaction(cancellationToken);
        ChatBotMessageCatalogEntry entry = ChatBotMessageCatalog.Resolve(code);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            RequestMessage = request,
            Content = JsonContent.Create(new
            {
                type = ChatBotProblemTypes.CanonicalExecutionUnavailable,
                title = entry.Headline,
                status = (int)HttpStatusCode.ServiceUnavailable,
                detail = entry.Reason,
                code,
                reasonCode = code,
                category = "service_unavailable",
                retryable = false,
                clientAction = "none",
            }, new MediaTypeHeaderValue("application/problem+json")),
        });
    }

    private bool IsCommandSubmission(Uri uri)
    {
        string path = uri.AbsolutePath.TrimEnd('/');
        EventStoreGatewayClientOptions options = clientOptions.Value;
        return string.Equals(path, CommandRoute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, CommandRoute + "/submit", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, CommandRoute + "/workload", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, CommandRoute + "/bound/workload", StringComparison.OrdinalIgnoreCase)
            || IsConfiguredPath(uri, options, options.CommandPath)
            || IsConfiguredPath(uri, options, options.WorkloadCommandPath)
            || IsConfiguredPath(uri, options, options.BoundWorkloadCommandPath);
    }

    private static bool IsConfiguredPath(Uri uri, EventStoreGatewayClientOptions options, string path)
        => !string.IsNullOrWhiteSpace(path)
            && options.BaseAddress is { } baseAddress
            && Uri.TryCreate(baseAddress, path.TrimStart('/'), out Uri? endpoint)
            && string.Equals(uri.AbsolutePath.TrimEnd('/'), endpoint.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
