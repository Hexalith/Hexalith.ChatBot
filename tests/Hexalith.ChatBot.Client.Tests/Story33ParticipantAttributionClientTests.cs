using System.Net;
using System.Text;

using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

/// <summary>
/// Story 3.3 independent typed-client tests for the participant attribution concern of FR22 (AC1, AC2, AC4, AC5, AC7).
/// Executes strictly against participant-concern wire payloads without email, attachment, decision, approval, failure, or AI fixtures.
/// </summary>
public sealed class Story33ParticipantAttributionClientTests
{
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string ResolutionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private static readonly string SlotId = new('A', 64);
    private static readonly string Fingerprint = new('B', 64);

    [Fact]
    public async Task GetProjectConversationShouldDeserializeParticipantAttributionFieldsAndDisplayFreshness()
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
              "itemId": "participant:{{ResolutionId}}:{{SlotId}}",
              "kind": "participant",
              "actorKind": "internal-participant",
              "actorLabel": "Alice Example",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{ResolutionId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 3,
              "correlationId": "{{CorrelationId}}",
              "projectId": "project-alpha",
              "surfaceOrigin": "mailbox",
              "participantResolutionId": "{{ResolutionId}}",
              "sourceParticipantId": "{{SlotId}}",
              "partyId": "tenant-alpha:parties:party-001",
              "participantStatus": "resolved",
              "participantDisplayKind": "internal-participant",
              "participantEvidenceReference": "mailbox-slot:{{SlotId}}",
              "participantEvidenceFingerprint": "{{Fingerprint}}",
              "participantAllowedReviewActions": [],
              "participantRedactionState": "metadata_only",
              "participantSourceRole": "sender",
              "participantResolutionVersion": "owner-revision-17",
              "participantOrigin": "mailbox",
              "participantDisplayState": "available",
              "participantDisplayFreshness": "fresh",
              "participantDisplayObservedAtUtc": "2026-06-15T09:35:00Z",
              "participantAuthorityPosture": "resolved-party"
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
        item.Kind.ShouldBe(ProjectConversationItemKind.Participant);
        item.ActorKind.ShouldBe(ProjectConversationActorKind.InternalParticipant);
        item.PartyId.ShouldBe("tenant-alpha:parties:party-001");
        item.ParticipantSourceRole.ShouldBe(ProjectConversationItemParticipantSourceRole.Sender);
        item.ParticipantResolutionVersion.ShouldBe("owner-revision-17");
        item.ParticipantOrigin.ShouldBe("mailbox");
        item.ParticipantDisplayState.ShouldBe(ParticipantDisplayState.Available);
        item.ParticipantDisplayFreshness.ShouldBe(SourceEvidenceFreshness.Fresh);
        item.ParticipantDisplayObservedAtUtc.ShouldBe(new DateTimeOffset(2026, 6, 15, 9, 35, 0, TimeSpan.Zero));
        item.ParticipantAuthorityPosture.ShouldBe(ProjectConversationItemParticipantAuthorityPosture.ResolvedParty);
        item.ParticipantRedactionState.ShouldBe(ProjectConversationItemParticipantRedactionState.Metadata_only);
    }

