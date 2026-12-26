using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Projections;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

public sealed class AssociationProjectionTests
{
    private const string Tenant = "tenant-alpha";
    private const string OtherTenant = "tenant-beta";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset DetectedAt = new(2026, 5, 31, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandlerShouldProjectTenantPartitionedMetadataOnlyAssociationState()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(Notification(1), TestContext.Current.CancellationToken);

        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.TenantId.ShouldBe(Tenant);
        view.IntakeId.ShouldBe(IntakeId);
        view.ProjectId.ShouldBe("project-001");
        view.LifecycleState.ShouldBe(LifecycleState.Associated);
        view.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        view.RedactionState.ShouldBe("metadata_only");
        view.CorrelationId.ShouldBe(CorrelationId);
        (await store.GetAsync(OtherTenant, AssociationId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant()
    {
        InMemoryAssociationProjectionStore store = new();
        await store.SaveAsync(NeedsReviewView(), TestContext.Current.CancellationToken);
        using WebApplicationFactory<Program> factory = AssociationRoutingStatusFactory(store, authenticated: true);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .GetAsync($"/api/v1/associations/{AssociationId}/routing-status", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssociationRoutingStatus status = (await response.Content
            .ReadFromJsonAsync<AssociationRoutingStatus>(TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        status.AssociationId.ShouldBe(AssociationId);
        status.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        status.Outcome.ShouldBe(AssociationScoringOutcome.CandidatesGenerated);
        status.ThresholdBand.ShouldBe(AssociationThresholdBand.Ambiguous);
        status.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        status.EvidenceRefs.ShouldContain(static evidence => evidence.RedactionState == "metadata_only");
        status.NextActionReasonCodes.ShouldContain(ChatBotMessageCodes.AssociationAmbiguousRouted);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        body.ShouldNotContain("raw provider payload", Case.Insensitive);
        body.ShouldNotContain("restricted@example.com", Case.Insensitive);
        body.ShouldNotContain("Secret Project", Case.Insensitive);
    }

    [Theory]
    [InlineData("missing-project-grant")]
    [InlineData("unresolved-party")]
    [InlineData("revoked-party")]
    [InlineData("foreign-tenant")]
    public async Task RoutingDeniesBeforeTheCandidateViewAndRetainsOnlySafeCorrelation(string scenario)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        const string operation = Hexalith.ChatBot.Server.Queries.ChatBotReadQueryTypes.AssociationRoutingStatus;
        TrustedAuthorityClock clock = new();
        string tenant = scenario == "foreign-tenant" ? OtherTenant : Tenant;
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => !(request.Owner == "Projects" && scenario == "missing-project-grant" ||
                request.Owner == "Parties" && scenario == "unresolved-party"),
            Transform = evidence => evidence.Request.Owner == "Parties" && scenario == "revoked-party"
                ? evidence with { IsRevoked = true } : evidence,
        };
        RecordingAttemptSink sink = new();
        var view = NeedsReviewView();
        var store = new FailOnAssociationViewRead(view);

        using (WebApplicationFactory<Program> denied = Host(tenant))
        {
            using HttpClient client = Client(denied);
            using HttpResponseMessage response = await client.GetAsync($"/api/v1/associations/{AssociationId}/routing-status", token);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            string body = await response.Content.ReadAsStringAsync(token);
            body.ShouldContain(CorrelationId);
            body.ShouldNotContain("Project One");
            body.ShouldNotContain("project-001");
            body.ShouldNotContain(IntakeId);

            var sdk = await ReadSdkAsync(denied, tenant);
            sdk.ErrorMessage.ShouldBe(ChatBotAuthorizationReasonCodes.SafeNotFound);
            sdk.PayloadBytes.ShouldBeNull();
            (store.Reads, store.Writes).ShouldBe((0, 0));
            owner.Requests.ShouldAllBe(request => request.TenantId == tenant);
            if (scenario == "missing-project-grant")
            {
                owner.Requests.ShouldContain(static request => request.Owner == "Projects" && request.ResourceId == "project-001" && request.RequireCurrent);
            }
            else
            {
                owner.Requests.ShouldNotContain(static request => request.Owner == "Projects");
            }
        }

        var denials = sink.Records.Where(attempt => attempt.Operation == operation).ToArray();
        denials.Length.ShouldBe(2);
        foreach (var attempt in denials)
        {
            attempt.CorrelationId.ShouldBe(CorrelationId);
            attempt.TenantId.ShouldBe(tenant);
            attempt.ActorId.ShouldBe("actor-001");
            attempt.Decision.ShouldBe(ChatBotAttemptKind.RestrictedReadDenied);
            attempt.ReasonCode.ShouldBe(scenario is "unresolved-party" or "revoked-party"
                ? ChatBotAuthorizationReasonCodes.AuthorizationDenied : ChatBotAuthorizationReasonCodes.SafeNotFound);
            attempt.Redaction.ShouldBe("metadata_only");
            attempt.Scope.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            attempt.EvidenceReferences.ShouldBe([ChatBotAttemptRecorder.Unavailable]);
        }

        // Equal logical IDs are not globally denied. The actual owner with current grants can read
        // the seeded candidate through both paths without reusing any denied authority.
        owner.Allows = static _ => true;
        owner.Transform = static evidence => evidence;
        store.PermitOwnerReads = true;
        using WebApplicationFactory<Program> allowed = Host(Tenant);
        using HttpClient ownerClient = Client(allowed);
        using HttpResponseMessage authorized = await ownerClient.GetAsync($"/api/v1/associations/{AssociationId}/routing-status", token);
        authorized.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ownerBody = (await authorized.Content.ReadFromJsonAsync<AssociationRoutingStatus>(token)).ShouldNotBeNull();
        ownerBody.AssociationId.ShouldBe(AssociationId);
        ownerBody.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
        var ownerSdk = await ReadSdkAsync(allowed, Tenant);
        ownerSdk.Success.ShouldBeTrue();
        (store.Reads, store.Writes).ShouldBe((2, 0));
        sink.Records.Where(attempt => attempt.Operation == operation).Count().ShouldBe(2);

        WebApplicationFactory<Program> Host(string boundTenant)
            => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                builder.ConfigureServices(services =>
                {
                    services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TestPrincipalStartupFilter(boundTenant));
                    services.AddSingleton<ISystemClock>(clock);
                    services.AddSingleton<Hexalith.ChatBot.Server.Authorization.IChatBotOwnerAuthorityProvider>(owner);
                    services.AddSingleton(new ChatBotAttemptRecorder(clock, sink));
                    services.AddSingleton<IAssociationProjectionStore>(store);
                    MailboxAssociationProjectionTestSource.RegisterCurrent(services, view);
                }));

        static HttpClient Client(WebApplicationFactory<Program> factory)
        {
            HttpClient client = factory.CreateClient();
            client.DefaultRequestHeaders.Add("X-Correlation-Id", CorrelationId);
            return client;
        }

        async Task<Hexalith.EventStore.Contracts.Queries.QueryResult> ReadSdkAsync(WebApplicationFactory<Program> factory, string boundTenant)
        {
            using IServiceScope requestScope = factory.Services.CreateScope();
            requestScope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext =
                new Microsoft.AspNetCore.Http.DefaultHttpContext { User = TrustedAuthorityFixture.Principal(boundTenant, subject: "actor-001") };
            var sdkQuery = new Hexalith.EventStore.Contracts.Queries.QueryEnvelope(boundTenant, "chatbot", AssociationId, operation,
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { associationId = AssociationId }), CorrelationId, "actor-001");
            return await Hexalith.EventStore.DomainService.DomainQueryDispatcher.ExecuteAsync(requestScope.ServiceProvider,
                sdkQuery, token).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("not-a-ulid")]
    [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAA")]
    public async Task RoutingStatusEndpointShouldCollapseInvalidAndUnknownAssociationsToSafeAuthorizationDenial(string associationId)
    {
        InMemoryAssociationProjectionStore store = new();
        await store.SaveAsync(NeedsReviewView(), TestContext.Current.CancellationToken);
        using WebApplicationFactory<Program> factory = AssociationRoutingStatusFactory(store, authenticated: true);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .GetAsync($"/api/v1/associations/{associationId}/routing-status", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        body.ShouldContain("\"code\":\"authorization_denied\"");
        body.ShouldContain("\"visibility\":\"metadata_only\"");
        body.ShouldNotContain(AssociationId, Case.Insensitive);
        body.ShouldNotContain(Tenant, Case.Insensitive);
        body.ShouldNotContain("not-a-ulid", Case.Insensitive);
        body.ShouldNotContain("raw provider payload", Case.Insensitive);
    }

    [Fact]
    public async Task RoutingStatusEndpointShouldRequireAuthenticatedTenant()
    {
        using WebApplicationFactory<Program> factory = AssociationRoutingStatusFactory(new InMemoryAssociationProjectionStore(), authenticated: false);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client
            .GetAsync($"/api/v1/associations/{AssociationId}/routing-status", TestContext.Current.CancellationToken)
            .ConfigureAwait(true);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        body.ShouldContain("\"code\":\"authentication_denied\"");
        body.ShouldContain("\"visibility\":\"metadata_only\"");
        body.ShouldNotContain(Tenant, Case.Insensitive);
    }

    [Theory]
    [InlineData(LifecycleState.NeedsReview, false)]
    [InlineData(LifecycleState.NeedsReview, true)]
    [InlineData(LifecycleState.Rejected, false)]
    [InlineData(LifecycleState.Deferred, false)]
    [InlineData(LifecycleState.Failed, false)]
    [InlineData(LifecycleState.Skipped, false)]
    public async Task UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint(LifecycleState lifecycle, bool pending)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var projects = new InMemoryProjectConversationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);
        AssociationNotification notification = Notification(1) with
        {
            LifecycleState = lifecycle,
            Outcome = pending ? AssociationScoringOutcome.FailedClosed : AssociationScoringOutcome.CandidatesGenerated,
            OperationId = AssociationId,
            ScoringPending = pending,
            Candidates = pending ? [] : [Candidate()],
            RoutingReason = pending ? AssociationRoutingAudit.PendingReason : null,
        };
        await handler.HandleAsync(notification, token);
        (await handler.HandleAsync(Notification(1), token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.ProjectId.ShouldBeNull();
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
        var status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, "read-correlation");
        status.ScoringPending.ShouldBe(pending);
        status.OperationId.ShouldBe(AssociationId);
        status.CorrelationId.ShouldBe(CorrelationId);
        status.LifecycleState.ShouldBe(lifecycle);
        status.IntakeId.ShouldBe(IntakeId);
        status.SourceConversationId.ShouldBe("conversation-001");
        status.ResponsibleOwnerRole.ShouldNotBeNullOrWhiteSpace();
        status.SafeNextAction.ShouldNotBeNullOrWhiteSpace();
        if (!pending) { status.EvidenceRefs.ShouldNotBeEmpty(); }
    }

    [Fact]
    public static void CandidateEventsCannotClaimAutomaticAttachment()
        => AssociationProjectionTranslator.TryCreateNotification(Published(1) with
        {
            EventTypeName = AssociationProjectionTranslator.CandidatesGeneratedEventType,
            Outcome = AssociationScoringOutcome.AutoAssociated,
        }).ShouldBeNull();

    [Fact]
    public async Task HandlerShouldIgnoreDuplicateOrStaleAssociationNotifications()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        _ = await handler.HandleAsync(Notification(2), TestContext.Current.CancellationToken);
        AssociationProjectionHandler.ProjectionOutcome stale = await handler.HandleAsync(Notification(1), TestContext.Current.CancellationToken);

        stale.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(2);
    }

    [Fact]
    public static void TranslatorShouldDeriveSafeAssociationNotificationFromVerifiedEnvelope()
    {
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(Published(3)).ShouldNotBeNull();

        notification.TenantId.ShouldBe(Tenant);
        notification.AssociationId.ShouldBe(AssociationId);
        notification.SourceMailboxId.ShouldBe("controlled-mailbox-001");
        notification.SourceVersion.ShouldBe(3);
        notification.LifecycleState.ShouldBe(LifecycleState.Associated);
        notification.Outcome.ShouldBe(AssociationScoringOutcome.AutoAssociated);
        notification.CorrelationId.ShouldBe(CorrelationId);

        AssociationProjectionTranslator.TryCreateNotification(Published(3) with { Domain = "folders" }).ShouldBeNull();
        AssociationProjectionTranslator.TryCreateNotification(Published(0)).ShouldBeNull();
    }

    [Fact]
    public async Task HandlerShouldProjectNeedsReviewAssociationContextWithoutUnsafePayload()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(
            Notification(4) with
            {
                LifecycleState = LifecycleState.NeedsReview,
                ProjectId = null,
                ProjectDisplayName = null,
                Outcome = AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.75,
            },
            TestContext.Current.CancellationToken);

        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        view.IntakeId.ShouldBe(IntakeId);
        view.SourceMailboxId.ShouldBe("controlled-mailbox-001");
        view.SourceConversationId.ShouldBe("conversation-001");
        view.SourceThreadId.ShouldBe("thread-001");
        view.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");

        string serialized = System.Text.Json.JsonSerializer.Serialize(view);
        serialized.ShouldNotContain("sender@example.test", Case.Insensitive);
        serialized.ShouldNotContain("raw-body", Case.Insensitive);
    }

    [Fact]
    public static void TranslatorShouldPreserveExplicitNeedsReviewLifecycleFromRoutedEvents()
    {
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(
            Published(5) with
            {
                EventTypeName = AssociationProjectionTranslator.CandidatesGeneratedEventType,
                LifecycleState = LifecycleState.NeedsReview,
                ProjectId = null,
                ProjectDisplayName = null,
                Outcome = AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = AssociationThresholdBand.FailClosed,
                ConfidenceScore = 0.55,
            }).ShouldNotBeNull();

        notification.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        notification.ProjectId.ShouldBeNull();
        notification.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmationRetryCanRepairProjectWriteWhenScoringArrivesOutOfOrder(bool lateScore)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new FixedClock());
        var scoring = Notification(1) with
        {
            LifecycleState = LifecycleState.NeedsReview,
            Outcome = AssociationScoringOutcome.CandidatesGenerated,
            ProjectId = null, OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAE",
        };
        var decision = AssociationProjectionTranslator.TryCreateNotification(Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.DecisionConfirmedEventType,
            DecisionKind = AssociationDecisionKind.Associate,
            ActorId = "reviewer", ActorType = "human", DecidedAt = DetectedAt,
        }).ShouldNotBeNull();
        if (!lateScore) { await handler.HandleAsync(scoring, token); }
        await handler.HandleAsync(decision, token);
        if (lateScore) { await handler.HandleAsync(scoring, token); }
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.OperationId.ShouldBe(scoring.OperationId);
        view.SourceVersion.ShouldBe(2);
        view.DecisionActorId.ShouldBe("reviewer");
        var projects = new InMemoryProjectConversationProjectionStore();
        var retry = new AssociationProjectionHandler(store, new FixedClock(), projects);
        await retry.HandleAsync(decision, token);
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task DegradedStatusPreservesBoundedPendingIdentityWithoutSourceOrCandidates()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var pending = NeedsReviewView() with
        {
            ScoringPending = true, OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAE", RoutingReason = AssociationRoutingAudit.PendingReason,
        };
        await store.SaveAsync(pending, token);
        using var factory = AssociationRoutingStatusFactory(store, true);
        using var client = factory.CreateClient();
        factory.Services.GetRequiredService<Hexalith.EventStore.Client.Projections.IReadModelStore>()
            .ShouldBeOfType<MailboxAssociationProjectionTestStore>().IsUnavailable = true;
        using var response = await client.GetAsync($"/api/v1/associations/{AssociationId}/routing-status", token);
        var body = await response.Content.ReadAsStringAsync(token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        body.ShouldNotContain("project-001");
        body.ShouldNotContain("controlled-mailbox-001");
        var status = (await response.Content.ReadFromJsonAsync<AssociationRoutingStatus>(token)).ShouldNotBeNull();
        status.ScoringPending.ShouldBeTrue();
        status.OperationId.ShouldBe(pending.OperationId);
        status.CorrelationId.ShouldBe(pending.CorrelationId);
        status.RoutingReason.ShouldBe(AssociationRoutingAudit.PendingReason);
        status.ResponsibleOwnerRole.ShouldBe("operations");
        status.SafeNextAction.ShouldBe("retry-status");
    }

