using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Tests.TrustedAuthority;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests;

public sealed class TrustedAuthorityParityTests
{
    private const string Note = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string Forbidden = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string Missing = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string AuthorizedMissing = "01ARZ3NDEKTSV4RRFFQ69G5FAA";
    private const string OwnerPii = "owner-email@example.test";
    private const string OwnerError = "restricted-owner-error@example.test";
    private const string ForbiddenContent = "restricted-forbidden-record-content";
    private const string ForeignContent = "restricted-foreign-record-content";

    public static TheoryData<string, string, string> RealActors => new()
    {
        { "ui", "human", "tenant-alpha" }, { "api", "human", "tenant-alpha" },
        { "cli", "service", "tenant-alpha" }, { "mcp", "service", "tenant-alpha" },
        { "worker", "service", "tenant-alpha" }, { "mailbox", "service", "tenant-alpha" },
        { "api", "service", "tenant-alpha" }, { "ai", "ai", "tenant-alpha" },
        { "ui", "human", "tenant-beta" }, { "api", "human", "tenant-beta" },
        { "cli", "service", "tenant-beta" }, { "mcp", "service", "tenant-beta" },
        { "worker", "service", "tenant-beta" }, { "mailbox", "service", "tenant-beta" },
        { "api", "service", "tenant-beta" }, { "ai", "ai", "tenant-beta" },
    };

