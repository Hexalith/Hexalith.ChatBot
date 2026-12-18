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
        Send(2, type, note with { NoteReference = "unbound" });
        Send(2, type, note with { EnvelopeId = "unknown" });
        (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull().SourceVersion.ShouldBe(1);
        Send(2, type, note);
        Send(2, type, note);
        var after = (await store.GetAsync(Tenant, AssociationId, token)).ShouldNotBeNull();
        JsonSerializer.Serialize(after).ShouldBe(JsonSerializer.Serialize(before with { SourceVersion = 2 }));
        JsonSerializer.Serialize(after).ShouldNotContain("Internal rationale");
        (await projects.ReadPageAsync(Tenant, "project-001", null, 10, token)).Items.ShouldBe(membership);
        (await queues.ReadFamilyAsync(Tenant, OperationalQueueFamily.AmbiguousAssociation, token)).Single().History.Length.ShouldBe(1);
        string key = $"{Tenant}:review-queue:stream:{ProjectConversationStableId.Hash(AssociationId)}:2";
        var checkpoint = (await bytes.GetAsync<ReviewQueueCheckpoint>(ChatBotReadModelStoreNames.StateStoreName, key, token))
            .Value.ShouldNotBeNull();
        checkpoint.Subjects.ShouldBeEmpty();
        checkpoint.EventType.ShouldBe(type);
    }

    private static PublishedAssociationEvent Decision(AssociationDecisionKind kind, string next)
    {
        const string delivery = "01ARZ3NDEKTSV4RRFFQ69G5FAE";
        string digest = new('a', 64);
        var proof = new AssociationDecisionAudit(delivery, "reviewer", "human", "ui", CorrelationId,
            digest, AssociationDecisionSlot.ForRound(AssociationId, 0), 0, digest, digest, digest, digest, 1,
            digest, DetectedAt, DetectedAt.AddMinutes(2), kind == AssociationDecisionKind.Skip ? "duplicate" : "reviewed",
            next, null, null, null, kind == AssociationDecisionKind.Skip ? "proof-001" : null);
        var candidate = Candidate();
        var reference = candidate.EvidenceRefs.Single() with { MatchedValueDisplayToken = "safe-value", RetentionClass = "collaboration_input" };
        return Published(1) with
        {
            EventTypeName = kind switch
            {
                AssociationDecisionKind.Associate => AssociationProjectionTranslator.DecisionConfirmedEventType,
                AssociationDecisionKind.Reject => AssociationProjectionTranslator.DecisionRejectedEventType,
                AssociationDecisionKind.Defer => AssociationProjectionTranslator.DecisionDeferredEventType,
                AssociationDecisionKind.Skip => AssociationProjectionTranslator.DecisionSkippedEventType,
                _ => AssociationProjectionTranslator.DecisionResumedEventType,
            },
            ProjectId = kind == AssociationDecisionKind.Associate ? candidate.ProjectId : null,
            Candidates = kind == AssociationDecisionKind.Skip ? [] : [candidate with { EvidenceRefs = [reference] }],
            PayloadAssociationId = AssociationId, PayloadSourceVersion = 1,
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
    public static void TranslatorShouldRebuildDecisionSnapshotEvidenceFromDecisionEventPayload()
    {
        AssociationNotification notification = AssociationProjectionTranslator.TryCreateNotification(
            Published(7) with
            {
                EventTypeName = AssociationProjectionTranslator.DecisionConfirmedEventType,
                Candidates = null,
                CandidateProjectIds = ["project-001", "restricted-alternative"],
                EvidenceRefs = [new AssociationEvidenceReference("mailbox:project-id", "hash-project", "ExplicitProjectIdentifier")],
                ConfidenceInputs =
                [
                    new AssociationConfidenceInput(
                        AssociationSignalClass.ExplicitProjectIdentifier,
                        AssociationReasonCode.ExplicitProjectIdentifierMatched,
                        0.9,
                        "mailbox:project-id",
                        "hash-project"),
                ],
                DecisionKind = AssociationDecisionKind.Associate,
                ActorId = "actor-alpha",
                ActorType = "human",
                DecidedAt = new DateTimeOffset(2026, 5, 31, 9, 15, 0, TimeSpan.Zero),
            }).ShouldNotBeNull();

        AssociationCandidate candidate = notification.Candidates.ShouldHaveSingleItem();
        candidate.ProjectId.ShouldBe("project-001");
        candidate.EvidenceRefs.ShouldHaveSingleItem().EvidenceFingerprint.ShouldBe("hash-project");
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
    public async Task HandlerShouldProjectCorrectionSupersessionLinksAndCorrectedStatus()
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
                EvidenceRefs = [new AssociationEvidenceReference("mailbox:project-alias", "hash-project-002", "ProjectAlias")],
                CorrectionKind = AssociationCorrectionKind.ProjectReassignment,
                PriorProjectId = "project-001",
                CorrectedProjectId = "project-002",
                PredecessorAssociationId = AssociationId,
                SupersedesAssociationId = AssociationId,
                CorrectionRationale = "Wrong project selected from safe metadata.",
                CorrectionActorId = "actor-alpha",
                CorrectionActorType = "human",
                CorrectedAt = new DateTimeOffset(2026, 5, 31, 9, 30, 0, TimeSpan.Zero),
                DownstreamImpactStatus = "preview-only",
            }).ShouldNotBeNull();

        AssociationProjectionHandler.ProjectionOutcome outcome = await handler.HandleAsync(notification, TestContext.Current.CancellationToken);

        outcome.ShouldBe(AssociationProjectionHandler.ProjectionOutcome.Applied);
        AssociationCandidateView view = (await store.GetAsync(Tenant, AssociationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        view.LifecycleState.ShouldBe(LifecycleState.Corrected);
        view.ProjectId.ShouldBe("project-002");
        view.CorrectionKind.ShouldBe(AssociationCorrectionKind.ProjectReassignment);
        view.PriorProjectId.ShouldBe("project-001");
        view.CorrectedProjectId.ShouldBe("project-002");
        view.PredecessorAssociationId.ShouldBe(AssociationId);
        view.SupersedesAssociationId.ShouldBe(AssociationId);
        view.CorrectionRationale.ShouldBe("Wrong project selected from safe metadata.");
        view.DownstreamImpactStatus.ShouldBe("preview-only");
        var status = ChatBotReadQueryResultMapper.BuildAssociationRoutingStatus(view, CorrelationId);
        status.Candidates.Single().ProjectId.ShouldBe("project-002");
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