    [Theory]
    [InlineData(AssociationDecisionKind.Defer, "resume-review")]
    [InlineData(AssociationDecisionKind.Reject, "retain-source")]
    [InlineData(AssociationDecisionKind.Skip, "linked-successor")]
    [InlineData(AssociationDecisionKind.Resume, "review")]
    public async Task DecisionStatusKeepsBoundActionsAndOnlyAuthorizedEvidence(AssociationDecisionKind kind, string nextAction)
    {
        var decision = Decision(kind, nextAction);
        var notification = AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull();
        AssociationProjectionTranslator.TryCreateNotification(decision with { DecisionKind = AssociationDecisionKind.Associate }).ShouldBeNull();
        if (kind is AssociationDecisionKind.Resume or AssociationDecisionKind.Skip)
        {
            AssociationProjectionTranslator.TryCreateNotification(decision with { DecisionAudit = null }).ShouldBeNull();
        }

        var store = new InMemoryAssociationProjectionStore();
        var token = TestContext.Current.CancellationToken;
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(notification, token);
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        var status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, CorrelationId);
        view.DecisionEvidenceFingerprint.ShouldBe(new string('e', 64));
        status.DecisionEvidenceFingerprint.ShouldBe(new string('e', 64));
        status.SafeNextAction.ShouldBe(nextAction);
        view.ProjectId.ShouldBeNull();
        if (kind != AssociationDecisionKind.Resume) { status.Candidates.ShouldBeEmpty(); }
        if (kind == AssociationDecisionKind.Skip)
        {
            status.EvidenceRefs.ShouldBeEmpty();
            status.NextActionReasonCodes.ShouldNotContain(ChatBotMessageCodes.AssociationScorerFailedClosed);
            return;
        }

        var evidence = status.EvidenceRefs.Single();
        evidence.VisibilityState.ShouldBe("available");
        evidence.FreshnessState.ShouldBe(kind == AssociationDecisionKind.Reject ? "unavailable" : "fresh");
        evidence.MatchedValueDisplayToken.ShouldBe("safe-value");
        evidence.RetentionClass.ShouldBe(view.RetentionClass);
        var candidate = decision.Candidates!.Single();
        AssociationProjectionTranslator.TryCreateNotification(decision with
        {
            Candidates = [candidate with { EvidenceRefs = [evidence with { VisibilityState = "restricted" }] }],
        }).ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeparateAnnotationAdvancesOnlyTheCursorAndEmptyCheckpointOnce(bool inline)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var queues = new ReviewQueueStore(bytes);
        var projects = new InMemoryProjectConversationProjectionStore();
        var handler = new ChatBotDomainProjectionHandler(null!, null!, new(store, new FixedClock(), projects),
            null!, null!, null!, null!, null!, queues);

        void Send(long version, string eventName, object value)
        {
            var item = new ProjectionEventDto(eventName, JsonSerializer.SerializeToUtf8Bytes(value),
                "json", version, DetectedAt, CorrelationId, $"event-{version}");
            _ = handler.Project(new(Tenant, "chatbot", AssociationId, [item]));
        }

