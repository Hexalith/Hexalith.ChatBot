using Hexalith.ChatBot.Client.Generated;

using Shouldly;

namespace Hexalith.ChatBot.Client.Tests;

public sealed class MailboxAssociationContextTransportTests
{
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";

    [Theory]
    [InlineData("current", 7L, "none", MailboxAssociationContextState.Current, MailboxAssociationContextNextAction.None)]
    [InlineData("missing", 7L, "wait-for-projection", MailboxAssociationContextState.Missing, MailboxAssociationContextNextAction.WaitForProjection)]
    [InlineData("stale", 7L, "retry-status", MailboxAssociationContextState.Stale, MailboxAssociationContextNextAction.RetryStatus)]
    [InlineData("rebuilding", 7L, "wait-for-projection", MailboxAssociationContextState.Rebuilding, MailboxAssociationContextNextAction.WaitForProjection)]
    [InlineData("unavailable", null, "contact-operator", MailboxAssociationContextState.Unavailable, MailboxAssociationContextNextAction.ContactOperator)]
    public async Task ReadPreservesProjectionStateAndSafeAction(
        string state,
        long? sourceVersion,
        string nextAction,
        MailboxAssociationContextState expectedState,
        MailboxAssociationContextNextAction expectedAction)
    {
        string body = Body($"\"{state}\"", sourceVersion, $"\"{nextAction}\"");
        using MailboxAssociationContextResponseHandler handler = new(body, IntakeId, CorrelationId, TaskId);
        using HttpClient http = NewHttpClient(handler);
        var client = new ChatBotClient(new Generated.Client(http));

        MailboxAssociationContextStatus result = await client
            .GetMailboxAssociationContextAsync(IntakeId, CorrelationId, TaskId, TestContext.Current.CancellationToken);

        result.State.ShouldBe(expectedState);
        result.SourceVersion.ShouldBe(sourceVersion);
        result.CorrelationId.ShouldBe(CorrelationId);
        result.NextSafeAction.ShouldBe(expectedAction);
        handler.Sent.ShouldBeTrue();
        Should.Throw<ArgumentException>(() => client.GetMailboxAssociationContextAsync(IntakeId.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("0", "\"none\"")]
    [InlineData("\"unknown\"", "\"none\"")]
    [InlineData("\"current\"", "0")]
    [InlineData("\"current\"", "\"unknown\"")]
    public async Task ReadRejectsUnknownOrNumericStateAndAction(string stateJson, string actionJson)
    {
        using MailboxAssociationContextResponseHandler handler = new(Body(stateJson, 1, actionJson), IntakeId, CorrelationId, TaskId);
        using HttpClient http = NewHttpClient(handler);
        var client = new ChatBotClient(new Generated.Client(http));

        await Should.ThrowAsync<HexalithChatBotApiException>(() => client.GetMailboxAssociationContextAsync(IntakeId, CorrelationId, TaskId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ProblemDetailsCanOmitContextOrCarryTypedMetadataOnlyStatus()
    {
        var old = Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetailsDetails>(
            """{"visibility":"metadata_only"}""").ShouldNotBeNull();
        old.Visibility.ShouldBe(ProblemDetailsDetailsVisibility.Metadata_only);
        old.MailboxAssociationContext.ShouldBeNull();
        Newtonsoft.Json.JsonConvert.SerializeObject(old).ShouldNotContain("mailboxAssociationContext");

        string context = Body("\"stale\"", 7, "\"wait-for-projection\"");
        var updated = Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetailsDetails>(
            $$"""{"visibility":"metadata_only","mailboxAssociationContext":{{context}}}""").ShouldNotBeNull();
        var details = updated.MailboxAssociationContext.ShouldNotBeNull();
        details.State.ShouldBe(MailboxAssociationContextState.Stale);
        details.SourceVersion.ShouldBe(7L);
        details.CorrelationId.ShouldBe(CorrelationId);
        details.NextSafeAction.ShouldBe(MailboxAssociationContextNextAction.WaitForProjection);
    }

    private static HttpClient NewHttpClient(HttpMessageHandler handler)
        => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://chatbot.test") };

    private static string Body(string stateJson, long? sourceVersion, string actionJson)
        => $$"""
            {
                "state": {{stateJson}},
                "sourceVersion": {{sourceVersion?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null"}},
                "correlationId": "{{CorrelationId}}",
                "nextSafeAction": {{actionJson}}
            }
            """;
}
