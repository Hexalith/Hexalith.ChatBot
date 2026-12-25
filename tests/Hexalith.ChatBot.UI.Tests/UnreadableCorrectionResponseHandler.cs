using System.Net;
using System.Text.Json;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>Returns an unreadable response to a real generated correction submission.</summary>
/// <param name="status">The gateway's HTTP response status.</param>
internal sealed class UnreadableCorrectionResponseHandler(HttpStatusCode status) : HttpMessageHandler
{
    /// <summary>Gets the number of HTTP requests made during submission and reconciliation.</summary>
    internal int RequestCount { get; private set; }

    /// <summary>Gets the operation identity actually posted to the gateway.</summary>
    internal string? SubmittedCommandId { get; private set; }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequestCount++;
        using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        SubmittedCommandId = body.RootElement.GetProperty("commandId").GetString();
        return new HttpResponseMessage(status) { Content = new StringContent("{") };
    }
}
