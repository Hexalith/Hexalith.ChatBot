using System.Net;
using System.Text;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

internal sealed class MailboxAssociationContextResponseHandler(string body, string intakeId, string correlationId, string taskId) : HttpMessageHandler
{
    public bool Sent { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri.ShouldNotBeNull().AbsolutePath.ShouldBe($"/api/v1/mailbox-sources/{intakeId}/association-context");
        request.Headers.GetValues("X-Correlation-Id").ShouldHaveSingleItem().ShouldBe(correlationId);
        request.Headers.GetValues("X-Hexalith-Task-Id").ShouldHaveSingleItem().ShouldBe(taskId);
        Sent = true;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }
}