    [Theory]
    [InlineData("stale", "stale", "metadata_only", "stale-no-authority", ParticipantDisplayState.Stale, SourceEvidenceFreshness.Stale, ProjectConversationItemParticipantRedactionState.Metadata_only, ProjectConversationItemParticipantAuthorityPosture.StaleNoAuthority)]
    [InlineData("unavailable", "stale", "unavailable", "stale-no-authority", ParticipantDisplayState.Unavailable, SourceEvidenceFreshness.Stale, ProjectConversationItemParticipantRedactionState.Unavailable, ProjectConversationItemParticipantAuthorityPosture.StaleNoAuthority)]
    [InlineData("redacted", "fresh", "redacted", "non-authoritative-display", ParticipantDisplayState.Redacted, SourceEvidenceFreshness.Fresh, ProjectConversationItemParticipantRedactionState.Redacted, ProjectConversationItemParticipantAuthorityPosture.NonAuthoritativeDisplay)]
    [InlineData("unauthorized", "expired", "unauthorized", "restricted-no-authority", ParticipantDisplayState.Unauthorized, SourceEvidenceFreshness.Expired, ProjectConversationItemParticipantRedactionState.Unauthorized, ProjectConversationItemParticipantAuthorityPosture.RestrictedNoAuthority)]
    public async Task GetProjectConversationShouldDeserializeStaleRedactedAndUnauthorizedParticipantStates(
        string displayStateWire,
        string freshnessWire,
        string redactionWire,
        string postureWire,
        ParticipantDisplayState expectedDisplayState,
        SourceEvidenceFreshness expectedFreshness,
        ProjectConversationItemParticipantRedactionState expectedRedaction,
        ProjectConversationItemParticipantAuthorityPosture expectedPosture)
    {
        string payload = $$"""
        {
          "projectId": "project-alpha",
          "tenantContext": "tenant-alpha",
          "status": "current",
          "conversationState": "Associated",
          "items": [
            {
              "itemId": "participant:{{ResolutionId}}:{{SlotId}}",
              "kind": "participant",
              "actorKind": "restricted-participant",
              "actorLabel": "",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{ResolutionId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "{{redactionWire}}",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 3,
              "correlationId": "{{CorrelationId}}",
              "participantResolutionId": "{{ResolutionId}}",
              "sourceParticipantId": "{{SlotId}}",
              "participantStatus": "resolved",
              "participantDisplayKind": "restricted-participant",
              "participantRedactionState": "{{redactionWire}}",
              "participantSourceRole": "redacted",
              "participantOrigin": "mailbox",
              "participantDisplayState": "{{displayStateWire}}",
              "participantDisplayFreshness": "{{freshnessWire}}",
              "participantAuthorityPosture": "{{postureWire}}",
              "participantAuthorityUnavailableReason": "participant-redacted",
              "participantFieldRedactions": ["display-label", "party-id", "source-role"]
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
        item.ParticipantDisplayState.ShouldBe(expectedDisplayState);
        item.ParticipantDisplayFreshness.ShouldBe(expectedFreshness);
        item.ParticipantRedactionState.ShouldBe(expectedRedaction);
        item.ParticipantAuthorityPosture.ShouldBe(expectedPosture);
        item.ParticipantSourceRole.ShouldBe(ProjectConversationItemParticipantSourceRole.Redacted);
        item.ParticipantFieldRedactions.ShouldBe(
        [
            ParticipantFieldRedactions.DisplayLabel,
            ParticipantFieldRedactions.PartyId,
            ParticipantFieldRedactions.SourceRole,
        ]);
    }

    [Theory]
    [InlineData("ui-api", ProjectConversationActorKind.UiApi)]
    [InlineData("system-process", ProjectConversationActorKind.SystemProcess)]
    public async Task GetProjectConversationShouldDeserializeStory33AppendedActorKinds(
        string actorKindWire,
        ProjectConversationActorKind expectedKind)
    {
        string payload = $$"""
        {
          "projectId": "project-alpha",
          "tenantContext": "tenant-alpha",
          "status": "current",
          "conversationState": "Associated",
          "items": [
            {
              "itemId": "participant:{{ResolutionId}}:{{SlotId}}",
              "kind": "participant",
              "actorKind": "{{actorKindWire}}",
              "actorLabel": "Attributed actor",
              "occurredAt": "2026-06-15T09:30:00Z",
              "lifecycleState": "Associated",
              "thresholdBand": "auto",
              "confidenceScore": 0.96,
              "associationId": "{{ResolutionId}}",
              "sourceMailboxId": "controlled-mailbox-001",
              "sourceConversationId": "conv-001",
              "sourceProvenance": "m365-mailbox-intake",
              "redactionState": "metadata_only",
              "retentionClass": "collaboration_input",
              "schemaVersion": "chatbot.project-conversation-item.v1",
              "sourceVersion": 3,
              "correlationId": "{{CorrelationId}}",
              "participantOrigin": "{{actorKindWire}}"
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

        response.Items.ShouldHaveSingleItem().ActorKind.ShouldBe(expectedKind);
    }

    private sealed class StaticJsonHttpMessageHandler(string payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
    }
}
