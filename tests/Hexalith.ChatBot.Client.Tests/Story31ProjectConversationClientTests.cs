using System.Net;
using System.Text;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.1 typed-client boundary coverage for <see cref="ChatBotClient.GetProjectConversationAsync"/>
/// (AC1, AC3, AC4): enforces stable project identifiers and the 1..100 page-size contract before HTTP transport,
/// and forwards valid cursor, page size, and ULID correlation headers through the generated transport client.
/// </summary>
public sealed class Story31ProjectConversationClientTests
{
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(500)]
    public async Task GetProjectConversationShouldRejectOutOfRangePageSizeBeforeTransport(int pageSize)
    {
        using RecordingHttpMessageHandler handler = new();
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        _ = await Should.ThrowAsync<ArgumentOutOfRangeException>(() =>
            client.GetProjectConversationAsync("project-alpha", pageSize: pageSize, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken));

        handler.Calls.ShouldBe(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../other")]
    [InlineData("project..alpha")]
    [InlineData("user@tenant.test")]
    [InlineData("project|other")]
    [InlineData("-leading-dash")]
    public async Task GetProjectConversationShouldRejectMalformedProjectIdentifiersBeforeTransport(string projectId)
    {
        using RecordingHttpMessageHandler handler = new();
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        _ = await Should.ThrowAsync<ArgumentException>(() =>
            client.GetProjectConversationAsync(projectId, pageSize: 25, correlationId: CorrelationId, cancellationToken: TestContext.Current.CancellationToken));

        handler.Calls.ShouldBe(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(25)]
    [InlineData(100)]
    public async Task GetProjectConversationShouldForwardValidPageSizeCursorAndCorrelationToTransport(int pageSize)
    {
        using RecordingHttpMessageHandler handler = new(pageSize);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        ProjectConversationResponse response = await client.GetProjectConversationAsync(
            "project-alpha",
            cursor: "opaque-cursor-token",
            pageSize: pageSize,
            correlationId: CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        handler.Calls.ShouldBe(1);
        handler.LastRequestUri.ShouldNotBeNull().ToString().ShouldContain("/api/v1/projects/project-alpha/conversation");
        handler.LastRequestUri.ToString().ShouldContain("cursor=opaque-cursor-token");
        handler.LastRequestUri.ToString().ShouldContain($"pageSize={pageSize}");
        handler.LastCorrelationHeader.ShouldBe(CorrelationId);
        response.ProjectId.ShouldBe("project-alpha");
        response.Page.PageSize.ShouldBe(pageSize);
    }

    private sealed class RecordingHttpMessageHandler(int responsePageSize = 25) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        public string? LastCorrelationHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastRequestUri = request.RequestUri;
            LastCorrelationHeader = request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? values)
                ? values.FirstOrDefault()
                : null;
            string json = $$"""
            {
              "projectId": "project-alpha",
              "projectDisplayName": "Project Alpha",
              "tenantContext": "tenant-alpha",
              "status": "current",
              "conversationState": "Associated",
              "items": [],
              "page": {
                "nextCursor": null,
                "hasMore": false,
                "pageSize": {{responsePageSize}}
              },
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-response.v1",
              "correlationId": "{{CorrelationId}}",
              "safeNextAction": "none"
            }
            """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
