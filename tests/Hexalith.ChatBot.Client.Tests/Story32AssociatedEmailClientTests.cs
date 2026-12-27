using System.Net;
using System.Text;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.2 independent typed-client tests for associated email conversation entries.
/// Verifies wire deserialization of email provenance, sanitized content, freshness, redaction states,
/// and expanded actor attribution tokens without other FR22 concern fixtures.
/// </summary>
public sealed class Story32AssociatedEmailClientTests
{
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAU";

    [Fact]
    public async Task GetProjectConversationShouldDeserializeAssociatedEmailProvenanceContentAndFreshness()
    {
        string payload = $$"""
        {
          "projectId": "project-alpha",
          "projectDisplayName": "Project Alpha",
          "tenantContext": "tenant-alpha",
          "status": "current",
          "conversationState": "Associated",
          "items": [
            {
              "itemId": "{{AssociationId}}",
              "kind": "email-derived",
              "actorKind": "mailbox",
              "actorLabel": "Mailbox event",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{AssociationId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceProviderMessageId": "graph-msg-001",
              "internetMessageId": "<msg-001@contoso.test>",
              "sourceConversationId": "conv-001",
              "sourceThreadId": "thread-001",
              "sourceReceivedAtUtc": "2026-06-15T09:30:00Z",
              "sourceSentAtUtc": "2026-06-15T09:29:00Z",
              "sourceTimezone": "Europe/Paris",
              "sourceProvenanceDisplayToken": "Microsoft 365 mailbox",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 4,
              "correlationId": "{{CorrelationId}}",
              "projectId": "project-alpha",
              "sourceIntakeId": "{{IntakeId}}",
              "sourceEmailVersion": 2,
              "sourceCapturedAtUtc": "2026-06-15T09:31:00Z",
              "sourceContentState": "available",
              "sourceEvidenceFreshness": "fresh",
              "sourceEvidenceObservedAtUtc": "2026-06-15T09:31:00Z",
              "emailSenderDisplay": "Alice Example",
              "emailRecipients": ["Project Team (to)", "Bob Reviewer (cc)"],
              "emailSubjectContext": "Q3 rollout confirmation",
              "emailBodyContext": "Confirmed schedule for Friday deployment.",
              "emailContentMediaType": "text/html"
            }
          ],
          "page": {
            "nextCursor": null,
            "hasMore": false,
            "pageSize": 25
          },
          "sourceProvenance": "m365-mailbox-intake",
          "redactionState": "metadata_only",
          "retentionClass": "collaboration_input",
          "schemaVersion": "chatbot.project-conversation-response.v1",
          "correlationId": "{{CorrelationId}}",
          "safeNextAction": "none"
        }
        """;

        using StaticJsonHttpMessageHandler handler = new(payload);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        ProjectConversationResponse response = await client.GetProjectConversationAsync(
            "project-alpha",
            pageSize: 25,
            correlationId: CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        ProjectConversationItem item = response.Items.ShouldHaveSingleItem();
        item.Kind.ShouldBe(ProjectConversationItemKind.EmailDerived);
        item.SourceIntakeId.ShouldBe(IntakeId);
        item.SourceEmailVersion.ShouldBe(2);
        item.SourceVersion.ShouldBe(4);
        item.SourceCapturedAtUtc.ShouldBe(new DateTimeOffset(2026, 6, 15, 9, 31, 0, TimeSpan.Zero));
        item.SourceContentState.ShouldBe(EmailSourceContentState.Available);
        item.SourceEvidenceFreshness.ShouldBe(SourceEvidenceFreshness.Fresh);
        item.SourceEvidenceObservedAtUtc.ShouldBe(new DateTimeOffset(2026, 6, 15, 9, 31, 0, TimeSpan.Zero));
        item.EmailSenderDisplay.ShouldBe("Alice Example");
        item.EmailRecipients.ShouldBe(["Project Team (to)", "Bob Reviewer (cc)"]);
        item.EmailSubjectContext.ShouldBe("Q3 rollout confirmation");
        item.EmailBodyContext.ShouldBe("Confirmed schedule for Friday deployment.");
        item.EmailContentMediaType.ShouldBe("text/html");
    }

    [Theory]
    [InlineData("redacted", "redacted", EmailSourceContentState.Redacted, ProjectConversationItemRedactionState.Redacted)]
    [InlineData("audit-only", "audit_only", EmailSourceContentState.AuditOnly, ProjectConversationItemRedactionState.Audit_only)]
    [InlineData("stale", "metadata_only", EmailSourceContentState.Stale, ProjectConversationItemRedactionState.Metadata_only)]
    [InlineData("unavailable", "unavailable", EmailSourceContentState.Unavailable, ProjectConversationItemRedactionState.Unavailable)]
    [InlineData("unauthorized", "unauthorized", EmailSourceContentState.Unauthorized, ProjectConversationItemRedactionState.Unauthorized)]
    public async Task GetProjectConversationShouldDeserializeRedactedAndUnavailableEmailStates(
        string contentStateWire,
        string redactionWire,
        EmailSourceContentState expectedContentState,
        ProjectConversationItemRedactionState expectedRedactionState)
    {
        string payload = $$"""
        {
          "projectId": "project-alpha",
          "projectDisplayName": "Project Alpha",
          "tenantContext": "tenant-alpha",
          "status": "current",
          "conversationState": "Associated",
          "items": [
            {
              "itemId": "{{AssociationId}}",
              "kind": "email-derived",
              "actorKind": "mailbox",
              "actorLabel": "Mailbox event",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{AssociationId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "{{redactionWire}}",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 4,
              "correlationId": "{{CorrelationId}}",
              "projectId": "project-alpha",
              "sourceContentState": "{{contentStateWire}}",
              "sourceEvidenceFreshness": "stale"
            }
          ],
          "page": {
            "nextCursor": null,
            "hasMore": false,
            "pageSize": 25
          },
          "sourceProvenance": "m365-mailbox-intake",
          "redactionState": "metadata_only",
          "retentionClass": "collaboration_input",
          "schemaVersion": "chatbot.project-conversation-response.v1",
          "correlationId": "{{CorrelationId}}",
          "safeNextAction": "none"
        }
        """;

        using StaticJsonHttpMessageHandler handler = new(payload);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        ProjectConversationResponse response = await client.GetProjectConversationAsync(
            "project-alpha",
            pageSize: 25,
            correlationId: CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        ProjectConversationItem item = response.Items.ShouldHaveSingleItem();
        item.SourceContentState.ShouldBe(expectedContentState);
        item.RedactionState.ShouldBe(expectedRedactionState);
        item.SourceEvidenceFreshness.ShouldBe(SourceEvidenceFreshness.Stale);
        item.EmailSubjectContext.ShouldBeNull();
        item.EmailBodyContext.ShouldBeNull();
        item.EmailSenderDisplay.ShouldBeNull();
        item.EmailRecipients.ShouldBeNull();
    }

    [Theory]
    [InlineData("human-user", ProjectConversationActorKind.HumanUser)]
    [InlineData("service-client", ProjectConversationActorKind.ServiceClient)]
    [InlineData("background-worker", ProjectConversationActorKind.BackgroundWorker)]
    [InlineData("cli", ProjectConversationActorKind.Cli)]
    [InlineData("mcp", ProjectConversationActorKind.Mcp)]
    public async Task GetProjectConversationShouldDeserializeExpandedActorKinds(
        string actorKindWire,
        ProjectConversationActorKind expectedKind)
    {
        string payload = $$"""
        {
          "projectId": "project-alpha",
          "projectDisplayName": "Project Alpha",
          "tenantContext": "tenant-alpha",
          "status": "current",
          "conversationState": "Associated",
          "items": [
            {
              "itemId": "{{AssociationId}}",
              "kind": "email-derived",
              "actorKind": "{{actorKindWire}}",
              "actorLabel": "Attributed actor",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{AssociationId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 4,
              "correlationId": "{{CorrelationId}}"
            }
          ],
          "page": { "nextCursor": null, "hasMore": false, "pageSize": 25 },
          "sourceProvenance": "m365-mailbox-intake",
          "redactionState": "metadata_only",
          "retentionClass": "collaboration_input",
          "schemaVersion": "chatbot.project-conversation-response.v1",
          "correlationId": "{{CorrelationId}}",
          "safeNextAction": "none"
        }
        """;

        using StaticJsonHttpMessageHandler handler = new(payload);
        using HttpClient http = new(handler) { BaseAddress = new Uri("https://chatbot.example/") };
        ChatBotClient client = new(new Hexalith.ChatBot.Client.Generated.Client(http));

        ProjectConversationResponse response = await client.GetProjectConversationAsync(
            "project-alpha",
            pageSize: 25,
            correlationId: CorrelationId,
            cancellationToken: TestContext.Current.CancellationToken);

        response.Items.ShouldHaveSingleItem().ActorKind.ShouldBe(expectedKind);
    }

    private sealed class StaticJsonHttpMessageHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
