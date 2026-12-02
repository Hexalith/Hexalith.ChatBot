using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Tests.Authentication;

using Microsoft.AspNetCore.Http;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

public sealed class CommandOperationConcurrencyAdapterTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("123")]
    [InlineData("{\"expectedRevision\":9223372036854775808}")]
    [InlineData("null")]
    [InlineData("{\"expectedRevision\":null}")]
    [InlineData("{\"expectedRevision\":-1}")]
    [InlineData("{\"expectedRevision\":1.2}")]
    [InlineData("{\"expectedRevision\":\"0\"}")]
    [InlineData("{\"expectedRevision\":0,\"expectedRevision\":1}")]
    [InlineData("{\"expectedRevision\":0,\"decisionSlotId\":\"\"}")]
    [InlineData("{\"expectedRevision\":0,\"syntheticEnabled\":true}")]
    public async Task MissingMalformedOrNegativeCanonicalGuardShouldRejectBeforeAdmission(string guard)
    {
        DefaultHttpContext context = Context(guard);
        var parsed = await CommandSubmissionContractAdapter.ReadAsync(context, TestContext.Current.CancellationToken);
        parsed.Request.ShouldBeNull();
        parsed.Origin.ShouldBeNull();
    }

    [Theory]
    [InlineData("null", "{\"expectedRevision\":0}")]
    [InlineData("{\"expectedRevision\":-1}", "{\"expectedRevision\":0}")]
    [InlineData("{\"expectedRevision\":0}", "null")]
    [InlineData("{\"expectedRevision\":0}", "{\"expectedRevision\":-1}")]
    [InlineData("{\"expectedRevision\":0}", "{\"expectedRevision\":1}")]
    [InlineData("{\"expectedRevision\":0}", "{\"expectedRevision\":0}")]
    public async Task DuplicateRootCanonicalGuardsShouldRejectBeforeAdmission(string first, string second)
    {
        DefaultHttpContext context = Context(first + ",\"concurrency\":" + second);
        var parsed = await CommandSubmissionContractAdapter.ReadAsync(context, TestContext.Current.CancellationToken);
        parsed.Request.ShouldBeNull();
        parsed.Origin.ShouldBeNull();
    }

    [Theory]
    [InlineData("\"decision slot\"")]
    [InlineData("\"decision/slot\"")]
    [InlineData("241-characters")]
    [InlineData("1")]
    [InlineData("null")]
    public async Task CanonicalDecisionSlotShouldRejectTokensOutsidePublishedBounds(string slot)
    {
        string token = slot == "241-characters" ? JsonSerializer.Serialize(new string('x', 241)) : slot;
        var parsed = await CommandSubmissionContractAdapter.ReadAsync(Context("{\"expectedRevision\":0,\"decisionSlotId\":" + token + "}"), TestContext.Current.CancellationToken);
        parsed.Request.ShouldBeNull();
        parsed.Origin.ShouldBeNull();
    }

    [Fact]
    public async Task CanonicalZeroRevisionShouldParseAndOmittingWholeGuardShouldPreserveLegacyDecoding()
    {
        var canonical = await CommandSubmissionContractAdapter.ReadAsync(Context("{\"expectedRevision\":0,\"decisionSlotId\":\"decision:alpha\"}"), TestContext.Current.CancellationToken);
        canonical.Request.ShouldNotBeNull().Concurrency.ShouldNotBeNull().ExpectedRevision.ShouldBe(0);
        canonical.Request!.Concurrency!.DecisionSlotId.ShouldBe("decision:alpha");
        var legacy = await CommandSubmissionContractAdapter.ReadAsync(Context(null), TestContext.Current.CancellationToken);
        legacy.Request.ShouldNotBeNull().Concurrency.ShouldBeNull();
    }

    /// <summary>A decision slot is optional across the published nonnegative Int64 range.</summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    public async Task CanonicalRevisionShouldParseWithoutADecisionSlot(long revision)
    {
        var parsed = await CommandSubmissionContractAdapter.ReadAsync(
            Context(JsonSerializer.Serialize(new { expectedRevision = revision })), TestContext.Current.CancellationToken);

        var concurrency = parsed.Request.ShouldNotBeNull().Concurrency.ShouldNotBeNull();
        concurrency.ExpectedRevision.ShouldBe(revision);
        concurrency.DecisionSlotId.ShouldBeNull();
        parsed.Origin.ShouldBe("ui");
    }

    [Fact]
    public async Task CanonicalDecisionSlotShouldAcceptMaximumLengthIncludingAllAllowedCharacterKinds()
    {
        string slot = "Az0:._-".PadRight(240, 'x');
        DefaultHttpContext context = Context(JsonSerializer.Serialize(new { expectedRevision = 0, decisionSlotId = slot }));

        var parsed = await CommandSubmissionContractAdapter.ReadAsync(context, TestContext.Current.CancellationToken);

        parsed.Request.ShouldNotBeNull().Concurrency.ShouldNotBeNull().DecisionSlotId.ShouldBe(slot);
    }

    [Fact]
    public async Task DisposedRequestBodyShouldPropagateInsteadOfReturningContractValidationFailure()
    {
        DefaultHttpContext context = new();
        context.Request.ContentType = "application/json";
        MemoryStream disposed = new(Encoding.UTF8.GetBytes("{}"));
        disposed.Dispose();
        context.Request.Body = disposed;

        await Should.ThrowAsync<ObjectDisposedException>(
            () => CommandSubmissionContractAdapter.ReadAsync(context, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RequestBodyReadFailureShouldPropagateInsteadOfReturningContractValidationFailure()
    {
        InvalidOperationException failure = new("The request body transport failed.");
        using BoundaryRequestBodyStream body = new(_ => Task.FromException<int>(failure));
        DefaultHttpContext context = new();
        context.Request.ContentType = "application/json";
        context.Request.Body = body;

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => CommandSubmissionContractAdapter.ReadAsync(context, TestContext.Current.CancellationToken));
        thrown.ShouldBeSameAs(failure);
    }

    private static DefaultHttpContext Context(string? concurrency)
    {
        string body = "{\"commandId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAV\",\"commandType\":\"RecordGovernedNote\",\"command\":{\"noteId\":\"01ARZ3NDEKTSV4RRFFQ69G5FAX\"},\"origin\":\"ui\",\"requestSchemaVersion\":\"v1\"" +
            (concurrency is null ? "}" : ",\"concurrency\":" + concurrency + "}");
        DefaultHttpContext context = new();
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return context;
    }
}
