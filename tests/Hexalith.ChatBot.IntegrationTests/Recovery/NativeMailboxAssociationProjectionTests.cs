using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Dapr.Client;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Correlation;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.DomainService;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests.Recovery;

/// <summary>Disposable two-tenant qualification. It cannot grant product A6/store permission.</summary>
public sealed class NativeMailboxAssociationProjectionTests(ITestOutputHelper output)
{
    private const string Alpha = "qualification-alpha";
    private const string Beta = "qualification-beta";
    private const string Intake = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string Message = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
    private const string UnknownIntake = "01ARZ3NDEKTSV4RRFFQ69G5FBG";
    private const string TestIssuer = "mailbox-association-test-issuer";
    private const string Correlation = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset _time = new(2026, 12, 8, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task RebuildsFromPersistedCapturesWithoutChangingEitherSourceOrTheOtherTenant()
    {
        string? alphaGrpc = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_DAPR_GRPC");
        string? betaGrpc = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_BETA_DAPR_GRPC");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(alphaGrpc) || string.IsNullOrWhiteSpace(betaGrpc), "Run the disposable native mailbox association script.");
        string channelToken = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_TOKEN").ShouldNotBeNull();
        string appPort = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_MAILBOX_ASSOCIATION_ALPHA_APP_PORT").ShouldNotBeNull();
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        CancellationToken token = deadline.Token;
        using DaprClient alphaDapr = new DaprClientBuilder().UseGrpcEndpoint(alphaGrpc!).Build();
        using DaprClient betaDapr = new DaprClientBuilder().UseGrpcEndpoint(betaGrpc!).Build();
        var alpha = new MailboxAssociationProjectionBinding(Alpha, $"mailbox-association-{Alpha}");
        var beta = new MailboxAssociationProjectionBinding(Beta, $"mailbox-association-{Beta}");
        var alphaStore = new DaprReadModelStore(alphaDapr);
        var betaStore = new DaprReadModelStore(betaDapr);
        NativeMailboxAssociationFixtureSource alphaSource = new(alphaStore, alpha, Intake);
        NativeMailboxAssociationFixtureSource betaSource = new(betaStore, beta, Intake);
        MailboxMessageIntakeCaptured alphaCapture = Capture("alpha");
        MailboxMessageIntakeCaptured betaCapture = Capture("beta");
        ProjectionEventDto[] alphaEvents = Events(alphaCapture);
        ProjectionEventDto[] betaEvents = Events(betaCapture);

        await alphaSource.SeedAsync(alphaEvents, token);
        await betaSource.SeedAsync(betaEvents, token);
        ReadModelEntry<ProjectionEventDto[]> alphaSourceBefore = await alphaSource.ReadPersistedAsync(token);
        ReadModelEntry<ProjectionEventDto[]> betaSourceBefore = await betaSource.ReadPersistedAsync(token);
        string immutableAlpha = Digest(alphaSourceBefore.Value.ShouldNotBeNull());
        string immutableBeta = Digest(betaSourceBefore.Value.ShouldNotBeNull());

        // Participant resolution uses the exact native capture path and not the derived context.
        var alphaCaptureReader = new MailboxAssociationSourceReader(alphaSource);
        var betaCaptureReader = new MailboxAssociationSourceReader(betaSource);
        var alphaExact = (await alphaCaptureReader.ReadSourceRecordAsync(Alpha, Intake, token)).ShouldNotBeNull();
        var betaExact = (await betaCaptureReader.ReadSourceRecordAsync(Beta, Intake, token)).ShouldNotBeNull();
        alphaExact.Record.Sender.ShouldBe(alphaCapture.Sender);
        betaExact.Record.Sender.ShouldBe(betaCapture.Sender);
        alphaExact.Record.Recipients.ShouldBe(alphaCapture.Recipients);
        betaExact.Record.Recipients.ShouldBe(betaCapture.Recipients);
        alphaExact.Sequence.ShouldBe(alphaEvents[1].SequenceNumber);
        betaExact.Sequence.ShouldBe(betaEvents[1].SequenceNumber);
        alphaExact.Fingerprint.ShouldBe(Hexalith.EventStore.Client.Subscriptions.EventStorePayloadFingerprint.Compute(alphaEvents[1].Payload));
        betaExact.Fingerprint.ShouldBe(Hexalith.EventStore.Client.Subscriptions.EventStorePayloadFingerprint.Compute(betaEvents[1].Payload));
        alphaExact.Fingerprint.ShouldNotBe(betaExact.Fingerprint);
        (await alphaCaptureReader.ReadSourceRecordAsync(Beta, Intake, token)).ShouldBeNull();
        (await betaCaptureReader.ReadSourceRecordAsync(Alpha, Intake, token)).ShouldBeNull();

        // The baseline is independently stamped directly from the pinned input, not materialized by the fold.
        MailboxAssociationContextView alphaExpected = Baseline(Alpha, alphaCapture, alphaEvents[1]);
        MailboxAssociationContextView betaExpected = Baseline(Beta, betaCapture, betaEvents[1]);
        await alphaStore.SaveAsync(alpha.StoreName, "independent-baseline", alphaExpected, token);
        await betaStore.SaveAsync(beta.StoreName, beta.Key(Intake), betaExpected, token);
        ReadModelEntry<MailboxAssociationContextView> betaBefore = await betaStore.GetAsync<MailboxAssociationContextView>(beta.StoreName, beta.Key(Intake), token);
        ReadModelEntry<MailboxAssociationContextView> baseline = await alphaStore.GetAsync<MailboxAssociationContextView>(alpha.StoreName, "independent-baseline", token);
        baseline.Value.ShouldBe(alphaExpected);

        NativeMailboxAssociationRecordingPublisher notifications = new(Alpha, Correlation);
        string signingKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using WebApplication app = TestHost(alpha, alphaDapr, alphaStore, alphaSource, notifications, channelToken, appPort, signingKey);
        await app.StartAsync(token);
        using HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{appPort}") };
        await VerifyTopicBoundaryAsync(http, alpha, beta, alphaEvents[1], alphaEvents[2], channelToken, token);
        (await alphaStore.GetAsync<MailboxAssociationContextView>(alpha.StoreName, alpha.Key(Intake), token)).Value.ShouldBeNull();
        notifications.Count.ShouldBe(0);
        await PublishUntilSubscribedAsync(alphaDapr, alpha, alphaEvents[1], notifications.Delivered, token);

        // An identical callback cannot nudge the UI again after the real broker delivery.
        await VerifyTopicBoundaryAsync(http, alpha, beta, alphaEvents[1], alphaEvents[2], channelToken, token, includePositive: true);
        notifications.Count.ShouldBe(1);
        ReadModelEntry<MailboxAssociationContextView> delivered = await alphaStore.GetAsync<MailboxAssociationContextView>(alpha.StoreName, alpha.Key(Intake), token);
        delivered.Value.ShouldBe(alphaExpected);
        (await alphaStore.TryEraseAsync(alpha.StoreName, alpha.Key(Intake), delivered.ETag.ShouldNotBeNull(), token)).ShouldBeTrue();

        using IServiceScope requestScope = app.Services.CreateScope();
        MailboxAssociationContextReader statuses = requestScope.ServiceProvider.GetRequiredService<MailboxAssociationContextReader>();
        (await statuses.ReadAsync(Alpha, Intake, Correlation, token)).Status!.State.ShouldBe(MailboxAssociationContextState.Missing);
        ProjectionDispatchRequest dispatch = Dispatch(alpha, alphaEvents);

        long start = Stopwatch.GetTimestamp();
        ProjectionDispatchResponse? result = null;
        try
        {
            result = await DomainProjectionDispatcher.RebuildAsync(requestScope.ServiceProvider, dispatch,
                new ProjectionDispatchOptions(), new DomainProjectionIdentityOptions { AppId = Alpha, ServiceVersion = "v1" }, token);
        }
        finally
        {
            if (result is null)
            {
                output.WriteLine($"dataset=mailbox-association-v1 source-count=2 rebuilt-count=unknown verdict={ProjectionRebuildVerdicts.Unmeasurable} elapsed-ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3} within-target=unmeasurable product-qualification=blocked");
            }
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        bool measured = result.Outcomes.Single().Status is ProjectionDispatchStatus.Completed or ProjectionDispatchStatus.AlreadyCompleted;
        MailboxAssociationContextView? rebuilt = (await alphaStore.GetAsync<MailboxAssociationContextView>(alpha.StoreName, alpha.Key(Intake), token)).Value;
        ProjectionResourceDigest[] before = [ProjectionResourceDigest.Create(Intake, Digest(baseline.Value!))];
        string verdict = measured && rebuilt is not null
            ? ProjectionRebuildEquivalenceEvaluator.Evaluate(before, [ProjectionResourceDigest.Create(Intake, Digest(rebuilt))], baseline.Value!.SchemaVersion, rebuilt.SchemaVersion)
            : ProjectionRebuildVerdicts.Unmeasurable;
        bool withinTarget = measured && elapsed <= RecoveryTargets.MaxRto;
        output.WriteLine($"dataset=mailbox-association-v1 source-count=2 rebuilt-count={(rebuilt is null ? 0 : 1)} verdict={verdict} elapsed-ms={elapsed.TotalMilliseconds:F3} within-target={withinTarget} product-qualification=blocked");
        verdict.ShouldBe(ProjectionRebuildVerdicts.Equivalent);
        withinTarget.ShouldBeTrue();
        rebuilt!.SourceVersion.ShouldBe(2); // Not the owner head of three.
        (await statuses.ReadAsync(Alpha, Intake, Correlation, token)).Status!.State.ShouldBe(MailboxAssociationContextState.Current);
        await VerifyPointQueryAsync(http, signingKey, token);

        // Source and control tenant bytes and ETags are unchanged, including unrelated retained events.
        ReadModelEntry<ProjectionEventDto[]> alphaSourceAfter = await alphaSource.ReadPersistedAsync(token);
        ReadModelEntry<ProjectionEventDto[]> betaSourceAfter = await betaSource.ReadPersistedAsync(token);
        alphaSourceAfter.ETag.ShouldBe(alphaSourceBefore.ETag);
        betaSourceAfter.ETag.ShouldBe(betaSourceBefore.ETag);
        Digest(alphaSourceAfter.Value!).ShouldBe(immutableAlpha);
        Digest(betaSourceAfter.Value!).ShouldBe(immutableBeta);
        (await betaStore.GetAsync<MailboxAssociationContextView>(beta.StoreName, beta.Key(Intake), token)).ShouldBe(betaBefore);
        notifications.Count.ShouldBe(1); // No duplicate/failure/rebuild-preparation nudge.
        await app.StopAsync(token);
    }

    private static WebApplication TestHost(MailboxAssociationProjectionBinding binding, DaprClient daprClient, DaprReadModelStore store,
        NativeMailboxAssociationFixtureSource source, NativeMailboxAssociationRecordingPublisher notifications, string channelToken, string appPort, string signingKey)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls($"http://0.0.0.0:{appPort}");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration["APP_API_TOKEN"] = channelToken;
        builder.Configuration["Authentication:JwtBearer:SigningKey"] = signingKey;
        builder.Configuration["Authentication:JwtBearer:Issuer"] = TestIssuer;
        builder.Configuration["Authentication:JwtBearer:Audience"] = binding.TenantId;
        builder.Configuration["Authentication:JwtBearer:AllowedAlgorithms:0"] = "HS256";
        builder.Configuration["Authentication:JwtBearer:AllowInsecureSymmetricKey"] = "true";
        builder.Services.AddOptions<DomainProjectionIdentityOptions>().Configure(options =>
        {
            options.AppId = binding.TenantId;
            options.ServiceVersion = "v1";
        });
        builder.AddEventStoreDomainService(typeof(NativeMailboxAssociationProjectionTests).Assembly);
        builder.AddEventStoreDomainTelemetry(MailboxAssociationProjectionBinding.Domain);
        MailboxAssociationContextSubscription.Register(builder, binding);
        builder.Services.AddChatBotApplicationBoundaryPolicy();
        builder.Services.AddChatBotCommandGateway(builder.Configuration);
        builder.Services.AddChatBotJwtAuthentication(builder.Configuration);
        builder.Services.AddSingleton<DaprClient>(daprClient);
        builder.Services.AddSingleton<IChatBotOwnerAuthorityProvider>(new NativeMailboxAssociationOwnerAuthority(binding.TenantId, Intake));
        builder.Services.AddScoped<IDomainQueryHandler, MailboxAssociationContextQueryHandler>();
        builder.Services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey, source);
        builder.Services.AddSingleton<IReadModelStore>(store);
        builder.Services.AddSingleton<IReadModelBatchStore>(store);
        builder.Services.AddSingleton<IMailboxAssociationChangePublisher>(notifications);
        builder.Services.AddScoped<IAsyncDomainProjectionHandler, MailboxAssociationContextProjection>();
        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseChatBotCorrelation();
        app.UseEventStoreDomainService();
        app.MapChatBotCompatibilityEndpoints();
        return app;
    }