        var decision = Decision(AssociationDecisionKind.Associate, "view-project");
        var audit = decision.DecisionAudit!;
        string reference = inline ? $"annotation:{audit.EnvelopeId}" : "note-123";
        if (inline) { audit = audit with { NoteReference = reference }; }
        Send(1, decision.EventTypeName!, decision with { DecisionAudit = audit });
        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        var membership = (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items;
        membership.ShouldNotBeEmpty();
        var proof = inline ? audit : audit with
        {
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF", ExpectedRevision = 1,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 1),
            NoteReference = reference, NextAction = "view-history",
        };
        var note = new MailboxAssociationAnnotated(AssociationId, IntakeId, Tenant, audit.EnvelopeId, reference,
            "Internal rationale", proof.ActorId, proof.CheckedAt, proof.CorrelationId, before.RetentionClass,
            before.RedactionState, 2, proof);
        string type = AssociationProjectionTranslator.AnnotationEventType;
        string key = $"{Tenant}:review-queue:stream:{ProjectConversationStableId.Hash(AssociationId)}:2";
        Send(2, type, note with { NoteReference = "unbound" });
        Send(2, type, note with { EnvelopeId = "unknown" });
        if (inline)
        {
            const string wrong = "01ARZ3NDEKTSV4RRFFQ69G5FAF";
            Send(2, type, note with
            {
                EnvelopeId = wrong, NoteReference = $"annotation:{wrong}",
                DecisionAudit = proof with { EnvelopeId = wrong, NoteReference = $"annotation:{wrong}" },
            });
        }
        (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token)).Value.ShouldBeNull();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(1);
        Send(2, type, note);
        Send(2, type, note);
        var after = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        JsonSerializer.Serialize(after).ShouldBe(JsonSerializer.Serialize(before with { SourceVersion = 2 }));
        JsonSerializer.Serialize(after).ShouldNotContain("Internal rationale");
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBe(membership);
        (await queues.ReadFamilyAsync(Tenant, OperationalQueueFamily.AmbiguousAssociation, token)).Single().History.Length.ShouldBe(1);
        var checkpoint = (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token))
            .Value.ShouldNotBeNull();
        checkpoint.Subjects.ShouldBeEmpty();
        checkpoint.EventType.ShouldBe(type);
    }

    [Fact]
    public async Task AuthorizedReadShowsTheOriginalRejectionSignalWithoutClaimingFreshness()
    {
        var token = TestContext.Current.CancellationToken;
        var rejection = Decision(AssociationDecisionKind.Reject, "retain-source");
        var candidate = rejection.Candidates!.Single();
        var original = candidate.EvidenceRefs.Single() with { FreshnessState = "unavailable" };
        var historical = candidate with { EvidenceRefs = [original] };
        var notification = AssociationProjectionTranslator.TryCreateNotification(rejection with
        {
            Candidates = [historical], EvidenceRefs = [original],
        }).ShouldNotBeNull();
        var store = new InMemoryAssociationProjectionStore();
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(notification, token);
        using var factory = AssociationRoutingStatusFactory(store, authenticated: true);
        using var client = factory.CreateClient();
        var status = (await client.GetFromJsonAsync<AssociationRoutingStatus>(
            $"/api/v1/associations/{AssociationId}/routing-status", token)).ShouldNotBeNull();
        status.LifecycleState.ShouldBe(LifecycleState.Rejected);
        status.Candidates.ShouldBeEmpty();
        var evidence = status.EvidenceRefs.ShouldHaveSingleItem();
        evidence.FreshnessState.ShouldBe("unavailable");
        evidence.MatchedValueDisplayToken.ShouldBe(original.MatchedValueDisplayToken);
        evidence.EvidenceFingerprint.ShouldBe(original.EvidenceFingerprint);
        AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Associate, "view-project") with
        {
            Candidates = [historical],
        }).ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MixedBatchCanAnnotateAnEarlierDurableDecision(bool lateDecision)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var handler = new ChatBotDomainProjectionHandler(null!, null!, new(store, new FixedClock(), projects),
            null!, null!, null!, null!, null!, new ReviewQueueStore(bytes));
        var deferred = Decision(AssociationDecisionKind.Defer, "resume-review");
        var first = deferred.DecisionAudit!;
        void DeliverDeferred() => _ = handler.Project(new(Tenant, "chatbot", AssociationId, [Delivery(1, deferred.EventTypeName!, deferred)]));
        if (!lateDecision) { DeliverDeferred(); }

        var resume = Decision(AssociationDecisionKind.Resume, "review");
        var resumed = resume.DecisionAudit! with
        {
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF", ExpectedRevision = 1,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 1),
        };
        var second = Delivery(2, resume.EventTypeName!, resume with { DecisionAudit = resumed, PayloadSourceVersion = 2 });
        var proof = first with
        {
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAG", ExpectedRevision = 2,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 2),
            NoteReference = "note-123", NextAction = "view-history",
        };
        var note = Published(3) with
        {
            EventTypeName = AssociationProjectionTranslator.AnnotationEventType, PayloadAssociationId = AssociationId, PayloadSourceVersion = 3,
            EnvelopeId = first.EnvelopeId, ActorId = proof.ActorId, AnnotatedAt = proof.CheckedAt,
            DecisionAudit = proof, NoteReference = proof.NoteReference,
        };
        string key = $"{Tenant}:review-queue:stream:{ProjectConversationStableId.Hash(AssociationId)}:3";
        void Send(PublishedAssociationEvent value)
            => _ = handler.Project(new(Tenant, "chatbot", AssociationId, [second, Delivery(3, note.EventTypeName!, value)]));
        Send(note with { EnvelopeId = "unknown" });
        Send(note with { EnvelopeId = first.EnvelopeId.ToLowerInvariant() });
        Send(note with { DecisionAudit = proof with { CaptureDigest = new string('b', 64) } });
        if (lateDecision)
        {
            Should.Throw<InvalidOperationException>(() => Send(note));
            (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(2);
            (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token)).Value.ShouldBeNull();
            DeliverDeferred();
        }
        (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token)).Value.ShouldBeNull();
        Send(note);
        Send(note);
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(3);
        view.DecisionEnvelopeId.ShouldBe(resumed.EnvelopeId);
        view.DecisionEnvelopeIds.ShouldBe([first.EnvelopeId, resumed.EnvelopeId]);
        view.LifecycleState.ShouldBe(LifecycleState.NeedsReview);
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
        var checkpoint = (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token))
            .Value.ShouldNotBeNull();
        checkpoint.Subjects.ShouldBeEmpty();
        checkpoint.EventType.ShouldBe(note.EventTypeName);
    }

    [Fact]
    public async Task DecisionBackfillAndNoteKeepBothLinksInEitherSaveOrder()
    {
        var token = TestContext.Current.CancellationToken;
        const string first = "01ARZ3NDEKTSV4RRFFQ69G5FAE";
        const string last = "01ARZ3NDEKTSV4RRFFQ69G5FAF";
        var prior = NeedsReviewView() with
        {
            SourceVersion = 2, DecisionEnvelopeId = last, DecisionEnvelopeIds = [last],
            DecisionEvidenceFingerprint = new string('a', 64),
        };
        var backfill = prior with { DecisionEnvelopeIds = [first, last] };
        var note = prior with { SourceVersion = 3 };
        foreach (bool noteFirst in new[] { true, false })
        {
            var store = new ReadModelAssociationProjectionStore(new AtomicOperationStatusReadModelStore());
            await store.SaveAsync(prior, token);
            await store.SaveAsync(noteFirst ? note : backfill, token);
            await store.SaveAsync(noteFirst ? backfill : note, token);
            await store.SaveAsync(backfill, token);
            await store.SaveAsync(note, token);
            await store.SaveAsync(prior with { IntakeId = "other", DecisionEnvelopeIds = ["foreign"] }, token);
            await store.SaveAsync(prior with { DecisionEvidenceFingerprint = new string('b', 64), DecisionEnvelopeIds = ["other"] }, token);
            var persisted = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
            persisted.SourceVersion.ShouldBe(3);
            persisted.DecisionEnvelopeId.ShouldBe(last);
            persisted.DecisionEnvelopeIds.ShouldBe([first, last], ignoreOrder: false);
            persisted.IntakeId.ShouldBe(prior.IntakeId);
            persisted.DecisionEvidenceFingerprint.ShouldBe(prior.DecisionEvidenceFingerprint);
        }
    }

    [Fact]
    public async Task ConfirmationRetryAfterNoteRepairsOnlyTheOriginalMembership()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var decision = Decision(AssociationDecisionKind.Associate, "view-project");
        var confirmation = AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull();
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(confirmation, token);
        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        // Simulate interruption between the two Project writes.
        await projects.UpsertAsync(ProjectConversationItemView.FromAssociationSourceContext(before).ShouldNotBeNull(), token);
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);
        var proof = decision.DecisionAudit! with
        {
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF", ExpectedRevision = 1,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 1),
            NoteReference = "note-123", NextAction = "view-history",
        };
        var note = Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.AnnotationEventType, PayloadAssociationId = AssociationId, PayloadSourceVersion = 2,
            EnvelopeId = before.DecisionEnvelopeId, ActorId = proof.ActorId, AnnotatedAt = proof.CheckedAt,
            DecisionAudit = proof, NoteReference = proof.NoteReference,
        };
        (await handler.ApplyAnnotationAsync(note, token)).ShouldBeTrue();
        await handler.HandleAsync(confirmation with { SourceVersion = 2 }, token);
        await handler.HandleAsync(confirmation with { DecisionEnvelopeId = proof.EnvelopeId }, token);
        await handler.HandleAsync(confirmation with { DecisionActorId = "other" }, token);
        await handler.HandleAsync(confirmation with { DecisionEvidenceFingerprint = new string('b', 64) }, token);
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldHaveSingleItem();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().DecisionEnvelopeIds.ShouldBe([before.DecisionEnvelopeId!]);
        await handler.HandleAsync(confirmation, token);
        await handler.HandleAsync(confirmation, token);
        var items = (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items;
        items.Count.ShouldBe(2);
        items.ShouldAllBe(item => item.SourceVersion == 1);
        items.ShouldContain(item => item.ItemId == ProjectConversationItemView.DecisionItemIdFor(AssociationId, 1));
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(2);
        await handler.HandleAsync(Notification(3) with
        {
            LifecycleState = LifecycleState.Corrected, PriorProjectId = "project-001", ProjectId = "project-002", CorrectedProjectId = "project-002",
        }, token);
        var corrected = (await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items;
        corrected.ShouldNotBeEmpty();
        var superseded = (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items;
        superseded.ShouldNotBeEmpty();
        await handler.HandleAsync(confirmation, token);
        JsonSerializer.Serialize((await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items)
            .ShouldBe(JsonSerializer.Serialize(superseded));
        JsonSerializer.Serialize((await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items)
            .ShouldBe(JsonSerializer.Serialize(corrected));
        var final = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        final.SourceVersion.ShouldBe(3);
        final.ProjectId.ShouldBe("project-002");
    }

    [Fact]
    public async Task CorrectionRetryAfterNoteRepairsBothProjectsOnlyForTheCurrentGeneration()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);
        var decision = Decision(AssociationDecisionKind.Associate, "view-project");
        await handler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull(), token);
        var correction = AssociationProjectionTranslator.TryCreateNotification(Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType,
            PayloadSourceVersion = 2, CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-001", CorrectedProjectId = "project-002", CorrectionActorId = "reviewer",
            CorrectionActorType = "human", CorrectedAt = DetectedAt, LifecycleState = LifecycleState.Corrected,
        }).ShouldNotBeNull();
        // The association and destination source survived, but neither decision nor the prior source was written.
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(correction, token);
        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        await projects.UpsertAsync(ProjectConversationItemView.FromAssociationSourceContext(before).ShouldNotBeNull(), token);
        var proof = decision.DecisionAudit! with
        {
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF", ExpectedRevision = 2,
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 2),
            NoteReference = "note-123", NextAction = "view-history",
        };
        var note = Published(3) with
        {
            EventTypeName = AssociationProjectionTranslator.AnnotationEventType, PayloadAssociationId = AssociationId, PayloadSourceVersion = 3,
            EnvelopeId = before.DecisionEnvelopeId, ActorId = proof.ActorId, AnnotatedAt = proof.CheckedAt,
            DecisionAudit = proof, NoteReference = proof.NoteReference,
        };
        (await handler.ApplyAnnotationAsync(note, token)).ShouldBeTrue();
        await handler.HandleAsync(correction with { CorrectionId = "other" }, token);
        await handler.HandleAsync(correction with { PriorProjectId = "project-003" }, token);
        (await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items.ShouldHaveSingleItem();
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldAllBe(item => item.SourceVersion == 1);
        await handler.HandleAsync(correction, token);
        await handler.HandleAsync(correction, token);
        foreach (string project in new[] { "project-001", "project-002" })
        {
            var items = (await projects.ReadPageAsync(Tenant, project, null, 10, token)).Items;
            items.Count.ShouldBe(project == "project-001" ? 3 : 2);
            items.Single(item => item.ItemId == AssociationId).SourceVersion.ShouldBe(2);
            items.Single(item => item.ItemId == ProjectConversationItemView.DecisionItemIdFor(AssociationId, 2)).SourceVersion.ShouldBe(2);
        }
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(3);

        var successor = correction with { SourceVersion = 4, CorrectionId = "next", WorkflowInstanceId = "next-workflow" };
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(successor, token);
        var empty = new InMemoryProjectConversationProjectionStore();
        await new AssociationProjectionHandler(store, new FixedClock(), empty).HandleAsync(correction, token);
        (await empty.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
        (await empty.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items.ShouldBeEmpty();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().CorrectionId.ShouldBe("next");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderCorrectionRepairsMissedSupersededPriorProjectWithoutSideEffectsAndBlocksIngestion(bool readModel)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        IAssociationProjectionStore store = readModel ? new ReadModelAssociationProjectionStore(bytes) : new InMemoryAssociationProjectionStore();
        IProjectConversationProjectionStore projects = readModel ? new ReadModelProjectConversationProjectionStore(bytes) : new InMemoryProjectConversationProjectionStore();
        int attachmentCalls = 0;
        int invalidationCalls = 0;
        var attachments = new DelegateAttachmentCaptureCoordinator((_, _) =>
        {
            attachmentCalls++;
            return Task.FromResult(new Hexalith.ChatBot.Server.Lifecycle.Attachments.AttachmentCaptureCoordinatorResult(0, 0, 0));
        });
        var invalidator = new DelegateAiActionProposalInvalidationCoordinator((_, _) =>
        {
            invalidationCalls++;
            return Task.CompletedTask;
        });
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects, attachments, invalidator);

        await projects.UpsertSourceEmailAsync(new ProjectConversationSourceEmailView(
            Tenant, IntakeId, "mailbox-001", "provider-msg-001", "<msg@example.test>", "conv-001", "thread-001",
            DetectedAt, DetectedAt, DetectedAt, "UTC", "m365", "m365-mailbox-intake", "metadata_only", "collaboration_input",
            ProjectConversationSourceEmailView.CurrentSchemaVersion, 1, CorrelationId), token);
        await projects.UpsertAttachmentReferencesAsync(new ProjectConversationAttachmentSetView(
            Tenant, IntakeId,
            [ProjectConversationAttachmentReferenceView.FromReference(
                Tenant, IntakeId,
                new MailboxAttachmentReference("att-001", "invoice.pdf", "application/pdf", 1024),
                0, "metadata_only", "collaboration_input", 1, CorrelationId)],
            1, CorrelationId), token);

        // 1. Initial confirmation to project-001 (rev 1).
        var confirmed = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Associate, "view-project")).ShouldNotBeNull();
        await handler.HandleAsync(confirmed, token);
        (await projects.GetIngestionSourceAsync(Tenant, "project-001", AssociationId, IntakeId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(1);

        // 2. Correction A -> B (rev 2) saves association head and B, but misses writing superseded prior-Project A.
        var aToB = AssociationProjectionTranslator.TryCreateNotification(Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType,
            PayloadSourceVersion = 2,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-001",
            CorrectedProjectId = "project-002",
            CorrectionActorId = "reviewer",
            CorrectionActorType = "human",
            CorrectedAt = DetectedAt.AddMinutes(1),
            LifecycleState = LifecycleState.Corrected,
        }).ShouldNotBeNull();
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(aToB, token);
        var savedB = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        await projects.UpsertAsync(ProjectConversationItemView.FromAssociationSourceContext(savedB).ShouldNotBeNull(), token);
        await projects.UpsertAsync(ProjectConversationItemView.FromAssociationDecision(savedB).ShouldNotBeNull(), token);
        // Project A still has stale rev 1 membership before redelivery.
        (await projects.GetIngestionSourceAsync(Tenant, "project-001", AssociationId, IntakeId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(1);

        // 3. Later correction B -> C (rev 3) advances the association head to C and updates B and C.
        var bToC = AssociationProjectionTranslator.TryCreateNotification(Published(3) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionPropagationCompletedEventType,
            PayloadSourceVersion = 3,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-002",
            CorrectedProjectId = "project-003",
            CorrectionActorId = "reviewer",
            CorrectionActorType = "human",
            CorrectedAt = DetectedAt.AddMinutes(2),
            LifecycleState = LifecycleState.Corrected,
            Candidates = [Candidate() with { ProjectId = "project-003", DisplayName = "Project Three" }],
        }).ShouldNotBeNull();
        await handler.HandleAsync(bToC, token);
        int attachmentsBeforeRepair = attachmentCalls;
        int invalidationsBeforeRepair = invalidationCalls;

        // 4. Redelivery of older correction A -> B (rev 2) repairs only missed prior-Project A with stripped metadata and zero side effects.
        (await handler.HandleAsync(aToB, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        attachmentCalls.ShouldBe(attachmentsBeforeRepair);
        invalidationCalls.ShouldBe(invalidationsBeforeRepair);
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().ProjectId.ShouldBe("project-003");
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(3);

        var projectAItems = (await projects.ReadPageAsync(Tenant, "project-001", null, 20, token)).Items;
        var projectAEmail = projectAItems.Single(item => item.ItemId == AssociationId);
        projectAEmail.SourceVersion.ShouldBe(2);
        projectAEmail.LifecycleState.ShouldBe(LifecycleState.Correcting);
        projectAEmail.CorrectedProjectId.ShouldBeNull();
        projectAEmail.ProjectDisplayName.ShouldBeNull();
        projectAEmail.ConfidenceScore.ShouldBe(0);
        projectAEmail.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        var projectADecision = projectAItems.Single(item => item.ItemId == ProjectConversationItemView.DecisionItemIdFor(AssociationId, 2));
        projectADecision.PriorProjectId.ShouldBe("project-001");
        projectADecision.CorrectedProjectId.ShouldBeNull();
        projectADecision.ConfidenceScore.ShouldBe(0);
        projectADecision.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        projectADecision.EvidenceReferenceSummary.ShouldBeEmpty();
        System.Text.Json.JsonSerializer.Serialize(projectAItems).ShouldNotContain("project-002");

        // Superseded prior-Project rows must not be returned as ingestion sources; current C remains eligible.
        (await projects.GetIngestionSourceAsync(Tenant, "project-001", AssociationId, IntakeId, token)).ShouldBeNull();
        (await projects.GetIngestionSourceAsync(Tenant, "project-002", AssociationId, IntakeId, token)).ShouldBeNull();
        (await projects.GetIngestionSourceAsync(Tenant, "project-003", AssociationId, IntakeId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(3);

        // 5. If a newer correction C -> A (rev 4) restores A, redelivering old A -> B (rev 2) preserves A's newer membership.
        var cToA = AssociationProjectionTranslator.TryCreateNotification(Published(4) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionPropagationCompletedEventType,
            PayloadSourceVersion = 4,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-003",
            CorrectedProjectId = "project-001",
            CorrectionActorId = "reviewer",
            CorrectionActorType = "human",
            CorrectedAt = DetectedAt.AddMinutes(3),
            LifecycleState = LifecycleState.Corrected,
            Candidates = [Candidate()],
        }).ShouldNotBeNull();
        await handler.HandleAsync(cToA, token);
        (await handler.HandleAsync(aToB, token)).ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        var restoredAEmail = (await projects.ReadPageAsync(Tenant, "project-001", null, 20, token)).Items.Single(item => item.ItemId == AssociationId);
        restoredAEmail.SourceVersion.ShouldBe(4);
        (await projects.GetIngestionSourceAsync(Tenant, "project-001", AssociationId, IntakeId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderCorrectingRedeliveryDoesNotRegressMaterializedParticipantOrAttachmentRows(bool useReadModelStore)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        IProjectConversationProjectionStore projects = useReadModelStore
            ? new ReadModelProjectConversationProjectionStore(new AtomicOperationStatusReadModelStore())
            : new InMemoryProjectConversationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);

        await projects.UpsertSourceEmailAsync(new ProjectConversationSourceEmailView(
            Tenant, IntakeId, "mailbox-001", "provider-msg-001", "<msg@example.test>", "conv-001", "thread-001",
            DetectedAt, DetectedAt, DetectedAt, "UTC", "m365", "m365-mailbox-intake", "metadata_only", "collaboration_input",
            ProjectConversationSourceEmailView.CurrentSchemaVersion, 1, CorrelationId), token);
        await projects.UpsertParticipantResolutionAsync(new ParticipantResolutionView(
            Tenant, "01ARZ3NDEKTSV4RRFFQ69G5FBP", IntakeId, "mailbox-001", "01ARZ3NDEKTSV4RRFFQ69G5FBQ",
            "tenant-alpha:parties:party-001", ParticipantResolutionStatus.Resolved, null, [],
            ProjectConversationParticipantDisplayKind.InternalParticipant, "Internal participant",
            "mailbox:intake:sender", "evidence-sha256",
            ParticipantResolutionView.CurrentSchemaVersion, ParticipantResolutionView.MailboxSourceProvenance,
            ParticipantResolutionView.CurrentDerivationKernelVersion, ParticipantResolutionView.MetadataOnlyRedactionState,
            ParticipantResolutionView.CollaborationRetentionClass, 1, CorrelationId, DetectedAt, DetectedAt), token);
        await projects.UpsertAttachmentReferencesAsync(new ProjectConversationAttachmentSetView(
            Tenant, IntakeId,
            [ProjectConversationAttachmentReferenceView.FromReference(
                Tenant, IntakeId,
                new MailboxAttachmentReference("att-001", "invoice.pdf", "application/pdf", 1024),
                0, "metadata_only", "collaboration_input", 1, CorrelationId)],
            1, CorrelationId), token);

        // 1. Initial confirmation (rev 1) to project-001, then completed correction A -> B (rev 3).
        var confirmed = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Associate, "view-project")).ShouldNotBeNull();
        await handler.HandleAsync(confirmed, token);
        var corrected = AssociationProjectionTranslator.TryCreateNotification(Published(3) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionPropagationCompletedEventType,
            PayloadSourceVersion = 3,
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-001",
            CorrectedProjectId = "project-002",
            CorrectionActorId = "reviewer",
            CorrectionActorType = "human",
            CorrectedAt = DetectedAt.AddMinutes(2),
            LifecycleState = LifecycleState.Corrected,
            SafeNextAction = "view-project",
        }).ShouldNotBeNull();
        await handler.HandleAsync(corrected, token);

        var beforeItems = (await projects.ReadPageAsync(Tenant, "project-001", null, 20, token)).Items;
        var beforeParticipant = beforeItems.Single(item => item.Kind == ProjectConversationItemKind.Participant);
        var beforeAttachment = beforeItems.Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        beforeParticipant.LifecycleState.ShouldBe(LifecycleState.Corrected);
        beforeParticipant.ConfidenceScore.ShouldBe(0);
        beforeParticipant.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        beforeAttachment.LifecycleState.ShouldBe(LifecycleState.Corrected);
        beforeAttachment.ConfidenceScore.ShouldBe(0);
        beforeAttachment.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);

        // 2. Redeliver an older rev-2 Correcting EmailDerived item targeting superseded prior project-001.
        var olderCorrecting = beforeItems.Single(item => item.ItemId == AssociationId) with
        {
            SourceVersion = 2,
            LifecycleState = LifecycleState.Correcting,
            SafeNextAction = "wait-for-propagation",
            ConfidenceScore = 0.9,
            ThresholdBand = AssociationThresholdBand.Auto,
        };
        await projects.UpsertAsync(olderCorrecting, token);

        // Materialized Participant and Attachment rows must not regress to the rejected older Correcting item.
        var afterItems = (await projects.ReadPageAsync(Tenant, "project-001", null, 20, token)).Items;
        var afterEmail = afterItems.Single(item => item.ItemId == AssociationId);
        var afterParticipant = afterItems.Single(item => item.Kind == ProjectConversationItemKind.Participant);
        var afterAttachment = afterItems.Single(item => item.Kind == ProjectConversationItemKind.Attachment);
        afterEmail.SourceVersion.ShouldBe(3);
        afterEmail.LifecycleState.ShouldBe(LifecycleState.Corrected);
        afterParticipant.LifecycleState.ShouldBe(LifecycleState.Corrected);
        afterParticipant.SafeNextAction.ShouldBe(beforeParticipant.SafeNextAction);
        afterParticipant.ConfidenceScore.ShouldBe(0);
        afterParticipant.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        afterAttachment.LifecycleState.ShouldBe(LifecycleState.Corrected);
        afterAttachment.SafeNextAction.ShouldBe(beforeAttachment.SafeNextAction);
        afterAttachment.ConfidenceScore.ShouldBe(0);
        afterAttachment.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
    }

    private sealed class DelegateAttachmentCaptureCoordinator(
        Func<Hexalith.ChatBot.Server.Lifecycle.Attachments.AttachmentCaptureCoordinatorRequest, CancellationToken, Task<Hexalith.ChatBot.Server.Lifecycle.Attachments.AttachmentCaptureCoordinatorResult>> handler)
        : Hexalith.ChatBot.Server.Lifecycle.Attachments.IAttachmentCaptureCoordinator
    {
        public Task<Hexalith.ChatBot.Server.Lifecycle.Attachments.AttachmentCaptureCoordinatorResult> CaptureAsync(
            Hexalith.ChatBot.Server.Lifecycle.Attachments.AttachmentCaptureCoordinatorRequest request,
            CancellationToken cancellationToken = default) => handler(request, cancellationToken);
    }

    private sealed class DelegateAiActionProposalInvalidationCoordinator(
        Func<AssociationCandidateView, CancellationToken, Task> handler)
        : IAiActionProposalInvalidationCoordinator
    {
        public Task InvalidateAsync(
            AssociationCandidateView correctedAssociation,
            CancellationToken cancellationToken = default) => handler(correctedAssociation, cancellationToken);
    }

    [Theory]
    [InlineData("start", CorrectionPropagationStatuses.Correcting)]
    [InlineData("success", CorrectionPropagationStatuses.Correcting)]
    [InlineData("failure", CorrectionPropagationStatuses.Correcting)]
    [InlineData("delay", CorrectionPropagationStatuses.Delayed)]
    [InlineData("completion", CorrectionPropagationStatuses.Complete)]
    public async Task SparsePropagationRetryAfterNoteRepairsOnlyTheMatchingProjectTransition(string transition, string expectedStatus)
    {
        var token = TestContext.Current.CancellationToken;
        var stream = Operations.AssociationAggregateTests.CorrectionWithProgressAndNote(transition);
        var progress = stream[^2];
        long revision = progress.SequenceNumber;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);
        var queues = new ReviewQueueStore(bytes);
        var interrupted = new ChatBotDomainProjectionHandler(null!, null!, new(store, new FixedClock()),
            null!, null!, null!, null!, null!, queues);
        var retry = new ChatBotDomainProjectionHandler(null!, null!, handler, null!, null!, null!, null!, null!, queues);
        _ = interrupted.Project(new(Tenant, "chatbot", AssociationId, stream[..^1]));
        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        before.SourceVersion.ShouldBe(revision);
        before.PropagationStatus.ShouldBe(expectedStatus);
        before.PropagationGeneration.ShouldBe(3);
        if (transition == "failure")
        {
            before.FailedStoreKeys.ShouldNotBeNull().ShouldHaveSingleItem();
            before.CorrectionProgress.ShouldNotBeNull().Progress.Items.Count(item => item.State == "failed").ShouldBe(1);
        }
        if (transition == "completion")
        {
            before.ResponsibleOwnerRole.ShouldBeNull();
            before.SafeNextAction.ShouldBeNull();
            before.IsCorrectedContextStale.ShouldBeFalse();
        }
        before.CorrectionId.ShouldNotBeNull();
        before.WorkflowInstanceId.ShouldNotBeNull();

        var body = JsonSerializer.Deserialize<PublishedAssociationEvent>(progress.Payload, JsonSerializerOptions.Web).ShouldNotBeNull() with
        {
            EventTypeName = progress.EventTypeName, Domain = "chatbot", AggregateId = AssociationId,
            SequenceNumber = revision, Timestamp = progress.Timestamp,
        };
        AssociationProjectionTranslator.IsSparsePropagation(body).ShouldBeTrue();
        foreach (var invalid in new[]
        {
            body with { CorrectionId = "other" }, body with { WorkflowInstanceId = "other" },
            body with { SourceThreadId = "other" }, body with { RedactionState = "other" }, body with { RetentionClass = "other" },
        })
        {
            (await handler.TranslateAsync(invalid, true, token)).ShouldBeNull();
        }
        var delivery = (await handler.TranslateAsync(body, true, token)).ShouldNotBeNull();
        foreach (bool annotated in new[] { false, true })
        {
            if (annotated) { _ = retry.Project(new(Tenant, "chatbot", AssociationId, [stream[^1]])); }
            foreach (var mismatch in new[]
            {
                delivery with { PropagationGeneration = 2 }, delivery with { WorkflowInstanceId = "other" },
                delivery with { CorrectionId = "other" }, delivery with { PropagationStatus = CorrectionPropagationStatuses.Pending },
                delivery with { CompletedStoreKeys = ["other"] }, delivery with { CorrectionActorId = "other" },
                delivery with { CorrelationId = "other" }, delivery with { SafeNextAction = "other" },
            })
            {
                await handler.HandleAsync(mismatch, token);
            }
            (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
            (await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items.ShouldBeEmpty();
            var saved = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
            saved.SourceVersion.ShouldBe(annotated ? revision + 1 : revision);
            saved.ProjectSourceVersion.ShouldBe(revision);
            saved.PropagationDeliveryDigest.ShouldBe(before.PropagationDeliveryDigest);
        }

        await projects.UpsertAsync(ProjectConversationItemView.FromAssociationSourceContext(before).ShouldNotBeNull(), token);
        _ = retry.Project(new(Tenant, "chatbot", AssociationId, [progress]));
        _ = retry.Project(new(Tenant, "chatbot", AssociationId, [progress]));
        foreach (string project in new[] { "project-001", "project-002" })
        {
            var items = (await projects.ReadPageAsync(Tenant, project, null, 10, token)).Items;
            items.Count.ShouldBe(2);
            items.Single(item => item.ItemId == AssociationId).SourceVersion.ShouldBe(revision);
            var row = items.Single(item => item.ItemId == ProjectConversationItemView.DecisionItemIdFor(AssociationId, revision));
            row.SourceVersion.ShouldBe(revision);
            row.PropagationStatus.ShouldBe(expectedStatus);
            row.CompletedStoreKeys.ShouldBe(before.CompletedStoreKeys);
            row.FailedStoreKeys.ShouldBe(before.FailedStoreKeys);
            row.CorrectionId.ShouldBe(before.CorrectionId);
            row.WorkflowInstanceId.ShouldBe(before.WorkflowInstanceId);
            row.CorrectionActorId.ShouldBe(before.CorrectionActorId);
        }
        var final = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        final.SourceVersion.ShouldBe(revision + 1);
        final.ProjectSourceVersion.ShouldBe(revision);
        final.DecisionEnvelopeId.ShouldBe(before.DecisionEnvelopeId);
        await store.SaveAsync(final with { SourceVersion = revision + 2, ProjectSourceVersion = revision + 2, CorrectionId = "next" }, token);
        var empty = new InMemoryProjectConversationProjectionStore();
        (await handler.TranslateAsync(body, true, token)).ShouldBeNull();
        await new AssociationProjectionHandler(store, new FixedClock(), empty).HandleAsync(delivery, token);
        (await empty.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBeEmpty();
        (await empty.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items.ShouldBeEmpty();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().CorrectionId.ShouldBe("next");
    }

    [Fact]
    public static void MalformedDecisionEvidenceAndUnverifiedActionsCannotProduceNotifications()
    {
        var decision = Decision(AssociationDecisionKind.Associate, "view-project");
        var proof = decision.DecisionAudit!;
        var candidate = decision.Candidates!.Single();
        PublishedAssociationEvent[] malformed =
        [
            decision with { Candidates = [null!] },
            decision with { Candidates = [candidate with { EvidenceRefs = null! }] },
            decision with { Candidates = [candidate with { EvidenceRefs = [null!] }] },
            decision with { Candidates = [candidate with { ConfidenceInputs = null! }] },
            decision with { Candidates = [candidate with { ConfidenceInputs = [null!] }] },
            decision with { EvidenceRefs = [null!] },
            decision with { ConfidenceInputs = [null!] },
            decision with { DecisionAudit = proof with { CaptureDigest = "invalid" } },
            decision with { DecisionAudit = proof with { Reason = "private@example.org" } },
            decision with { DecisionAudit = proof with { Reason = nameof(ResumeEmailAssociationReview) } },
            decision with { DecisionAudit = proof with { NextAction = "resume-review" } },
            decision with { ActorType = "service", SurfaceOrigin = "worker", DecisionAudit = proof with { ActorType = "service", Origin = "worker" } },
        ];
        foreach (var invalid in malformed)
        {
            AssociationProjectionTranslator.TryCreateNotification(invalid).ShouldBeNull();
        }

        var rejection = Decision(AssociationDecisionKind.Reject, "retain-source");
        var longestReason = new string('a', 200);
        AssociationProjectionTranslator.TryCreateNotification(rejection with
        {
            DecisionAudit = rejection.DecisionAudit! with { Reason = longestReason },
        }).ShouldNotBeNull().RoutingReason.ShouldBe(longestReason);
        AssociationProjectionTranslator.TryCreateNotification(rejection with
        {
            DecisionAudit = rejection.DecisionAudit! with { Reason = longestReason + "x" },
        }).ShouldBeNull();

        var legacy = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Defer, "resume-review") with
        {
            DecisionAudit = null,
            Exclusions = [new("hidden", AssociationExclusionState.Unauthorized,
                AssociationReasonCode.UnauthorizedCandidateSuppressed, "mailbox:hidden", "hidden")],
        }).ShouldNotBeNull();
        legacy.Candidates.ShouldBeEmpty();
        legacy.Exclusions.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EarlierDecisionRemainsAnnotatableAfterCorrectionEvenWhenDeliveredLate(bool late)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        var handler = new AssociationProjectionHandler(store, new FixedClock());
        var first = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Defer, "resume-review")).ShouldNotBeNull();
        var resumed = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Resume, "review")).ShouldNotBeNull()
            with { DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF", SourceVersion = 2 };
        var confirmed = AssociationProjectionTranslator.TryCreateNotification(Decision(AssociationDecisionKind.Associate, "view-project")).ShouldNotBeNull()
            with { DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAG", SourceVersion = 3 };
        if (!late) { await handler.HandleAsync(first, token); }
        await handler.HandleAsync(resumed, token);
        var due = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(due, CorrelationId).NextActionReasonCodes
            .ShouldContain(ChatBotMessageCodes.AssociationDecisionNeedsReview);
        await handler.HandleAsync(confirmed, token);
        await handler.HandleAsync(Notification(4) with
        {
            LifecycleState = LifecycleState.Corrected, PriorProjectId = "project-001", ProjectId = "project-002", CorrectedProjectId = "project-002",
        }, token);
        await handler.HandleAsync(first, token);
        await handler.HandleAsync(first, token);
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(4);
        view.ProjectId.ShouldBe("project-002");
        view.DecisionEnvelopeId.ShouldBe(confirmed.DecisionEnvelopeId);
        view.DecisionEvidenceFingerprint.ShouldBe(first.DecisionEvidenceFingerprint);
        view.DecisionEnvelopeIds.ShouldBe([first.DecisionEnvelopeId!, resumed.DecisionEnvelopeId!, confirmed.DecisionEnvelopeId!]);

        var proof = Decision(AssociationDecisionKind.Associate, "view-project").DecisionAudit! with
        {
            ExpectedRevision = 4, DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 4),
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAH", NextAction = "view-history", NoteReference = "note-123",
        };
        var note = Published(5) with
        {
            EventTypeName = AssociationProjectionTranslator.AnnotationEventType, PayloadAssociationId = AssociationId, PayloadSourceVersion = 5,
            EnvelopeId = first.DecisionEnvelopeId, ActorId = proof.ActorId, AnnotatedAt = proof.CheckedAt,
            DecisionAudit = proof, NoteReference = proof.NoteReference,
        };
        await Should.ThrowAsync<InvalidOperationException>(() => handler.CreateReplay().TranslateAsync(note, true, token));
        (await handler.TranslateAsync(note, true, token)).ShouldBeNull();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldBe(view with { SourceVersion = 5 });
        // The store only advances. Exercise invalid evidence against an independent revision-four view.
        await store.SaveAsync(view, token);
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldBe(view with { SourceVersion = 5 });
        store = new InMemoryAssociationProjectionStore();
        handler = new AssociationProjectionHandler(store, new FixedClock());
        await store.SaveAsync(view, token);
        (await handler.ApplyAnnotationAsync(note with { DecisionAudit = proof with { CaptureDigest = null! } }, token)).ShouldBeFalse();
        await store.SaveAsync(view with { DecisionEvidenceFingerprint = null }, token);
        (await handler.ApplyAnnotationAsync(note, token)).ShouldBeFalse();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(4);
        await store.SaveAsync(view with { SourceVersion = long.MaxValue }, token);
        (await handler.ApplyAnnotationAsync(note, token)).ShouldBeTrue();
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(long.MaxValue);
    }

    [Theory]
    [InlineData("matching")]
    [InlineData("intake")]
    [InlineData("mailbox")]
    [InlineData("conversation")]
    [InlineData("thread")]
    [InlineData("retention")]
    [InlineData("redaction")]
    [InlineData("capture")]
    [InlineData("invalid-capture")]
    public async Task HandlerCarriesOnlyCompatibleDecisionAndScoringLinksInEitherOrder(string scope)
    {
        var token = TestContext.Current.CancellationToken;
        var confirmation = AssociationProjectionTranslator.TryCreateNotification(
            Decision(AssociationDecisionKind.Associate, "view-project")).ShouldNotBeNull() with
        {
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAF",
        };
        var correction = AssociationProjectionTranslator.TryCreateNotification(Published(2) with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType,
            PayloadSourceVersion = 2, CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
            PriorProjectId = "project-001", CorrectedProjectId = "project-002", CorrectionActorId = "reviewer",
            CorrectionActorType = "human", CorrectedAt = DetectedAt, LifecycleState = LifecycleState.Corrected,
        }).ShouldNotBeNull() with { DecisionEvidenceFingerprint = confirmation.DecisionEvidenceFingerprint };
        confirmation = scope switch
        {
            "intake" => confirmation with { IntakeId = "other" },
            "mailbox" => confirmation with { SourceMailboxId = "other" },
            "conversation" => confirmation with { SourceConversationId = "other" },
            "thread" => confirmation with { SourceThreadId = null },
            "retention" => confirmation with { RetentionClass = "other" },
            "redaction" => confirmation with { RedactionState = "other" },
            "capture" => confirmation with { DecisionEvidenceFingerprint = new('a', 64) },
            "invalid-capture" => confirmation with { DecisionEvidenceFingerprint = "bad" },
            _ => confirmation,
        };
        foreach (bool late in new[] { false, true })
        {
            var store = new ReadModelAssociationProjectionStore(new AtomicOperationStatusReadModelStore());
            var handler = new AssociationProjectionHandler(store, new FixedClock());
            await handler.HandleAsync(late ? correction : confirmation, token);
            await handler.HandleAsync(late ? confirmation : correction, token);
            var saved = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
            saved.SourceVersion.ShouldBe(2);
            saved.ProjectId.ShouldBe(correction.CorrectedProjectId);
            saved.OperationId.ShouldBe(scope == "matching" ? confirmation.OperationId : null);
            saved.DecisionEnvelopeId.ShouldBe(scope == "matching" ? confirmation.DecisionEnvelopeId : null);
            saved.DecisionEnvelopeRevision.ShouldBe(scope == "matching" ? 1L : null);
            saved.DecisionEvidenceFingerprint.ShouldBe(correction.DecisionEvidenceFingerprint);
            (saved.DecisionEnvelopeIds ?? []).Count.ShouldBe(scope == "matching" ? 1 : 0);
        }
    }

    [Theory]
    [InlineData("score-first")]
    [InlineData("confirmation-first")]
    [InlineData("concurrent")]
    [InlineData("foreign-intake")]
    [InlineData("foreign-capture")]
    [InlineData("foreign-retention")]
    [InlineData("known-operation")]
    public async Task ConcurrentFirstSavesPreserveOnlyCompatibleScoringOperation(string order)
    {
        var token = TestContext.Current.CancellationToken;
        var decision = Decision(AssociationDecisionKind.Associate, "view-project", 2);
        var proof = decision.DecisionAudit!;
        var isolated = new InMemoryAssociationProjectionStore();
        await new AssociationProjectionHandler(isolated, new FixedClock()).HandleAsync(
            AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull(), token);
        var confirmation = (await isolated.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        confirmation.OperationId.ShouldBeNull();
        if (order == "known-operation") { confirmation = confirmation with { OperationId = CorrelationId }; }
        var scoring = NeedsReviewView() with
        {
            SourceVersion = 1, OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAF",
            DecisionEvidenceFingerprint = order == "foreign-capture" ? new('a', 64) : proof.CaptureDigest,
            IntakeId = order == "foreign-intake" ? CorrelationId : IntakeId,
            RetentionClass = order == "foreign-retention" ? "other" : confirmation.RetentionClass,
        };
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        if (order == "concurrent")
        {
            bytes.RaceNextPair = true;
            await Task.WhenAll(store.SaveAsync(scoring, token), store.SaveAsync(confirmation, token));
            bytes.ConditionalConflicts.ShouldBeGreaterThan(0);
        }
        else
        {
            await store.SaveAsync(order == "score-first" ? scoring : confirmation, token);
            await store.SaveAsync(order == "score-first" ? confirmation : scoring, token);
        }

        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(2);
        view.ProjectSourceVersion.ShouldBe(2);
        view.ProjectId.ShouldBe(confirmation.ProjectId);
        view.DecisionEnvelopeId.ShouldBe(proof.EnvelopeId);
        view.DecisionEnvelopeRevision.ShouldBe(2);
        view.DecisionEnvelopeIds.ShouldBe([proof.EnvelopeId]);
        view.DecisionEvidenceFingerprint.ShouldBe(proof.CaptureDigest);
        view.OperationId.ShouldBe(order is "foreign-intake" or "foreign-capture" or "foreign-retention"
            ? null : confirmation.OperationId ?? scoring.OperationId);
    }

    [Theory]
    [InlineData("confirmation-first")]
    [InlineData("correction-first")]
    [InlineData("concurrent")]
    public async Task ConcurrentFirstSavesKeepCorrectionAndConfirmationForLaterAnnotation(string order)
    {
        var token = TestContext.Current.CancellationToken;
        var decision = Decision(AssociationDecisionKind.Associate, "view-project");
        var proof = decision.DecisionAudit!;
        // Both handlers originally read an empty association.
        async Task<AssociationCandidateView> IndependentView(AssociationNotification notification)
        {
            var isolated = new InMemoryAssociationProjectionStore();
            await new AssociationProjectionHandler(isolated, new FixedClock()).HandleAsync(notification, token).ConfigureAwait(false);
            return (await isolated.GetAsync(Tenant, AssociationId, token).ConfigureAwait(false)).ShouldNotBeNull();
        }

        var confirmation = await IndependentView(AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull());
        var correction = await IndependentView(Notification(2) with
        {
            LifecycleState = LifecycleState.Corrected, PriorProjectId = "project-001",
            CorrectedProjectId = "project-002", ProjectId = "project-002",
        });
        correction.DecisionEvidenceFingerprint.ShouldBeNull();
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        if (order == "concurrent")
        {
            bytes.RaceNextPair = true;
            await Task.WhenAll(store.SaveAsync(confirmation, token), store.SaveAsync(correction, token));
            bytes.ConditionalConflicts.ShouldBeGreaterThan(0);
        }
        else
        {
            await store.SaveAsync(order == "confirmation-first" ? confirmation : correction, token);
            await store.SaveAsync(order == "confirmation-first" ? correction : confirmation, token);
        }

        var annotation = proof with
        {
            ExpectedRevision = 2, DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, 2),
            EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAH", NextAction = "view-history", NoteReference = "note-123",
        };
        var note = Published(3) with
        {
            EventTypeName = AssociationProjectionTranslator.AnnotationEventType, PayloadAssociationId = AssociationId, PayloadSourceVersion = 3,
            EnvelopeId = proof.EnvelopeId, ActorId = annotation.ActorId, AnnotatedAt = annotation.CheckedAt,
            DecisionAudit = annotation, NoteReference = annotation.NoteReference,
        };
        (await new AssociationProjectionHandler(store, new FixedClock()).ApplyAnnotationAsync(note, token)).ShouldBeTrue();
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(3);
        view.ProjectSourceVersion.ShouldBe(2);
        view.ProjectId.ShouldBe("project-002");
        view.LifecycleState.ShouldBe(LifecycleState.Corrected);
        view.DecisionEnvelopeId.ShouldBe(proof.EnvelopeId);
        view.DecisionEnvelopeIds.ShouldBe([proof.EnvelopeId]);
        view.DecisionEnvelopeRevision.ShouldBe(1);
        view.DecisionEvidenceFingerprint.ShouldBe(proof.CaptureDigest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmationBackfillAfterResumePreservesTheCorrectionAndLatestAnnotationTarget(bool late)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = new AtomicOperationStatusReadModelStore();
        var store = new ReadModelAssociationProjectionStore(bytes);
        var projects = new ReadModelProjectConversationProjectionStore(bytes);
        var handler = new AssociationProjectionHandler(store, new FixedClock(), projects);
        var resumed = Decision(AssociationDecisionKind.Resume, "review", 2);
        var confirmed = Decision(AssociationDecisionKind.Associate, "view-project", 3);
        confirmed = confirmed with { DecisionAudit = confirmed.DecisionAudit! with { EnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAF" } };
        var disposition = AssociationProjectionTranslator.TryCreateNotification(confirmed).ShouldNotBeNull();
        await handler.HandleAsync(AssociationProjectionTranslator.TryCreateNotification(resumed).ShouldNotBeNull(), token);
        if (!late) { await handler.HandleAsync(disposition, token); }
        await handler.HandleAsync(Notification(4) with
        {
            LifecycleState = LifecycleState.Corrected, PriorProjectId = "project-001",
            CorrectedProjectId = "project-002", ProjectId = "project-002",
        }, token);
        var prior = (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items;
        var destination = (await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items;
        var before = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        await handler.HandleAsync(disposition, token);
        // Simulate a concurrent note that read the correction before the backfill.
        await store.SaveAsync(before with { SourceVersion = 5 }, token);
        await handler.HandleAsync(disposition, token);
        var view = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(5);
        view.DecisionEnvelopeId.ShouldBe(confirmed.DecisionAudit.EnvelopeId);
        view.DecisionEnvelopeRevision.ShouldBe(3);
        view.DecisionEnvelopeIds.ShouldBe([resumed.DecisionAudit!.EnvelopeId, confirmed.DecisionAudit.EnvelopeId]);
        view.ProjectId.ShouldBe("project-002");
        view.LifecycleState.ShouldBe(LifecycleState.Corrected);
        JsonSerializer.Serialize((await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items)
            .ShouldBe(JsonSerializer.Serialize(prior));
        JsonSerializer.Serialize((await projects.ReadPageAsync(Tenant, "project-002", null, 10, token)).Items)
            .ShouldBe(JsonSerializer.Serialize(destination));
    }

    [Theory]
    [InlineData(AssociationDecisionKind.Skip)]
    [InlineData(AssociationDecisionKind.NeedsReview)]
    public async Task InitialDecisionProvesOnlyTheOriginalIntake(AssociationDecisionKind kind)
    {
        var token = TestContext.Current.CancellationToken;
        var source = new MailboxAssociationProjectionTestSource([]);
        var reader = new MailboxAssociationSourceReader(source);
        var initial = Decision(kind, kind == AssociationDecisionKind.Skip ? "linked-successor" : "review");
        var proof = initial.DecisionAudit.ShouldNotBeNull();
        if (kind == AssociationDecisionKind.NeedsReview)
        {
            proof.SkipProof.ShouldBeNull();
            proof.SuccessorAssociationId.ShouldBeNull();
            proof.ActorType.ShouldBe("service");
        }
        else
        {
            proof.SkipProof.ShouldBe("proof-001");
            AssociationWorkflowId.TryParse(proof.SuccessorAssociationId, out var successor).ShouldBeTrue();
            successor.Value.ShouldNotBe(AssociationId);
        }
        AssociationProjectionTranslator.TryCreateNotification(initial).ShouldNotBeNull();
        source.SetAssociationEvent(AssociationId, Delivery(1, initial.EventTypeName!, initial));
        (await reader.IsAssociationLinkedAsync(Tenant, AssociationId, IntakeId, token)).ShouldBeTrue();
        (await reader.IsAssociationLinkedAsync(Tenant, AssociationId, CorrelationId, token)).ShouldBeFalse();
        (await reader.ReadRoutingScopeAsync(Tenant, AssociationId, token)).ShouldNotBeNull().ProjectIds.ShouldBeEmpty();
        var state = (await reader.ReadDecisionStateAsync(Tenant, AssociationId, 1, token)).ShouldNotBeNull();
        state.LastDecision.ShouldBe(initial.DecisionAudit);
        state.AssociationDecisionSource!.CaptureDigest.ShouldBe(new string('e', 64));
        state.AssociationDecisionSource.PolicyDigest.ShouldBe(new string('f', 64));
        state.LastDecision!.EnvelopeDigest.ShouldBe(new string('a', 64));
        state.LastDecision.InputDigest.ShouldBe(new string('b', 64));
        state.LastDecision.SourceDigest.ShouldBe(new string('c', 64));
        state.LastDecision.AuthorityDigest.ShouldBe(new string('d', 64));
        state.AssociationLifecycleState.ShouldBe(kind == AssociationDecisionKind.Skip ? LifecycleState.Skipped : LifecycleState.NeedsReview);
    }

    [Fact]
    public async Task CanonicalDecisionScopeNarrowsAfterResumeAndAuthorizesMachineEvidenceWithoutMailboxContext()
    {
        var token = TestContext.Current.CancellationToken;
        var source = new MailboxAssociationProjectionTestSource([]);
        var reader = new MailboxAssociationSourceReader(source);
        var failed = Delivery(1, AssociationProjectionTranslator.FailedClosedEventType, Published(1) with
        {
            PayloadAssociationId = AssociationId, PayloadSourceVersion = 1, ProjectId = null, Candidates = [],
            LifecycleState = LifecycleState.NeedsReview, Exclusions = [new("excluded", AssociationExclusionState.Archived,
                AssociationReasonCode.UnauthorizedCandidateSuppressed, "mailbox:excluded", "excluded")],
        });
        var resumed = Delivery(2, AssociationProjectionTranslator.DecisionResumedEventType, Decision(AssociationDecisionKind.Resume, "review") with
        {
            PayloadSourceVersion = 2, Candidates = [Candidate(), Candidate() with { ProjectId = "other" }],
        });
        source.SetAssociationEvent(AssociationId, failed, resumed);
        var scope = (await reader.ReadRoutingScopeAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        scope.ProjectIds.Order().ShouldBe(["excluded", "other", "project-001"]);
        var decision = Decision(AssociationDecisionKind.Associate, "view-project", 3) with
        {
            CandidateProjectIds = ["project-001", "other"],
        };
        var confirmed = Delivery(3, decision.EventTypeName!, decision);
        source.SetAssociationEvent(AssociationId, failed, resumed, confirmed);
        (await reader.ReadRoutingScopeAsync(Tenant, AssociationId, token)).ShouldNotBeNull().ProjectIds.ShouldBe(["project-001"]);

        var store = new InMemoryAssociationProjectionStore();
        var clock = new TrustedAuthorityClock();
        var owner = new SyntheticOwnerAuthorityProvider(clock);
        await new AssociationProjectionHandler(store, clock).HandleAsync(AssociationProjectionTranslator.TryCreateNotification(decision).ShouldNotBeNull(), token);
        var query = new AssociationRoutingStatusQueryHandler(
            TrustedAuthorityFixture.Resolver(TrustedAuthorityFixture.Principal(actorClass: "service")),
            TrustedAuthorityFixture.Authorizer(clock, owner), store, mailboxSource: reader, clock: clock);
        var result = await query.ExecuteAsync(new(Tenant, "chatbot", AssociationId, query.QueryType,
            JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null)), CorrelationId, "actor-alpha"), token);
        result.Success.ShouldBeTrue();
        var status = JsonSerializer.Deserialize<AssociationRoutingStatus>(result.PayloadBytes!, JsonSerializerOptions.Web).ShouldNotBeNull();
        status.DecisionEnvelopeId.ShouldBe(decision.DecisionAudit!.EnvelopeId);
        status.DecisionEvidenceFingerprint.ShouldBe(new string('e', 64));
        status.SourceVersion.ShouldBe(3);
        decision.DecisionAudit.ExpectedRevision.ShouldBe(2);
        decision.DecisionAudit.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 2));
        status.MailboxAssociationContext.ShouldBeNull();
        status.CanResume.ShouldBeFalse();

        var legacyCorrection = Published(4) with
        {
            PayloadAssociationId = AssociationId, PayloadSourceVersion = 4,
            PriorProjectId = "project-001", CorrectedProjectId = "project-002",
            CandidateProjectIds = ["project-001", "other", "project-002"],
        };
        source.SetAssociationEvent(AssociationId, failed, resumed, confirmed,
            Delivery(4, AssociationProjectionTranslator.CorrectionAcceptedEventType, legacyCorrection));
        (await reader.ReadRoutingScopeAsync(Tenant, AssociationId, token)).ShouldNotBeNull()
            .ProjectIds.ShouldBe(["project-001", "project-002"], ignoreOrder: true);

        var latest = legacyCorrection with
        {
            EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType, SequenceNumber = 5, PayloadSourceVersion = 5,
            PriorProjectId = "project-002", CorrectedProjectId = "project-003",
        };
        source.SetAssociationEvent(AssociationId, failed, resumed, confirmed,
            Delivery(4, latest.EventTypeName, legacyCorrection), Delivery(5, latest.EventTypeName, latest));
        (await reader.ReadRoutingScopeAsync(Tenant, AssociationId, token)).ShouldNotBeNull()
            .ProjectIds.ShouldBe(["project-002", "project-003"], ignoreOrder: true);
        owner.Allows = request => request.Owner != "Projects" || request.ResourceId is "project-002" or "project-003";
        await new AssociationProjectionHandler(store, clock).HandleAsync(AssociationProjectionTranslator.TryCreateNotification(latest).ShouldNotBeNull(), token);
        var corrected = await query.ExecuteAsync(new(Tenant, "chatbot", AssociationId, query.QueryType,
            JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(AssociationId, null)), CorrelationId, "actor-alpha"), token);
        corrected.Success.ShouldBeTrue();
        JsonSerializer.Deserialize<AssociationRoutingStatus>(corrected.PayloadBytes!, JsonSerializerOptions.Web)
            .ShouldNotBeNull().SourceVersion.ShouldBe(5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanonicalFoldPreservesDecisionHistoryAcrossCorrectionAndProgress(bool automatic)
    {
        var token = TestContext.Current.CancellationToken;
        var source = new MailboxAssociationProjectionTestSource([]);
        var reader = new MailboxAssociationSourceReader(source);
        var original = Published(1) with { PayloadAssociationId = AssociationId, PayloadSourceVersion = 1 };
        var first = Delivery(1, automatic ? AssociationProjectionTranslator.AutoAssociatedEventType
            : AssociationProjectionTranslator.CandidatesGeneratedEventType, original with
            {
                LifecycleState = automatic ? LifecycleState.Associated : LifecycleState.NeedsReview,
                Outcome = automatic ? AssociationScoringOutcome.AutoAssociated : AssociationScoringOutcome.CandidatesGenerated,
                DecisionKind = AssociationDecisionKind.Associate, DecidedAt = DetectedAt,
            });
        var confirmation = Decision(AssociationDecisionKind.Associate, "view-project");
        List<ProjectionEventDto> later = [];
        if (!automatic) { later.Add(Delivery(2, confirmation.EventTypeName!, confirmation with { PayloadSourceVersion = 2 })); }
        var correction = original with
        {
            PayloadSourceVersion = later.Count + 2, PriorProjectId = "project-001", CorrectedProjectId = "project-002",
            CorrectionId = "correction-1", WorkflowInstanceId = "workflow-1", RequiredStoreKeys = ["routing"], StoreKey = "routing", StoreOutcome = "success",
            CorrectionKind = AssociationCorrectionKind.ProjectReassignment, CorrectedAt = DetectedAt, PropagationStartedAtUtc = DetectedAt,
            PropagationCompletedAtUtc = DetectedAt, PropagationEstimatedCompletionAtUtc = DetectedAt,
        };
        foreach (var type in new[]
        {
            AssociationProjectionTranslator.CorrectionAcceptedEventType,
            AssociationProjectionTranslator.CorrectionPropagationStartedEventType,
            AssociationProjectionTranslator.CorrectionStoreInvalidatedEventType,
            AssociationProjectionTranslator.CorrectionPropagationDelayedEventType,
            AssociationProjectionTranslator.CorrectionPropagationCompletedEventType,
        })
        {
            later.Add(Delivery(later.Count + 2, type, correction));
        }
        source.SetAssociationEvent(AssociationId, first, [.. later]);
        var state = (await reader.ReadDecisionStateAsync(Tenant, AssociationId, later.Count + 1, token)).ShouldNotBeNull();
        state.LastAppliedSourceVersion.ShouldBe(later.Count + 1);
        state.CurrentAssociationProjectId.ShouldBe("project-002");
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Corrected);
        state.LastDecision.ShouldBe(automatic ? null : confirmation.DecisionAudit);
        state.DecisionHistory.Count.ShouldBe(automatic ? 0 : 1);
        source.SetAssociationEvent(AssociationId, first, [.. later, Delivery(later.Count + 2,
            AssociationProjectionTranslator.CorrectionAcceptedEventType, correction with { IntakeId = CorrelationId })]);
        (await reader.ReadDecisionStateAsync(Tenant, AssociationId, later.Count + 2, token)).ShouldBeNull();
    }

    private static ProjectionEventDto Delivery(long revision, string eventName, PublishedAssociationEvent body)
        => new(eventName, JsonSerializer.SerializeToUtf8Bytes(body), "json", revision, DetectedAt, CorrelationId, $"event-{revision}");

    private static PublishedAssociationEvent Decision(AssociationDecisionKind kind, string next, long revision = 1)
    {
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAE";
        bool worker = kind == AssociationDecisionKind.NeedsReview;
        var proof = new AssociationDecisionAudit(delivery, "reviewer", worker ? "service" : "human", worker ? "worker" : "ui", CorrelationId,
            new('a', 64), AssociationDecisionSlot.ForRound(AssociationId, revision - 1), revision - 1,
            new('b', 64), new('c', 64), new('d', 64), new('e', 64), 1,
            new('f', 64), DetectedAt, DetectedAt.AddMinutes(2), kind switch
            {
                AssociationDecisionKind.NeedsReview => nameof(MarkEmailAssociationNeedsReview),
                AssociationDecisionKind.Skip => "duplicate",
                AssociationDecisionKind.Associate => nameof(AssociateEmailToProject),
                AssociationDecisionKind.Resume => nameof(ResumeEmailAssociationReview),
                _ => "reviewed",
            },
            next, null, null, null, kind == AssociationDecisionKind.Skip ? "proof-001" : null,
            kind == AssociationDecisionKind.Skip ? "01ARZ3NDEKTSV4RRFFQ69G5FAG" : null);
        var candidate = Candidate();
        var reference = candidate.EvidenceRefs.Single() with { MatchedValueDisplayToken = "safe-value", RetentionClass = "collaboration_input" };
        return Published(revision) with
        {
            EventTypeName = kind switch
            {
                AssociationDecisionKind.NeedsReview => AssociationProjectionTranslator.DecisionNeedsReviewEventType,
                AssociationDecisionKind.Associate => AssociationProjectionTranslator.DecisionConfirmedEventType,
                AssociationDecisionKind.Reject => AssociationProjectionTranslator.DecisionRejectedEventType,
                AssociationDecisionKind.Defer => AssociationProjectionTranslator.DecisionDeferredEventType,
                AssociationDecisionKind.Skip => AssociationProjectionTranslator.DecisionSkippedEventType,
                _ => AssociationProjectionTranslator.DecisionResumedEventType,
            },
            ProjectId = kind == AssociationDecisionKind.Associate ? candidate.ProjectId : null,
            Candidates = kind is AssociationDecisionKind.Skip or AssociationDecisionKind.NeedsReview ? [] : [candidate with { EvidenceRefs = [reference] }],
            PayloadAssociationId = AssociationId, PayloadSourceVersion = revision,
            DecisionKind = kind, DecisionAudit = proof, DecidedAt = proof.CheckedAt,
            ActorId = proof.ActorId, ActorType = proof.ActorType, SurfaceOrigin = proof.Origin,
        };
    }

    [Fact]
    public async Task HandlerShouldProjectDecisionSnapshotWithoutReplacingEvidence()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(
            Published(6) with
            {
                EventTypeName = AssociationProjectionTranslator.DecisionConfirmedEventType,
                DecisionKind = AssociationDecisionKind.Associate,
                ActorId = "actor-alpha",
                ActorType = "human",
                DecidedAt = new DateTimeOffset(2026, 5, 31, 9, 15, 0, TimeSpan.Zero),
                DecisionNote = "Reviewed safe metadata.",
                DecisionNoteRedactionState = "metadata_only",
                SurfaceOrigin = "ui",
                PolicySnapshotVersion = "association-thresholds.m0.default.v1",
            }).ShouldNotBeNull();

        AssociationProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(notification, TestContext.Current.CancellationToken);

        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.Associated);
        view.DecisionKind.ShouldBe(AssociationDecisionKind.Associate);
        view.DecisionNote.ShouldBeNull();
        view.DecisionNoteRedactionState.ShouldBe("metadata_only");
        view.Candidates.ShouldHaveSingleItem().ProjectId.ShouldBe("project-001");
    }

    [Fact]
    public async Task TranslatorShouldRebuildDecisionSnapshotEvidenceFromDecisionEventPayload()
    {
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(
            Published(7) with
            {
                EventTypeName = AssociationProjectionTranslator.DecisionConfirmedEventType,
                Candidates = null,
                CandidateProjectIds = ["project-001", "restricted-alternative"],
                ReasonCodes = [AssociationReasonCode.MultipleAuthorizedCandidates, AssociationReasonCode.ConversationThreadMatched],
                Exclusions = [new("restricted-alternative", AssociationExclusionState.Archived,
                    AssociationReasonCode.UnauthorizedCandidateSuppressed, "mailbox:alternative", "alternative")],
                EvidenceRefs = [new AssociationEvidenceReference("mailbox:project-id", "hash-project", "ExplicitProjectIdentifier")],
                ConfidenceInputs =
                [
                    new AssociationConfidenceInput(
                        AssociationSignalClass.ExplicitProjectIdentifier,
                        AssociationReasonCode.ExplicitProjectIdentifierMatched,
                        0.9,
                        "mailbox:project-id",
                        "hash-project"),
                    new(AssociationSignalClass.ConversationThreadIdentifier, AssociationReasonCode.ConversationThreadMatched,
                        0.99, "mailbox:alternative", "alternative"),
                ],
                DecisionKind = AssociationDecisionKind.Associate,
                ActorId = "actor-alpha",
                ActorType = "human",
                DecidedAt = new DateTimeOffset(2026, 5, 31, 9, 15, 0, TimeSpan.Zero),
            }).ShouldNotBeNull();

        AssociationCandidate candidate = notification.Candidates.ShouldHaveSingleItem();
        candidate.ProjectId.ShouldBe("project-001");
        candidate.EvidenceRefs.ShouldHaveSingleItem().EvidenceFingerprint.ShouldBe("hash-project");
        candidate.RequiredEvidenceComplete.ShouldBeFalse();
        candidate.ConfidenceScore.ShouldBe(0);
        candidate.ReasonCodes.ShouldBe([AssociationReasonCode.MissingRequiredEvidence]);
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryAssociationProjectionStore();
        await store.SaveAsync(NeedsReviewView() with
        {
            SourceVersion = 6, RoutingReason = "multiple-authorized-candidates", ReasonCodes = [AssociationReasonCode.MultipleAuthorizedCandidates],
        }, token);
        await new AssociationProjectionHandler(store, new FixedClock()).HandleAsync(notification, token);
        var status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus((await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull(), CorrelationId);
        status.RoutingReason.ShouldBeNull();
        status.ReasonCodes.ShouldBe([AssociationReasonCode.MissingRequiredEvidence]);
        status.ConfidenceScore.ShouldBe(0);
        status.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        status.Exclusions.ShouldBeEmpty();
        JsonSerializer.Serialize(status).ShouldNotContain("alternative");
        candidate.ConfidenceInputs.ShouldHaveSingleItem().EvidenceFingerprint.ShouldBe("hash-project");
        notification.DecisionKind.ShouldBe(AssociationDecisionKind.Associate);
        notification.LifecycleState.ShouldBe(LifecycleState.Associated);
    }

    [Fact]
    public async Task HandlerShouldIgnoreStaleCandidateSnapshotsAfterDecision()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        _ = await handler.HandleAsync(Notification(6) with { DecisionKind = AssociationDecisionKind.Reject }, TestContext.Current.CancellationToken);
        AssociationProjectionHandler.ProjectionOutcome stale = await handler.HandleAsync(Notification(5), TestContext.Current.CancellationToken);

        stale.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.SourceVersion.ShouldBe(6);
        view.DecisionKind.ShouldBe(AssociationDecisionKind.Reject);
    }

    [Fact]
    public async Task HandlerShouldProjectCorrectionSupersessionLinksAndCorrectingStatus()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(
            Published(8) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionAcceptedEventType,
                LifecycleState = LifecycleState.Corrected,
                ProjectId = null,
                ProjectDisplayName = null,
                CandidateProjectIds = ["project-001", "project-002"],
                ReasonCodes = [AssociationReasonCode.MultipleAuthorizedCandidates],
                RoutingReason = "multiple-authorized-candidates",
                EvidenceRefs = [new AssociationEvidenceReference("mailbox:project-alias", "hash-project-002", "ProjectAlias")],
                ConfidenceInputs =
                [
                    .. Candidate().ConfidenceInputs,
                    new(AssociationSignalClass.Correction, AssociationReasonCode.RequiredEvidencePresent,
                        0.8, "mailbox:project-alias", "hash-project-002"),
                ],
                CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
                PriorProjectId = "project-001",
                CorrectedProjectId = "project-002",
                PredecessorAssociationId = AssociationId,
                SupersedesAssociationId = AssociationId,
                CorrectionRationale = "Wrong project selected from safe metadata.",
                CorrectionRationaleRedactionState = "metadata_only",
                CorrectionActorId = "actor-alpha",
                CorrectionActorType = "human",
                CorrectedAt = new DateTimeOffset(2026, 5, 31, 9, 30, 0, TimeSpan.Zero),
                DownstreamImpactStatus = "preview-only",
            }).ShouldNotBeNull();

        AssociationProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(notification, TestContext.Current.CancellationToken);

        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.Correcting);
        view.IsCorrectedContextStale.ShouldBeTrue();
        view.ProjectId.ShouldBe("project-002");
        view.CorrectionKind.ShouldBe(AssociationCorrectionKind.ProjectReassignment);
        view.PriorProjectId.ShouldBe("project-001");
        view.CorrectedProjectId.ShouldBe("project-002");
        view.PredecessorAssociationId.ShouldBe(AssociationId);
        view.SupersedesAssociationId.ShouldBe(AssociationId);
        view.CorrectionRationale.ShouldBeNull();
        view.CorrectionRationaleRedactionState.ShouldBe("metadata_only");
        view.CorrectionActorId.ShouldBe("actor-alpha");
        view.CorrectionActorType.ShouldBe("human");
        view.DownstreamImpactStatus.ShouldBe("preview-only");
        var status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, CorrelationId);
        notification.ConfidenceScore.ShouldBe(0);
        notification.ThresholdBand.ShouldBe(AssociationThresholdBand.FailClosed);
        notification.ReasonCodes.ShouldBe([AssociationReasonCode.MissingRequiredEvidence]);
        notification.RoutingReason.ShouldBeNull();
        notification.Candidates.Single().ConfidenceScore.ShouldBe(0);
        notification.Candidates.Single().ReasonCodes.ShouldBe([AssociationReasonCode.MissingRequiredEvidence]);
        status.Candidates.Single().ProjectId.ShouldBe("project-002");
        status.Candidates.Single().ConfidenceInputs.Single().EvidenceFingerprint.ShouldBe("hash-project-002");
        status.EvidenceRefs.Single().EvidenceFingerprint.ShouldBe("hash-project-002");
    }

    [Fact]
    public async Task HandlerShouldMergePropagationProgressAndIgnoreStaleSourceVersions()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationNotification started = AssociationProjectionTranslator.TryCreateNotification(
            Published(9) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionPropagationStartedEventType,
                LifecycleState = LifecycleState.Correcting,
                ProjectId = null,
                CorrectedProjectId = "project-002",
                PriorProjectId = "project-001",
                CorrectionId = "correction-001",
                WorkflowInstanceId = "workflow-001",
                RequiredStoreKeys = ["association-routing", "evidence-snapshot"],
                PropagationStartedAtUtc = DetectedAt,
                PropagationEstimatedCompletionAtUtc = DetectedAt.AddMinutes(10),
                DownstreamImpactStatus = "correcting",
            }).ShouldNotBeNull();

        _ = await handler.HandleAsync(started, TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(
            AssociationProjectionTranslator.TryCreateNotification(
                Published(9) with
                {
                    EventTypeName = AssociationProjectionTranslator.CorrectionStoreInvalidatedEventType,
                    LifecycleState = LifecycleState.Correcting,
                    ProjectId = null,
                    CorrectedProjectId = "project-002",
                    PriorProjectId = "project-001",
                    CorrectionId = "correction-001",
                    WorkflowInstanceId = "workflow-001",
                    StoreKey = "association-routing",
                    StoreOutcome = "success",
                    PropagationStartedAtUtc = DetectedAt,
                    PropagationCompletedAtUtc = DetectedAt.AddSeconds(5),
                }).ShouldNotBeNull(),
            TestContext.Current.CancellationToken);

        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.Correcting);
        view.DownstreamImpactStatus.ShouldBe("correcting");
        view.IsCorrectedContextStale.ShouldBeTrue();
        view.PropagationProgressNumerator.ShouldBe(1);
        view.PropagationProgressDenominator.ShouldBe(2);
        view.CompletedStoreKeys.ShouldBe(["association-routing"]);

        AssociationProjectionHandler.ProjectionOutcome stale = await handler.HandleAsync(Notification(8), TestContext.Current.CancellationToken);
        stale.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull().LifecycleState.ShouldBe(LifecycleState.Correcting);
    }

    [Fact]
    public async Task HandlerShouldNotLetSameVersionDelayedNotificationRollBackCompletedPropagation()
    {
        InMemoryAssociationProjectionStore store = new();
        AssociationProjectionHandler handler = new(store, new FixedClock());

        AssociationNotification started = AssociationProjectionTranslator.TryCreateNotification(
            Published(10) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionPropagationStartedEventType,
                LifecycleState = LifecycleState.Correcting,
                ProjectId = null,
                CorrectedProjectId = "project-002",
                PriorProjectId = "project-001",
                CorrectionId = "correction-001",
                WorkflowInstanceId = "workflow-001",
                RequiredStoreKeys = ["association-routing", "evidence-snapshot"],
                PropagationStartedAtUtc = DetectedAt,
                PropagationEstimatedCompletionAtUtc = DetectedAt.AddMinutes(10),
            }).ShouldNotBeNull();
        AssociationNotification failed = AssociationProjectionTranslator.TryCreateNotification(
            Published(10) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionStoreInvalidatedEventType,
                LifecycleState = LifecycleState.Correcting,
                ProjectId = null,
                CorrectedProjectId = "project-002",
                PriorProjectId = "project-001",
                CorrectionId = "correction-001",
                WorkflowInstanceId = "workflow-001",
                StoreKey = "evidence-snapshot",
                StoreOutcome = "failed",
                PropagationStartedAtUtc = DetectedAt,
                PropagationCompletedAtUtc = DetectedAt.AddSeconds(15),
            }).ShouldNotBeNull();
        AssociationNotification completed = AssociationProjectionTranslator.TryCreateNotification(
            Published(10) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionPropagationCompletedEventType,
                LifecycleState = LifecycleState.Corrected,
                ProjectId = null,
                CorrectedProjectId = "project-002",
                PriorProjectId = "project-001",
                CorrectionId = "correction-001",
                WorkflowInstanceId = "workflow-001",
                CompletedStoreKeys = ["association-routing", "evidence-snapshot"],
                PropagationCompletedAtUtc = DetectedAt.AddSeconds(30),
            }).ShouldNotBeNull();
        AssociationNotification delayed = AssociationProjectionTranslator.TryCreateNotification(
            Published(10) with
            {
                EventTypeName = AssociationProjectionTranslator.CorrectionPropagationDelayedEventType,
                LifecycleState = LifecycleState.CorrectionDelayed,
                ProjectId = null,
                CorrectedProjectId = "project-002",
                PriorProjectId = "project-001",
                CorrectionId = "correction-001",
                WorkflowInstanceId = "workflow-001",
                ResponsibleOwnerRole = "operations",
                SafeNextAction = "escalate-to-operations",
            }).ShouldNotBeNull();

        _ = await handler.HandleAsync(started, TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(failed, TestContext.Current.CancellationToken);
        _ = await handler.HandleAsync(completed, TestContext.Current.CancellationToken);
        AssociationProjectionHandler.ProjectionOutcome delayedOutcome = await handler.HandleAsync(delayed, TestContext.Current.CancellationToken);

        delayedOutcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Ignored);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.Corrected);
        view.PropagationStatus.ShouldBe(CorrectionPropagationStatuses.Complete);
        view.IsCorrectedContextStale.ShouldBeFalse();
        view.FailedStoreKeys.ShouldBeEmpty();
        view.CompletedStoreKeys.ShouldBe(["association-routing", "evidence-snapshot"]);
    }

    private static AssociationNotification Notification(long sourceVersion)
        => new(
            Tenant,
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            "project-001",
            "Project One",
            LifecycleState.Associated,
            AssociationScoringOutcome.AutoAssociated,
            AssociationThresholdBand.Auto,
            0.9,
            [Candidate()],
            [],
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v1",
            "metadata_only",
            "collaboration_input",
            sourceVersion,
            DetectedAt,
            CorrelationId);

    private static AssociationCandidateView NeedsReviewView()
        => new(
            Tenant,
            AssociationId,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            null,
            null,
            LifecycleState.NeedsReview,
            AssociationScoringOutcome.CandidatesGenerated,
            AssociationThresholdBand.Ambiguous,
            0.72,
            [Candidate()],
            [],
            "association-thresholds.m0.default.v1",
            AssociationCandidateView.CurrentSchemaVersion,
            AssociationCandidateView.MailboxSourceProvenance,
            "association-deterministic.kernel.m0.v1",
            "metadata_only",
            "collaboration_input",
            7,
            CorrelationId,
            DetectedAt,
            DetectedAt);

    private static WebApplicationFactory<Program> AssociationRoutingStatusFactory(
        InMemoryAssociationProjectionStore store,
        bool authenticated)
        => new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddOwners(services);
                Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.AddSyntheticAdmission(services);
                services.AddSingleton<IAssociationProjectionStore>(store);
                MailboxAssociationProjectionTestSource.RegisterCurrent(services, NeedsReviewView());
                if (authenticated)
                {
                    services.AddFixturePrincipalAuthentication().AddSingleton<IStartupFilter>(new TestPrincipalStartupFilter());
                }
            }));

    internal static PublishedAssociationEvent Published(long sourceVersion)
        => new(
            Tenant,
            "chatbot",
            AssociationId,
            AssociationProjectionTranslator.AutoAssociatedEventType,
            sourceVersion,
            CorrelationId,
            DetectedAt,
            IntakeId,
            "controlled-mailbox-001",
            "conversation-001",
            "thread-001",
            "project-001",
            "Project One",
            [Candidate()],
            [],
            0.9,
            AssociationThresholdBand.Auto,
            null,
            null,
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v1",
            DetectedAt,
            "metadata_only",
            "collaboration_input");

    private static AssociationCandidate Candidate()
        => new(
            "project-001",
            "Project One",
            0.9,
            1,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            [new AssociationEvidenceReference(
                "mailbox:project-id",
                "hash-project",
                "ExplicitProjectIdentifier",
                RedactionState: "metadata_only",
                VisibilityState: "available",
                FreshnessState: "fresh")],
            [new AssociationConfidenceInput(
                AssociationSignalClass.ExplicitProjectIdentifier,
                AssociationReasonCode.ExplicitProjectIdentifierMatched,
                0.9,
                "mailbox:project-id",
                "hash-project")],
            true);

    private sealed class FixedClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 5, 31, 10, 0, 0, TimeSpan.Zero);
    }

    private sealed class TestPrincipalStartupFilter(string tenant = Tenant) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, continuation) =>
                {
                    context.User = Hexalith.ChatBot.Tests.TrustedAuthority.RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim("sub", "actor-001"),
                            new Claim("eventstore:tenant", tenant),
                            new Claim(ParticipantAuthorizationStage.ProjectOwnerClaim, "project-001"),
                        ],
                        "test")));
                    await continuation().ConfigureAwait(false);
                });
                next(app);
            };
    }
}
