using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Authentication;

/// <summary>Checks the early denial boundary without registering any admission, dispatch or protected-read services.</summary>
public sealed class ChatBotApplicationBoundaryResultHandlerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeniedCommandRetainsItsSafeResponseWhenSeparateAttemptStoreIsUnavailable(bool available)
    {
        BoundaryAuditWriter audit = new();
        RecordingAttemptSink attempts = new(available);
        using ServiceProvider services = Services(audit, attempts: attempts);
        DefaultHttpContext context = Context(services);
        using MemoryStream body = new(Encoding.UTF8.GetBytes(
            """{"commandType":"RecordGovernedNote","commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","command":{"tenantId":"foreign-tenant-sentinel","resource":"protected-payload-sentinel"}}"""));
        context.Request.Body = body;

        await DenyAsync(context);

        AssertSafeMetadataDenial(context, audit, "RecordGovernedNote");
        string response = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        response.ShouldNotContain("protected-attempt-backend-sentinel");
        if (available)
        {
            ChatBotAttemptRecord record = attempts.Records.ShouldHaveSingleItem();
            record.Decision.ShouldBe(ChatBotAttemptKind.AuthorizationDenial);
            record.Outcome.ShouldBe("denied");
            record.Operation.ShouldBe("RecordGovernedNote");
            record.OperationId.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            record.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            record.TenantId.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            record.Scope.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            record.ActorId.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            record.EvidenceReferences.ShouldBe([ChatBotAttemptRecorder.Unavailable]);
            string serialized = JsonSerializer.Serialize(record);
            serialized.ShouldNotContain("foreign-tenant-sentinel");
            serialized.ShouldNotContain("protected-payload-sentinel");
        }
        else
        {
            attempts.Records.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task StalledMetadataReadMustExpireWithOneSafeFactAndTypedDenial()
    {
        // Like Kestrel's, the request token can be cancelled but never is here, so only the read deadline expires.
        using CancellationTokenSource live = new();
        BoundaryAuditWriter audit = new();
        using ServiceProvider services = Services(audit);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = live.Token;
        TaskCompletionSource<int> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken readToken = default;
        using BoundaryRequestBodyStream body = new(token =>
        {
            readToken = token;
            return pending.Task; // Deliberately ignores cancellation to exercise the bounded wait as well.
        });
        context.Request.Body = body;
        try
        {
            await DenyAsync(context).WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            readToken.IsCancellationRequested.ShouldBeTrue();
            context.RequestAborted.CanBeCanceled.ShouldBeTrue();
            context.RequestAborted.IsCancellationRequested.ShouldBeFalse();
            AssertSafeMetadataDenial(context, audit, AuditMetadata.UnknownCommandName);
        }
        finally
        {
            pending.TrySetResult(0);
        }
    }

    [Theory]
    [InlineData("transport")]
    [InlineData("framing")]
    [InlineData("invalid-data")]
    public async Task BodyTransportAndFramingFailureMustRetainOneSafeFactAndTypedDenial(string failureKind)
    {
        // Like Kestrel's, the request token can be cancelled but never is here, so the failure is not a request abort.
        using CancellationTokenSource live = new();
        BoundaryAuditWriter audit = new();
        using ServiceProvider services = Services(audit);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = live.Token;
        Exception failure = BodyReadFailure(failureKind);
        using BoundaryRequestBodyStream body = new(_ => Task.FromException<int>(failure));
        context.Request.Body = body;

        await DenyAsync(context).WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        context.RequestAborted.CanBeCanceled.ShouldBeTrue();
        context.RequestAborted.IsCancellationRequested.ShouldBeFalse();
        AssertSafeMetadataDenial(context, audit, AuditMetadata.UnknownCommandName);
    }

    [Theory]
    [InlineData("{\"commandType\":\"\\uD800\"}", "unknown_command", "application/json")]
    [InlineData("{\"commandType\":\"\\uDC00\"}", "unknown_command", "application/json")]
    [InlineData("{\"\\uD800\":\"x\",\"commandType\":\"RecordGovernedNote\"}", "unknown_command", "application/json")]
    [InlineData("{\"\\uDC00\":\"x\",\"commandType\":\"RecordGovernedNote\"}", "unknown_command", "application/json")]
    [InlineData("{\"commandType\":\"alice@example.com\"}", "unknown_command", "application/json")]
    [InlineData("{\"commandType\":\"AliceSmith\"}", "unknown_command", "application/json")]
    [InlineData("{\"commandType\":\"recordGovernedNote\"}", "unknown_command", "application/json")]
    [InlineData("{\"commandType\":\"RecordGovernedNote\"}", "RecordGovernedNote", "application/json")]
    [InlineData("{\"commandType\":\"RecordGovernedNote\"}", "unknown_command", "text/plain")]
    [InlineData("{\"commandType\":\"RecordGovernedNote\"}", "unknown_command", "application/vnd.chatbot+json")]
    public async Task MalformedStringsAndNoncanonicalMetadataMustNotDisclosePersonalData(string json, string expectedName, string contentType)
    {
        BoundaryAuditWriter audit = new();
        using ServiceProvider services = Services(audit);
        DefaultHttpContext context = Context(services);
        context.Request.ContentType = contentType;
        using MemoryStream body = new(Encoding.UTF8.GetBytes(json));
        context.Request.Body = body;

        await DenyAsync(context);

        AssertSafeMetadataDenial(context, audit, expectedName);
    }

    [Fact]
    public async Task RequestAbortedDuringMetadataReadMustPropagateWithoutAudit()
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        using CancellationTokenSource aborted = new();
        context.RequestAborted = aborted.Token;
        TaskCompletionSource<int> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using BoundaryRequestBodyStream body = new(_ =>
        {
            aborted.Cancel();
            return pending.Task;
        });
        context.Request.Body = body;
        try
        {
            OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => DenyAsync(context)
                .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
            exception.CancellationToken.ShouldBe(aborted.Token);
            audit.Facts.ShouldBeEmpty();
            context.Response.Body.Length.ShouldBe(0);
            failureCounter.Tenants.ShouldBeEmpty();
        }
        finally
        {
            pending.TrySetResult(0);
        }
    }

    [Fact]
    public async Task RequestAbortedAtMetadataEndOfStreamMustPropagateWithoutAuditResponseOrCounter()
    {
        using CancellationTokenSource aborted = new();
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = aborted.Token;
        using BoundaryRequestBodyStream body = new(_ =>
        {
            aborted.Cancel();
            return Task.FromResult(0);
        });
        context.Request.Body = body;

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => DenyAsync(context));

        exception.CancellationToken.ShouldBe(aborted.Token);
        context.Response.Body.Length.ShouldBe(0);
        audit.Facts.ShouldBeEmpty();
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("transport")]
    [InlineData("framing")]
    [InlineData("invalid-data")]
    public async Task RequestAbortedDuringFailedMetadataReadMustPropagateWithoutAuditResponseOrCounter(string failureKind)
    {
        using CancellationTokenSource aborted = new();
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = aborted.Token;
        Exception failure = BodyReadFailure(failureKind);
        using BoundaryRequestBodyStream body = new(_ =>
        {
            aborted.Cancel();
            return Task.FromException<int>(failure);
        });
        context.Request.Body = body;

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => DenyAsync(context)
            .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        exception.CancellationToken.ShouldBe(aborted.Token);
        audit.Facts.ShouldBeEmpty();
        context.Response.Body.Length.ShouldBe(0);
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedDeniedBodyMustStayBoundedWithOrWithoutContentLength(bool declaredLength)
    {
        BoundaryAuditWriter audit = new();
        using ServiceProvider services = Services(audit);
        DefaultHttpContext context = Context(services);
        using MemoryStream body = new(Encoding.UTF8.GetBytes("{\"commandType\":\"RecordGovernedNote\",\"command\":\"" + new string('x', 32 * 1024) + "\"}"));
        context.Request.Body = body;
        context.Request.ContentLength = declaredLength ? body.Length : null;

        await DenyAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        audit.Facts.ShouldHaveSingleItem().CommandType.ShouldBe(AuditMetadata.UnknownCommandName);
        body.Position.ShouldBe(declaredLength ? 0 : (16 * 1024) + 1);
    }

    [Fact]
    public async Task CancelledDenialMustPropagateCancellationWithoutAuditOrEndpointEffects()
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        context.RequestAborted = cancelled.Token;

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => DenyAsync(context));

        exception.CancellationToken.ShouldBe(cancelled.Token);
        audit.Facts.ShouldBeEmpty();
        context.Response.Body.Length.ShouldBe(0);
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("cancellation")]
    [InlineData("transport")]
    public async Task RequestAbortedDuringAuditWriteMustPropagateWithoutResponseOrCounter(string failureKind)
    {
        using CancellationTokenSource aborted = new();
        Exception failure = failureKind == "transport"
            ? new IOException("restricted-audit-transport")
            : new OperationCanceledException(aborted.Token);
        BoundaryAuditWriter audit = new(failure, aborted.Cancel);
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = aborted.Token;

        OperationCanceledException exception = await Should.ThrowAsync<OperationCanceledException>(() => DenyAsync(context));

        // The write ran and the caller aborted inside it, so nothing may be written to the aborted response.
        exception.CancellationToken.ShouldBe(aborted.Token);
        _ = audit.Facts.ShouldHaveSingleItem();
        context.Response.StatusCode.ShouldNotBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Body.Length.ShouldBe(0);
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public async Task MissingAuditWriterMustFailAsHostMisconfigurationRatherThanTypedOutage()
    {
        using ServiceProvider services = Services(audit: null);
        DefaultHttpContext context = Context(services);

        InvalidOperationException exception = await Should.ThrowAsync<InvalidOperationException>(() => DenyAsync(context));

        exception.Message.ShouldContain(nameof(IAuditWriter));
        context.Response.StatusCode.ShouldNotBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Body.Length.ShouldBe(0);
    }

    [Theory]
    [InlineData("backend")]
    [InlineData("store-cancellation")]
    [InlineData("store-timeout")]
    public async Task AuditBackendFailureMustAnswerTypedDependencyUnavailableWithoutRetryOrEndpointEffects(string failureKind)
    {
        // A store that raises its own cancellation while the request is still live is an audit outage, not a request
        // abort, whether the cancellation is bare or a client timeout on the store's own, already cancelled token. Like
        // Kestrel's, the request token can be cancelled but never is here.
        using CancellationTokenSource live = new();
        BoundaryAuditWriter audit = new(failureKind switch
        {
            "store-cancellation" => new OperationCanceledException("restricted-audit-backend"),
            "store-timeout" => new TaskCanceledException("restricted-audit-backend", new TimeoutException(), new CancellationToken(canceled: true)),
            _ => new InvalidOperationException("restricted-audit-backend"),
        });
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.RequestAborted = live.Token;

        await DenyAsync(context);

        context.RequestAborted.CanBeCanceled.ShouldBeTrue();
        context.RequestAborted.IsCancellationRequested.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        // Only the typed 401 names the bearer scheme; a dependency outage is not a challenge.
        context.Response.Headers.ContainsKey("WWW-Authenticate").ShouldBeFalse();
        ChatBotAuthorizationFailureAuditFact fact = audit.Facts.ShouldHaveSingleItem();
        string response = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        using JsonDocument problem = JsonDocument.Parse(response);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeTrue();
        problem.RootElement.GetProperty("correlationId").GetString().ShouldBe(fact.CorrelationId);
        context.Response.Headers["X-Correlation-Id"].ToString().ShouldBe(fact.CorrelationId);
        response.ShouldNotContain("restricted-audit-backend");
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public async Task RecordedDenialMustFeedTheFailureCounterWithTheFactTenant()
    {
        // The production sliding-window counter prunes against the server clock, so a default or stale feed
        // timestamp would yield no reading (or throw) instead of this one.
        DateTimeOffset now = new(2026, 3, 14, 9, 26, 53, TimeSpan.Zero);
        WormAuditTestData.FixedClock clock = new(now);
        BoundaryAuditWriter audit = new();
        InMemoryAuthorizationFailureCounter failureCounter = new(clock);
        using ServiceProvider services = Services(audit, failureCounter, clock);
        DefaultHttpContext context = Context(services);

        await DenyAsync(context);

        AssertSafeMetadataDenial(context, audit, AuditMetadata.UnknownCommandName);
        failureCounter.ReadAndReset().ShouldHaveSingleItem()
            .ShouldBe(new AuthorizationFailureReading(audit.Facts.ShouldHaveSingleItem().TenantId, 1, now));
    }

    [Theory]
    [InlineData("/api/v1/operations/{operationId}", "GET")]
    [InlineData("/api/v1/commands", "GET")]
    [InlineData("/api/v1/operations/{operationId}", "POST")]
    public async Task DeniedNonCommandSubmissionMustNotCreateAuditFactOrCounter(string route, string method)
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services, route);
        context.Request.Method = method;

        await DenyAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        audit.Facts.ShouldBeEmpty();
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("null-endpoint", false)]
    [InlineData("null-endpoint", true)]
    [InlineData("other-policy", false)]
    [InlineData("other-policy", true)]
    public async Task NonBoundaryEndpointMustKeepTheFrameworkResultWithoutAuditCounterOrTypedBody(string endpoint, bool forbid)
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        BoundaryAuthenticationService authentication = new();
        using ServiceProvider services = Services(audit, failureCounter, authentication: authentication);
        DefaultHttpContext context = Context(services);
        context.SetEndpoint(endpoint == "null-endpoint" ? null : new RouteEndpoint(
            _ => throw new InvalidOperationException("Denied endpoint must not execute."), RoutePatternFactory.Parse("/api/v1/commands"), 0,
            new EndpointMetadataCollection(new AuthorizeAttribute("synthetic-other-policy")), "other-policy-test"));

        await DenyAsync(context, forbid ? PolicyAuthorizationResult.Forbid() : PolicyAuthorizationResult.Challenge());

        authentication.Challenges.ShouldBe(forbid ? 0 : 1);
        authentication.Forbids.ShouldBe(forbid ? 1 : 0);
        context.Response.StatusCode.ShouldBe(forbid ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized);
        audit.Facts.ShouldBeEmpty();
        failureCounter.Tenants.ShouldBeEmpty();
        context.Response.Body.Length.ShouldBe(0);
        context.Response.Headers.ContainsKey("X-Correlation-Id").ShouldBeFalse();
        context.Response.Headers.ContainsKey("WWW-Authenticate").ShouldBeFalse();
    }

    [Fact]
    public async Task ForbiddenDenialMustNotAdvertiseABearerChallenge()
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.User = TrustedAuthorityFixture.Principal(actorClass: "service");

        await DenyAsync(context, PolicyAuthorizationResult.Forbid());

        context.Response.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
        context.Response.Headers.ContainsKey("WWW-Authenticate").ShouldBeFalse();
        ChatBotAuthorizationFailureAuditFact fact = audit.Facts.ShouldHaveSingleItem();
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthorizationDenied);
        fact.TenantId.ShouldBe("tenant-alpha");
        fact.ActorId.ShouldBe("actor-alpha");
        failureCounter.Tenants.ShouldBe([fact.TenantId]);
    }

    [Fact]
    public async Task ChallengeMustSuppressAnAuthenticatedPrincipalAttachedUpstream()
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        context.User = TrustedAuthorityFixture.Principal();

        await DenyAsync(context, PolicyAuthorizationResult.Challenge());

        AssertSafeMetadataDenial(context, audit, AuditMetadata.UnknownCommandName);
        failureCounter.Tenants.ShouldBe(["unavailable"]);
    }

    [Fact]
    public async Task SuccessfulAuthorizationMustInvokeNextWithoutAuditOrCounter()
    {
        BoundaryAuditWriter audit = new();
        BoundaryAuthorizationFailureCounter failureCounter = new();
        using ServiceProvider services = Services(audit, failureCounter);
        DefaultHttpContext context = Context(services);
        int nextCalls = 0;

        await new ChatBotApplicationBoundaryResultHandler().HandleAsync(current =>
        {
            current.ShouldBeSameAs(context);
            nextCalls++;
            current.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, context, new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(), PolicyAuthorizationResult.Success());

        nextCalls.ShouldBe(1);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status204NoContent);
        context.Response.Body.Length.ShouldBe(0);
        audit.Facts.ShouldBeEmpty();
        failureCounter.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public async Task EmptyDeniedBodyMustRecordUnknownMetadataWithoutParsing()
    {
        BoundaryAuditWriter audit = new();
        using ServiceProvider services = Services(audit);
        DefaultHttpContext context = Context(services);
        using MemoryStream body = new(Array.Empty<byte>());
        context.Request.Body = body;

        await DenyAsync(context);

        AssertSafeMetadataDenial(context, audit, AuditMetadata.UnknownCommandName);
    }

    private static Exception BodyReadFailure(string failureKind)
        => failureKind switch
        {
            "transport" => new IOException("restricted-body-transport"),
            "framing" => new BadHttpRequestException("restricted-body-framing", StatusCodes.Status400BadRequest),
            "invalid-data" => new InvalidDataException("restricted-body-data"),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind), failureKind, "Unknown body read failure."),
        };

    private static ServiceProvider Services(
        BoundaryAuditWriter? audit,
        IAuthorizationFailureCounter? failureCounter = null,
        ISystemClock? clock = null,
        Microsoft.AspNetCore.Authentication.IAuthenticationService? authentication = null,
        IChatBotAttemptSink? attempts = null)
    {
        IServiceCollection services = new ServiceCollection().AddLogging()
            .AddSingleton<IChatBotProblemDetailsFactory>(new ChatBotProblemDetailsFactory(new CoarseUserFacingRedactionStage(), new InMemoryUserFacingMessageTelemetry()));
        if (authentication is not null)
        {
            _ = services.AddSingleton(authentication);
        }

        if (audit is not null)
        {
            _ = services.AddSingleton<IAuditWriter>(audit);
        }

        if (failureCounter is not null)
        {
            _ = services.AddSingleton<IAuthorizationFailureCounter>(failureCounter).AddSingleton<ISystemClock>(clock ?? new SystemClock());
        }

        if (attempts is not null)
        {
            _ = services.AddSingleton(new ChatBotAttemptRecorder(clock ?? new SystemClock(), attempts));
        }
        return services.BuildServiceProvider();
    }

    private static void AssertSafeMetadataDenial(DefaultHttpContext context, BoundaryAuditWriter audit, string expectedName)
    {
        context.Response.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        context.Response.Headers.WWWAuthenticate.ToString().ShouldBe("Bearer");
        ChatBotAuthorizationFailureAuditFact fact = audit.Facts.ShouldHaveSingleItem();
        fact.CommandType.ShouldBe(expectedName);
        fact.TenantId.ShouldBe("unavailable");
        fact.ActorId.ShouldBe("anonymous");
        fact.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        string response = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        using JsonDocument problem = JsonDocument.Parse(response);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(ChatBotAuthorizationReasonCodes.AuthenticationDenied);
        problem.RootElement.GetProperty("correlationId").GetString().ShouldBe(fact.CorrelationId);
        context.Response.Headers["X-Correlation-Id"].ToString().ShouldBe(fact.CorrelationId);
        string output = response + JsonSerializer.Serialize(fact);
        foreach (string sentinel in new[] { "alice@example.com", "AliceSmith", "restricted-body", "\\uD800", "\\uDC00" })
        {
            output.ShouldNotContain(sentinel);
        }
    }

    private static DefaultHttpContext Context(IServiceProvider services, string route = "/api/v1/commands")
    {
        DefaultHttpContext context = new() { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream("{}"u8.ToArray());
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(new RouteEndpoint(_ => throw new InvalidOperationException("Denied endpoint must not execute."),
            RoutePatternFactory.Parse(route), 0,
            new EndpointMetadataCollection(new AuthorizeAttribute(ChatBotApplicationBoundaryPolicy.Name)), "boundary-test"));
        return context;
    }

    private static Task DenyAsync(HttpContext context)
        => DenyAsync(context, PolicyAuthorizationResult.Challenge());

    private static Task DenyAsync(HttpContext context, PolicyAuthorizationResult result)
        => new ChatBotApplicationBoundaryResultHandler().HandleAsync(
            _ => throw new InvalidOperationException("Denied request must not advance."), context,
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(), result);
}