    private static async Task VerifyPointQueryAsync(HttpClient client, string signingKey, CancellationToken token)
    {
        (HttpStatusCode status, string payload) = await GetAsync(Intake, Alpha).ConfigureAwait(false);
        status.ShouldBe(HttpStatusCode.OK, payload);
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement point = document.RootElement;
        point.EnumerateObject().Select(static item => item.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["correlationId", "nextSafeAction", "sourceVersion", "state"]);
        point.GetProperty("state").GetString().ShouldBe("current");
        point.GetProperty("sourceVersion").GetInt64().ShouldBe(2);
        point.GetProperty("correlationId").GetString().ShouldBe(Correlation);
        point.GetProperty("nextSafeAction").GetString().ShouldBe("none");

        (HttpStatusCode Status, string Payload) foreign = await GetAsync(Intake, Beta).ConfigureAwait(false);
        foreign.Status.ShouldBe(HttpStatusCode.Forbidden);
        foreign.ShouldBe(await GetAsync(UnknownIntake, Beta).ConfigureAwait(false));
        foreign.Payload.ShouldNotContain(Intake);
        foreign.Payload.ShouldNotContain(Alpha);

        async Task<(HttpStatusCode Status, string Payload)> GetAsync(string intake, string tenant)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/mailbox-sources/{intake}/association-context");
            string bearer = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = TestIssuer,
                Audience = Alpha,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256),
                Expires = DateTime.UtcNow.AddMinutes(5),
                Claims = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["sub"] = $"actor-{tenant}",
                    ["eventstore:tenant"] = tenant,
                    ["chatbot:actor-type"] = "human",
                },
            });
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            request.Headers.Add("X-Correlation-Id", Correlation);
            request.Headers.Add("X-Hexalith-Task-Id", Correlation);
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(false);
            response.Headers.GetValues("X-Correlation-Id").ShouldHaveSingleItem().ShouldBe(Correlation);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        }
    }

    private static async Task VerifyTopicBoundaryAsync(HttpClient client, MailboxAssociationProjectionBinding owner,
        MailboxAssociationProjectionBinding foreign, ProjectionEventDto capture, ProjectionEventDto delayedCapture,
        string channelToken, CancellationToken token, bool includePositive = false)
    {
        await DeliverAsync(owner.Topic, owner.PubSubName, owner.TenantId, null, HttpStatusCode.Unauthorized).ConfigureAwait(false);
        await DeliverAsync(foreign.Topic, owner.PubSubName, owner.TenantId, channelToken, HttpStatusCode.ServiceUnavailable).ConfigureAwait(false);
        await DeliverAsync(owner.Topic, foreign.PubSubName, owner.TenantId, channelToken, HttpStatusCode.ServiceUnavailable).ConfigureAwait(false);
        await DeliverAsync(owner.Topic, owner.PubSubName, foreign.TenantId, channelToken, HttpStatusCode.InternalServerError,
            capture with { MessageId = "01ARZ3NDEKTSV4RRFFQ69G5FB4" }).ConfigureAwait(false);
        if (includePositive)
        {
            await DeliverAsync(owner.Topic, owner.PubSubName, owner.TenantId, channelToken, HttpStatusCode.ServiceUnavailable,
                capture with { Payload = [.. capture.Payload, (byte)' '] }).ConfigureAwait(false);
            await DeliverAsync(owner.Topic, owner.PubSubName, owner.TenantId, channelToken, HttpStatusCode.OK, waitForMarker: true).ConfigureAwait(false);
        }
        else
        {
            // Same committed delayed event and message ID, differing only in raw JSON bytes. The SDK fences the
            // attempted fingerprint, so use a separate committed event to leave the broker happy path independently observable.
            await DeliverAsync(owner.Topic, owner.PubSubName, owner.TenantId, channelToken, HttpStatusCode.InternalServerError,
                delayedCapture with { Payload = [.. delayedCapture.Payload, (byte)' '] }).ConfigureAwait(false);
            await DeliverAsync(owner.Topic, owner.PubSubName, owner.TenantId, channelToken, HttpStatusCode.ServiceUnavailable, includeMetadata: false).ConfigureAwait(false);
        }

        async Task DeliverAsync(string topic, string component, string eventTenant, string? auth, HttpStatusCode status,
            ProjectionEventDto? delivered = null, bool includeMetadata = true, bool waitForMarker = false)
        {
            EventStoreDomainEventEnvelope envelope = DeliveryData(eventTenant, delivered ?? capture);
            for (int attempt = 0; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, MailboxAssociationContextSubscription.Route)
                {
                    Content = includeMetadata ? JsonContent.Create(new
                    {
                        specversion = "1.0", id = envelope.MessageId, source = $"hexalith-eventstore/{eventTenant}/chatbot",
                        topic, pubsubname = component, type = envelope.EventTypeName, data = envelope,
                    }, mediaType: new MediaTypeHeaderValue("application/cloudevents+json")) : JsonContent.Create(envelope),
                };
                if (auth is not null) { request.Headers.Add("dapr-api-token", auth); }
                using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(false);
                if (!waitForMarker || attempt >= 10 || response.StatusCode != HttpStatusCode.InternalServerError)
                {
                    response.StatusCode.ShouldBe(status);
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), token).ConfigureAwait(false);
            }
        }
    }

    private static EventStoreDomainEventEnvelope DeliveryData(string tenant, ProjectionEventDto capture)
        => new(capture.MessageId!, Intake, tenant, capture.EventTypeName, capture.SequenceNumber,
            capture.Timestamp, capture.CorrelationId, capture.SerializationFormat, capture.Payload) { Domain = MailboxAssociationProjectionBinding.Domain };

    private static async Task PublishUntilSubscribedAsync(DaprClient client, MailboxAssociationProjectionBinding binding,
        ProjectionEventDto capture, Task delivered, CancellationToken token)
    {
        // The separate sidecar can accept publication before it has created its Redis subscription group.
        // Repeat the same canonical delivery within a fixed setup budget, never manufacturing a new event.
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (!delivered.IsCompleted)
        {
            deadline.Token.ThrowIfCancellationRequested();
            await client.PublishEventAsync(binding.PubSubName, binding.Topic, DeliveryData(binding.TenantId, capture),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["cloudevent.type"] = capture.EventTypeName,
                    ["cloudevent.source"] = $"hexalith-eventstore/{binding.TenantId}/chatbot",
                    ["cloudevent.id"] = capture.MessageId!,
                }, deadline.Token).ConfigureAwait(false);
            _ = await Task.WhenAny(delivered, Task.Delay(TimeSpan.FromMilliseconds(350), deadline.Token)).ConfigureAwait(false);
        }

        await delivered.ConfigureAwait(false);
    }

    private static ProjectionDispatchRequest Dispatch(MailboxAssociationProjectionBinding binding, ProjectionEventDto[] events)
    {
        ProjectionDispatchRoute[] routes = [new(MailboxAssociationProjectionBinding.Domain, MailboxAssociationContextProjection.Name)];
        return new(new ProjectionRequest(binding.TenantId, MailboxAssociationProjectionBinding.Domain, Intake, events)
        {
            RebuildSourceHeadSequence = events.Length,
        }, [MailboxAssociationContextProjection.Name], "mailbox-rebuild-one", ProjectionRouteCatalogFingerprint.Compute(binding.TenantId, "v1", routes));
    }

    private static MailboxMessageIntakeCaptured Capture(string tenant)
        => new(Intake, $"provider-{tenant}", $"<source-{tenant}@example.invalid>", $"conversation-{tenant}", "thread-id",
            $"mailbox-{tenant}", new("sender-canary@example.invalid", "sender canary"), [], _time, null, null, [], "UTC",
            "mailbox-intake", "m365-mailbox-intake", "capture.v1", "metadata-only", "source-email", 1, CapturedAtUtc: _time);

    private static ProjectionEventDto[] Events(MailboxMessageIntakeCaptured captured)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(captured, JsonSerializerOptions.Web);
        string type = typeof(MailboxMessageIntakeCaptured).FullName!;
        return [new("fixture.UnrelatedBeforeCapture", "{}"u8.ToArray(), "json", 1, _time, Correlation, "01ARZ3NDEKTSV4RRFFQ69G5FB0"),
            new(type, payload, "json", 2, _time, Correlation, Message),
            new(type, payload, "json", 3, _time, Correlation, "01ARZ3NDEKTSV4RRFFQ69G5FB2")];
    }

    private static MailboxAssociationContextView Baseline(string tenant, MailboxMessageIntakeCaptured captured, ProjectionEventDto item)
        => new(tenant, captured.IntakeId, 2, Message, "m365-mailbox-intake", "capture.v1", 1, "chatbot.mailbox-association-context.v1",
            "mailbox-association-context.fold.v1", "metadata-only", "source-email", Correlation, "current",
            Convert.ToHexString(SHA256.HashData(item.Payload)), captured.MailboxId, captured.ConversationId, captured.ThreadId);

    private static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web)));
}
