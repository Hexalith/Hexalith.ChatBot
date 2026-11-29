using System.Collections.Concurrent;
using System.Net;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

internal sealed class ConfidentialEffectTrap(ConcurrentQueue<string> outgoing) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        outgoing.Enqueue(request.Method.Method);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
