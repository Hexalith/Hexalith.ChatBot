using System.Net;
using System.Text.Json;

using Hexalith.ChatBot.Conformance.Tests.Harness;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Client.Streams;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Queries;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests;

public sealed class MailboxAssociationContextIsolationTests
{
    [Fact]
    public async Task HttpEnforcesTenantScopeAndCannotClaimCurrentOnAnUnqualifiedStore()
    {
        using WebApplicationFactory<Program> baseHost = IsolationHttpHost.CreateSeeded();
        using WebApplicationFactory<Program> host = baseHost.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddKeyedSingleton<IAuthoritativeEventStreamReader, MailboxAssociationConformanceSources>(MailboxAssociationSourceReader.ReaderKey)));
        using HttpClient client = host.CreateClient();
        CancellationToken token = TestContext.Current.CancellationToken;

        (HttpStatusCode Status, string Body) own = await GetAsync(CrossTenantLeakageCorpus.OwnOperationId, CrossTenantLeakageCorpus.BoundTenant);
        (HttpStatusCode Status, string Body) foreignOwner = await GetAsync(CrossTenantLeakageCorpus.ForeignOperationId, CrossTenantLeakageCorpus.ForeignTenant);
        AssertOnlySafeDegradedStatus(own.Status, own.Body);
        AssertOnlySafeDegradedStatus(foreignOwner.Status, foreignOwner.Body);

        (HttpStatusCode Status, string Body) foreign = await GetAsync(CrossTenantLeakageCorpus.ForeignOperationId, CrossTenantLeakageCorpus.BoundTenant, CrossTenantLeakageCorpus.ForeignTenant);
        (HttpStatusCode Status, string Body) unknown = await GetAsync(CrossTenantLeakageCorpus.UnknownId, CrossTenantLeakageCorpus.BoundTenant);
        (HttpStatusCode Status, string Body) malformed = await GetAsync(CrossTenantLeakageCorpus.ForeignOperationId.ToLowerInvariant(), CrossTenantLeakageCorpus.BoundTenant);
        foreign.Status.ShouldBe(HttpStatusCode.Forbidden);
        foreign.ShouldBe(unknown);
        foreign.ShouldBe(malformed);
        CrossTenantLeakageScanner.ScanAll("bound-caller", "mailbox-association-context-denial", foreign.Body);

        async Task<(HttpStatusCode Status, string Body)> GetAsync(string intakeId, string tenant, string? forgedTenant = null)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, $"/api/v1/mailbox-sources/{intakeId}/association-context");
            request.Headers.Add("X-Test-Tenant", tenant);
            request.Headers.Add("X-Correlation-Id", CrossTenantIsolationHarness.CorrelationId);
            if (forgedTenant is not null)
            {
                request.Headers.Add("X-Tenant-Id", forgedTenant);
            }

            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);
            response.Headers.GetValues("X-Correlation-Id").ShouldHaveSingleItem().ShouldBe(CrossTenantIsolationHarness.CorrelationId);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(token).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoutingNeverShowsUnverifiedOrNonCurrentContextAndOnlyAddsTypedStatusForAVerifiedSourceLink(bool verifiedLink)
    {
        using WebApplicationFactory<Program> baseHost = IsolationHttpHost.CreateSeeded();
        using WebApplicationFactory<Program> host = baseHost.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddKeyedSingleton<IAuthoritativeEventStreamReader>(MailboxAssociationSourceReader.ReaderKey,
                new MailboxAssociationConformanceSources(verifiedLink))));
        using HttpClient client = host.CreateClient();
        CancellationToken token = TestContext.Current.CancellationToken;
        IAssociationProjectionStore association = host.Services.GetRequiredService<IAssociationProjectionStore>();
        AssociationCandidateView view = (await association.GetAsync(CrossTenantLeakageCorpus.BoundTenant, CrossTenantLeakageCorpus.OwnOperationId, token)).ShouldNotBeNull();
        await association.SaveAsync(view with
        {
            IntakeId = MailboxAssociationConformanceSources.LinkedIntake,
            SourceVersion = view.SourceVersion + 1,
            SourceMailboxId = "restricted-mailbox-canary",
            SourceConversationId = "restricted-conversation-canary",
            SourceThreadId = "restricted-thread-canary",
            SourceProvenance = "restricted-provenance-canary",
            PriorProjectId = "restricted-prior-project-canary",
            CorrectedProjectId = "restricted-corrected-project-canary",
            SupersedesAssociationId = "restricted-predecessor-canary",
            CorrectionActorId = "restricted-correction-actor-canary",
            CorrectionId = "restricted-correction-canary",
            CorrectionRationale = "restricted-rationale-canary",
            WorkflowInstanceId = "restricted-workflow-canary",
            RequiredStoreKeys = ["restricted-store-canary"],
        }, token);
        using HttpRequestMessage request = IsolationHttpHost.AssociationRoutingStatusRequest(CrossTenantLeakageCorpus.OwnOperationId, CrossTenantLeakageCorpus.BoundTenant);
        using HttpResponseMessage response = await client.SendAsync(request, token);
        string payload = await response.Content.ReadAsStringAsync(token);
        payload.ShouldNotContain("restricted-", Case.Sensitive);
        if (!verifiedLink)
        {
            using HttpRequestMessage unknown = IsolationHttpHost.AssociationRoutingStatusRequest(CrossTenantLeakageCorpus.UnknownId, CrossTenantLeakageCorpus.BoundTenant);
            using HttpResponseMessage unknownResponse = await client.SendAsync(unknown, token);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            response.StatusCode.ShouldBe(unknownResponse.StatusCode);
            payload.ShouldBe(await unknownResponse.Content.ReadAsStringAsync(token));
            payload.ShouldNotContain(MailboxAssociationConformanceSources.LinkedIntake);
            payload.ShouldNotContain("sourceProvenance");
            payload.ShouldNotContain("mailboxAssociationContext");
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = JsonDocument.Parse(payload);
        JsonElement body = document.RootElement;
        body.GetProperty("intakeId").GetString().ShouldBe(MailboxAssociationConformanceSources.LinkedIntake);
        body.GetProperty("candidates").GetArrayLength().ShouldBe(0);
        body.GetProperty("exclusions").GetArrayLength().ShouldBe(0);
        body.GetProperty("evidenceRefs").GetArrayLength().ShouldBe(0);
        body.GetProperty("confidenceScore").GetDouble().ShouldBe(0);
        body.GetProperty("routingReason").GetString().ShouldBe("mailbox-association-context-unavailable");
        Newtonsoft.Json.JsonConvert.DeserializeObject<Hexalith.ChatBot.Client.Generated.AssociationRoutingStatus>(payload)
            .ShouldNotBeNull().DisabledActionReasonCodes.ShouldContain("projection-pending");
        body.GetProperty("sourceMailboxId").GetString().ShouldBe("redacted");
        foreach (string field in new[] { "correctionId", "correctionActorId", "correctionRationale", "workflowInstanceId", "correctedProjectId", "priorProjectId" })
        {
            body.TryGetProperty(field, out _).ShouldBeFalse();
        }

        JsonElement typedStatus = body.GetProperty("mailboxAssociationContext");
        typedStatus.GetProperty("state").GetString().ShouldBe("unavailable");
        typedStatus.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
        body.GetProperty("sourceVersion").GetInt64().ShouldBe(view.SourceVersion + 1);
    }

    [Theory]
    [InlineData("service")]
    [InlineData("ai")]
    public async Task MachineQueryAndGrantResolutionCannotUseTheHumanOnlyOperation(string actorClass)
    {
        var clock = new SystemClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext caller = TrustedAuthorityFixture.Context(CrossTenantLeakageCorpus.BoundTenant, actorClass);
        CancellationToken token = TestContext.Current.CancellationToken;
        (await authorizer.ResolveServiceGrantAsync(caller, ChatBotReadQueryTypes.MailboxSourceRecord,
            isQuery: true, requireCurrent: true, token).ConfigureAwait(true)).ShouldNotBeNull();
        owner.Requests.Clear();

        var decision = await authorizer.AuthorizeAsync(caller, ChatBotReadQueryTypes.MailboxAssociationContext,
            isQuery: true, new { IntakeId = CrossTenantLeakageCorpus.OwnOperationId }, token).ConfigureAwait(true);

        decision.IsAllowed.ShouldBeFalse();
        (await authorizer.ResolveServiceGrantAsync(caller, ChatBotReadQueryTypes.MailboxAssociationContext,
            isQuery: true, requireCurrent: true, token).ConfigureAwait(true)).ShouldBeNull();
        owner.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("service")]
    [InlineData("ai")]
    public async Task LegacyMachineRoutingStatusDoesNotLoadOrDiscloseMailboxProjection(string actorClass)
    {
        using WebApplicationFactory<Program> host = IsolationHttpHost.CreateSeeded();
        var clock = new SystemClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        string tenant = CrossTenantLeakageCorpus.BoundTenant;
        ChatBotRequestContext caller = TrustedAuthorityFixture.Context(tenant, actorClass);
        ChatBotRequestContextResolver resolver = TrustedAuthorityFixture.Resolver(caller.Principal);
        CancellationToken token = TestContext.Current.CancellationToken;

        string association = CrossTenantLeakageCorpus.OwnOperationId;
        IAssociationProjectionStore associationStore = host.Services.GetRequiredService<IAssociationProjectionStore>();
        var seeded = (await associationStore.GetAsync(tenant, association, token)).ShouldNotBeNull()
            with { IntakeId = MailboxAssociationConformanceSources.LinkedIntake };
        await associationStore.SaveAsync(seeded with { SourceVersion = seeded.SourceVersion + 1 }, token);
        var candidate = seeded.Candidates.ShouldHaveSingleItem();
        List<AggregateIdentity> sourceReads = [];
        var source = new MailboxAssociationSourceReader(new MailboxAssociationConformanceSources(
            verifyLink: true, observeRead: sourceReads.Add, linkedCandidate: candidate));
        var context = new MailboxAssociationContextReader(new([]), source,
            new(NullLogger<MailboxAssociationProjectionDiagnostics>.Instance));
        var queryHandler = new AssociationRoutingStatusQueryHandler(resolver, authorizer, associationStore,
            mailboxContext: context, mailboxSource: source);

        var query = new QueryEnvelope(tenant, ChatBotReadQueryTypes.Domain, association,
            ChatBotReadQueryTypes.AssociationRoutingStatus,
            JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(association, null), JsonSerializerOptions.Web),
            CrossTenantIsolationHarness.CorrelationId, caller.SubjectId);
        QueryResult result = await queryHandler.ExecuteAsync(query, token);

        result.Success.ShouldBeTrue();
        using JsonDocument payload = JsonDocument.Parse(result.PayloadBytes.ShouldNotBeNull());
        payload.RootElement.GetProperty("associationId").GetString().ShouldBe(association);
        payload.RootElement.GetProperty("evidenceRefs").GetArrayLength().ShouldBeGreaterThan(0);
        payload.RootElement.TryGetProperty("mailboxAssociationContext", out _).ShouldBeFalse();
        AssertOnlyAssociationScopeRead();

        // An extra Project reference supplied solely by the derived view cannot reach a machine reader.
        sourceReads.Clear();
        owner.Requests.Clear();
        await associationStore.SaveAsync(seeded with
        {
            SourceVersion = seeded.SourceVersion + 2,
            CorrectedProjectId = "unverified-project",
        }, token);
        QueryResult denied = await queryHandler.ExecuteAsync(query, token);
        denied.ErrorMessage.ShouldBe(Hexalith.ChatBot.Server.Gateway.ChatBotAuthorizationReasonCodes.SafeNotFound);
        denied.PayloadBytes.ShouldBeNull();
        AssertOnlyAssociationScopeRead();

        void AssertOnlyAssociationScopeRead()
        {
            sourceReads.ShouldHaveSingleItem().ShouldBe(new AggregateIdentity(tenant, "chatbot", association));
            owner.Requests.ShouldAllBe(static request => request.Operation == ChatBotReadQueryTypes.AssociationRoutingStatus);
            var project = owner.Requests.Where(static request => request.Owner == "Projects").ShouldHaveSingleItem();
            project.ResourceId.ShouldBe(candidate.ProjectId);
            project.TenantId.ShouldBe(tenant);
            project.RequireCurrent.ShouldBeTrue();
        }
    }

    private static void AssertOnlySafeDegradedStatus(HttpStatusCode status, string body)
    {
        status.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement json = document.RootElement;
        json.EnumerateObject().Select(static item => item.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["correlationId", "nextSafeAction", "sourceVersion", "state"]);
        json.GetProperty("state").GetString().ShouldBe("unavailable");
        json.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
        json.GetProperty("correlationId").GetString().ShouldBe(CrossTenantIsolationHarness.CorrelationId);
        body.ShouldNotContain("protected", Case.Insensitive);
        body.ShouldNotContain("@", Case.Sensitive);
    }
}