    [Theory]
    [InlineData("tenant-alpha", true)]
    [InlineData("tenant-beta", false)]
    public async Task ParticipantCommandsBindSameLogicalIntakeToCurrentTenantAndKeepCanonicalRefusal(string tenant, bool allowed)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => request.Owner != "ChatBot" || request.ResourceId != Note || request.TenantId == "tenant-alpha",
        };
        var idempotency = new InMemoryCoarseIdempotencyStore(clock);
        var statuses = new InMemoryOperationStatusStore();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TrustedAuthorityHttpStartupFilter(tenant, "human"));
            services.AddSingleton<Hexalith.ChatBot.Server.Audit.ISystemClock>(clock);
            services.AddSingleton<IChatBotOwnerAuthorityProvider>(owner);
            services.AddSingleton<IIdempotencyStore>(idempotency);
            services.AddSingleton<IOperationStatusStore>(statuses);
        }));
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Hexalith-Surface-Origin", "api");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        string resolution = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/commands", new
        {
            commandId = AuthorizedMissing,
            commandType = nameof(ResolveMailboxMessageParticipants),
            requestSchemaVersion = "v1",
            command = new
            {
                resolutionId = resolution, intakeId = Note, sourceMailboxId = "mailbox-001", expectedRevision = 0,
                resolutionKernelVersion = "participant-resolution.kernel.v1",
                sourceParticipants = Array.Empty<object>(), resolvedParticipants = Array.Empty<object>(), unresolvedParticipants = Array.Empty<object>(),
            },
        }, token);
        response.StatusCode.ShouldBe(allowed ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(token);
        body.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        body.ShouldNotContain(Note);
        body.ShouldNotContain(resolution);
        owner.Requests.ShouldContain(request => request.Owner == "ChatBot" && request.ResourceId == Note && request.RequireCurrent);
        owner.Requests.ShouldAllBe(request => request.TenantId == tenant);
        owner.Requests.ShouldNotContain(request => request.Authority == "participant-resolution-policy" || request.Authority == "email-only-participation");
        idempotency.Records.ShouldBeEmpty();
        (await statuses.TryGetAsync(tenant, AuthorizedMissing, token)).ShouldBeNull();
        factory.Services.GetRequiredService<InMemoryAuditWriter>().Envelopes.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RealActors))]
    public async Task RealHttpActorsShareExactScopeExistenceNeutralityAndMetadataOnlyOutputs(string origin, string actorClass, string tenant)
    {
        TrustedAuthorityClock clock = new();
        bool forbiddenEvidenceObserved = false;
        bool ownerErrorObserved = false;
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Transform = evidence =>
            {
                if (evidence.Request.ResourceId == Forbidden)
                {
                    forbiddenEvidenceObserved = true;
                    return evidence with { EvidenceId = OwnerPii };
                }

                if (evidence.Request.ResourceId == Missing)
                {
                    ownerErrorObserved = true;
                    throw new InvalidOperationException(OwnerError);
                }

                return evidence;
            },
            Allows = request => request.TenantId == tenant && request.PrincipalId == "actor-alpha" &&
                (request.Authority is "identity" or "service-grant" || request.ResourceId is Note or AuthorizedMissing),
        };
        CountingGovernedOperationStore store = new()
        {
            View = new(tenant, Note, GovernedOperationView.CurrentSchemaVersion, "synthetic", "v1", "metadata_only", "test", 1, clock.UtcNow, clock.UtcNow),
        };
        string foreignTenant = tenant == "tenant-alpha" ? "tenant-beta" : "tenant-alpha";
        store.AdditionalViews.Add(store.View! with { NoteId = Forbidden, SourceProvenance = ForbiddenContent, RetentionClass = OwnerPii });
        store.AdditionalViews.Add(store.View! with { TenantId = foreignTenant, SourceProvenance = ForeignContent, RetentionClass = OwnerPii });
        store.AdditionalViews.Add(store.View! with { TenantId = foreignTenant, NoteId = Forbidden, SourceProvenance = ForeignContent });
        store.AdditionalViews.ShouldContain(view => view.TenantId == tenant && view.NoteId == Forbidden);
        store.AdditionalViews.ShouldContain(view => view.TenantId == foreignTenant && view.NoteId == Note);
        store.AdditionalViews.ShouldNotContain(view => view.TenantId == tenant && view.NoteId == Missing);
        using TrustedAuthorityOutputCapture capture = new();
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(capture).SetMinimumLevel(LogLevel.Information))
            .ConfigureServices(services =>
        {
            services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TrustedAuthorityHttpStartupFilter(tenant, actorClass));
            services.AddSingleton<Hexalith.ChatBot.Server.Audit.ISystemClock>(clock);
            services.AddSingleton<IChatBotOwnerAuthorityProvider>(owner);
            services.AddSingleton<IGovernedOperationProjectionStore>(store);
        }));
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Hexalith-Surface-Origin", origin);
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        using HttpResponseMessage allowed = await client.GetAsync($"/api/v1/governed-operations/{Note}", TestContext.Current.CancellationToken);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        store.Reads.ShouldBe(1);
        using HttpResponseMessage forbidden = await client.GetAsync($"/api/v1/governed-operations/{Forbidden}", TestContext.Current.CancellationToken);
        using HttpResponseMessage missing = await client.GetAsync($"/api/v1/governed-operations/{Missing}", TestContext.Current.CancellationToken);
        forbidden.StatusCode.ShouldBe(missing.StatusCode);
        string forbiddenBody = await forbidden.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        string missingBody = await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        forbiddenBody.ShouldBe(missingBody);
        store.Reads.ShouldBe(1);
        using HttpResponseMessage authorizedMissing = await client.GetAsync($"/api/v1/governed-operations/{AuthorizedMissing}", TestContext.Current.CancellationToken);
        authorizedMissing.StatusCode.ShouldBe(forbidden.StatusCode);
        string authorizedMissingBody = await authorizedMissing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        authorizedMissingBody.ShouldBe(forbiddenBody);
        store.Reads.ShouldBe(2);
        using HttpResponseMessage commandDenied = await client.PostAsJsonAsync("/api/v1/commands",
            new { commandId = Note, commandType = nameof(RecordGovernedNote), command = new { noteId = Forbidden }, requestSchemaVersion = "v1" }, TestContext.Current.CancellationToken);
        commandDenied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        factory.Services.GetRequiredService<InMemoryAuditWriter>().AuthorizationFailures.ShouldNotBeEmpty();
        forbiddenEvidenceObserved.ShouldBeTrue();
        ownerErrorObserved.ShouldBeTrue();
        store.Reads.ShouldBe(2);
        store.Writes.ShouldBe(0);
        capture.Logs.ShouldNotBeEmpty();
        capture.Logs.ShouldContain(static entry => entry.Contains("Owner ChatBot unavailable", StringComparison.Ordinal) && entry.Contains("InvalidOperationException", StringComparison.Ordinal) && entry.Contains("Warning", StringComparison.Ordinal));
        capture.Traces.ShouldNotBeEmpty();
        owner.Requests.ShouldAllBe(request => request.PrincipalId == "actor-alpha" && request.TenantId == tenant && request.ActorClass == actorClass && ChatBotSurfaceOrigins.ToWireValue(request.Origin) == origin);
        string[] outputs =
        [
            forbiddenBody, missingBody, authorizedMissingBody,
            await commandDenied.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await allowed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            JsonSerializer.Serialize(factory.Services.GetRequiredService<InMemoryAuditWriter>().AuthorizationFailures),
            JsonSerializer.Serialize(factory.Services.GetRequiredService<InMemoryAuditWriter>().Envelopes),
            JsonSerializer.Serialize(factory.Services.GetRequiredService<InMemoryUserFacingMessageTelemetry>().Counts.Select(static entry => new { entry.Key.CatalogVersion, entry.Key.FallbackCode, entry.Value })),
        ];
        foreach (string output in outputs)
        {
            output.ShouldNotContain(OwnerPii);
            output.ShouldNotContain("synthetic-evidence");
            output.ShouldNotContain(Forbidden);
            output.ShouldNotContain(Missing);
            output.ShouldNotContain(tenant == "tenant-alpha" ? "tenant-beta" : "tenant-alpha");
        }

        // Framework request paths contain caller-supplied IDs; restricted owner/record content must never reach any output.
        foreach (string output in outputs.Concat(capture.Logs).Concat(capture.Traces))
        {
            output.ShouldNotContain(OwnerPii);
            output.ShouldNotContain(OwnerError);
            output.ShouldNotContain(ForbiddenContent);
            output.ShouldNotContain(ForeignContent);
        }
    }

    [Theory]
    [MemberData(nameof(RealActors))]
    public async Task ProvenanceNeverChangesActorClassOrHumanAdminEligibility(string origin, string actorClass, string tenant)
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock);
        var context = TrustedAuthorityFixture.Context(tenant, actorClass, ChatBotSurfaceOrigins.FromWireValueOrDefault(origin));
        ChatBotAuthorityDecision decision = await TrustedAuthorityFixture.Authorizer(clock, owner).AuthorizeAsync(context,
            nameof(SubmitTenantPolicyChange), false, new { PolicyChangeId = "change-alpha" }, TestContext.Current.CancellationToken);
        decision.IsAllowed.ShouldBe(actorClass == "human");
        context.ActorClass.ShouldBe(actorClass);
        ChatBotSurfaceOrigins.ToWireValue(context.Origin).ShouldBe(origin);
    }
}
